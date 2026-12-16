using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace STS2Mobile.Platform;

/// <summary>
/// Redirects methods of one loaded assembly with the runtime's hot reload API, which is how mods patch the game: iOS allows
/// no writable executable memory, and the interpreter has no compiled code to write a jump into. Each update gives a method a
/// new body that passes its arguments on to another method, so the assembly must have been loaded as updatable.
/// </summary>
public sealed class MethodDetour
{
    private readonly Assembly _assembly;
    private readonly MetadataReader _baseline;
    private readonly Guid _moduleId;
    private int _generation;
    private Guid _previousUpdate;
    private int _strings, _userStrings, _blobs, _guids, _signatureRows;

    /// <param name="path">The assembly's file as it was loaded: every update is written against its metadata.</param>
    public MethodDetour(Assembly assembly, string path)
    {
        _assembly = assembly;
        _baseline = new PEReader(new MemoryStream(File.ReadAllBytes(path))).GetMetadataReader();
        _moduleId = _baseline.GetGuid(_baseline.GetModuleDefinition().Mvid);
        _strings = _baseline.GetHeapSize(HeapIndex.String);
        _userStrings = _baseline.GetHeapSize(HeapIndex.UserString);
        _blobs = _baseline.GetHeapSize(HeapIndex.Blob);
        _guids = _baseline.GetHeapSize(HeapIndex.Guid);
        _signatureRows = _baseline.GetTableRowCount(TableIndex.StandAloneSig);
    }

    /// <summary>
    /// The pointer <see cref="Redirect"/> takes for a method. The interpreter's <c>calli</c> expects what its own <c>ldftn</c> makes;
    /// in this app <see cref="RuntimeMethodHandle.GetFunctionPointer"/> gives a native entry point instead, and a call through it crashes.
    /// </summary>
    public static IntPtr FunctionPointer(MethodInfo target)
    {
        var load = new DynamicMethod("FunctionPointer", typeof(IntPtr), Type.EmptyTypes, typeof(MethodDetour).Module, skipVisibility: true);
        var il = load.GetILGenerator();
        il.Emit(OpCodes.Ldftn, target);
        il.Emit(OpCodes.Ret);
        return ((Func<IntPtr>)load.CreateDelegate(typeof(Func<IntPtr>)))();
    }

    /// <summary>Throws, naming the method, when <see cref="Redirect"/> cannot take it, so a caller can refuse it before an update.</summary>
    public void Check(MethodBase source)
    {
        if (source.Module.Assembly != _assembly)
            throw new ArgumentException($"{Name(source)} is in {source.Module.Assembly.GetName().Name}: only methods of {_assembly.GetName().Name} can be redirected.");
        if (source.IsGenericMethod || source.DeclaringType is { IsGenericType: true })
            throw new NotSupportedException($"{Name(source)} is generic or in a generic type, which cannot be redirected.");
    }

    /// <summary>
    /// Applies one update for all of them. With none, the update changes no method but is still published: it adds one
    /// call-site signature that nothing uses, since Mono cancels an update with nothing in its edit log.
    /// </summary>
    /// <param name="redirects">Each target comes from <see cref="FunctionPointer"/> and takes the source's arguments, <c>this</c> first.</param>
    public void Redirect(IReadOnlyList<(MethodBase Source, IntPtr Target)> redirects)
    {
        foreach (var (source, _) in redirects) Check(source);
        if (redirects.Select(r => r.Source.MetadataToken).Distinct().Count() != redirects.Count)
            throw new ArgumentException("A method can be redirected only once in an update.");
        var generation = _generation + 1;
        var signatureRows = _signatureRows;
        var metadata = new MetadataBuilder(_userStrings, _strings, _blobs, _guids);
        var update = Guid.NewGuid();
        metadata.AddModule(generation, metadata.GetOrAddString(_baseline.GetString(_baseline.GetModuleDefinition().Name)),
            metadata.GetOrAddGuid(_moduleId), metadata.GetOrAddGuid(update), metadata.GetOrAddGuid(_previousUpdate));

        var il = new BlobBuilder();
        il.WriteUInt32(0); // A body's address is its offset in this stream, and 0 means no body.
        var bodies = new MethodBodyStreamEncoder(il);
        var methods = new List<MethodDefinitionHandle>();
        var signatures = new List<StandaloneSignatureHandle>();
        foreach (var (source, target) in redirects.OrderBy(r => r.Source.MetadataToken))
        {
            var handle = (MethodDefinitionHandle)MetadataTokens.EntityHandle(source.MetadataToken);
            var definition = _baseline.GetMethodDefinition(handle);
            var signature = _baseline.GetBlobBytes(definition.Signature);

            metadata.AddStandaloneSignature(metadata.GetOrAddBlob(CallSignature(signature, definition.GetDeclaringType())));
            var callSite = MetadataTokens.StandaloneSignatureHandle(++signatureRows);
            signatures.Add(callSite);

            var arguments = new SignatureReader(signature).ParameterCount + (source.IsStatic ? 0 : 1);
            var code = new BlobBuilder();
            for (var i = 0; i < arguments; i++)
            {
                if (i < 4) code.WriteByte((byte)(0x02 + i)); // ldarg.0 to ldarg.3
                else if (i < 256) { code.WriteByte(0x0E); code.WriteByte((byte)i); } // ldarg.s
                else { code.WriteByte(0xFE); code.WriteByte(0x09); code.WriteUInt16((ushort)i); } // ldarg
            }
            code.WriteByte(0x21); code.WriteInt64(target); // ldc.i8
            code.WriteByte(0xE0); // conv.u
            code.WriteByte(0x29); code.WriteInt32(MetadataTokens.GetToken(callSite)); // calli
            code.WriteByte(0x2A); // ret
            var body = bodies.AddMethodBody(code.Count, maxStack: arguments + 1, exceptionRegionCount: 0,
                hasSmallExceptionRegions: true, localVariablesSignature: default, attributes: MethodBodyAttributes.None);
            new BlobWriter(body.Instructions).WriteBytes(code.ToArray());

            metadata.AddMethodDefinition(definition.Attributes, definition.ImplAttributes,
                metadata.GetOrAddString(_baseline.GetString(definition.Name)), metadata.GetOrAddBlob(signature),
                body.Offset, FirstParameter(handle));
            methods.Add(handle);
        }
        if (redirects.Count == 0)
        {
            metadata.AddStandaloneSignature(metadata.GetOrAddBlob(new byte[] { 0x00, 0x00, 0x01 })); // static, no arguments, void
            signatures.Add(MetadataTokens.StandaloneSignatureHandle(++signatureRows));
        }
        foreach (var entity in methods.Select(m => (EntityHandle)m).Concat(signatures.Select(s => (EntityHandle)s)))
        {
            metadata.AddEncLogEntry(entity, EditAndContinueOperation.Default);
            metadata.AddEncMapEntry(entity);
        }

        var root = new MetadataRootBuilder(metadata, suppressValidation: true);
        var delta = new BlobBuilder();
        root.Serialize(delta, methodBodyStreamRva: 0, mappedFieldDataStreamRva: 0);
        MetadataUpdater.ApplyUpdate(_assembly, delta.ToArray(), il.ToArray(), ReadOnlySpan<byte>.Empty);

        _generation = generation;
        _signatureRows = signatureRows;
        _previousUpdate = update;
        _strings += root.Sizes.HeapSizes[(int)HeapIndex.String]; // As Roslyn's deltas: this heap is joined unaligned, the others aligned.
        _userStrings += Aligned(root.Sizes, HeapIndex.UserString);
        _blobs += Aligned(root.Sizes, HeapIndex.Blob);
        _guids = root.Sizes.HeapSizes[(int)HeapIndex.Guid]; // This heap alone is written whole, padded up to its start.
    }

    private static string Name(MethodBase method) => $"{method.DeclaringType?.FullName}.{method.Name}";

    private static int Aligned(MetadataSizes sizes, HeapIndex heap) => (sizes.HeapSizes[(int)heap] + 3) & ~3;

    /// <summary>A method row names the first of its parameter rows, or the first of the next method's when it has none.</summary>
    private ParameterHandle FirstParameter(MethodDefinitionHandle method)
    {
        for (var row = MetadataTokens.GetRowNumber(method); row <= _baseline.GetTableRowCount(TableIndex.MethodDef); row++)
        {
            var parameters = _baseline.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(row)).GetParameters();
            if (parameters.Count > 0) return parameters.First();
        }
        return MetadataTokens.ParameterHandle(_baseline.GetTableRowCount(TableIndex.Param) + 1);
    }

    /// <summary>The source's own signature as a static call site: <c>this</c> becomes the first argument.</summary>
    private byte[] CallSignature(byte[] signature, TypeDefinitionHandle declaringType)
    {
        var reader = new SignatureReader(signature);
        var result = new BlobBuilder();
        result.WriteByte(0); // default managed call, no "this"
        result.WriteCompressedInteger(reader.ParameterCount + (reader.HasThis ? 1 : 0));
        var afterReturn = reader.SkipType(reader.Position);
        result.WriteBytes(signature, reader.Position, afterReturn - reader.Position);
        if (reader.HasThis)
        {
            var type = _baseline.GetTypeDefinition(declaringType);
            var valueType = IsValueType(type);
            if (valueType) result.WriteByte(0x10); // byref
            result.WriteByte((byte)(valueType ? 0x11 : 0x12));
            result.WriteCompressedInteger(CodedIndex.TypeDefOrRefOrSpec(declaringType));
        }
        result.WriteBytes(signature, afterReturn, signature.Length - afterReturn);
        return result.ToArray();
    }

    private bool IsValueType(TypeDefinition type)
    {
        if (type.BaseType.Kind != HandleKind.TypeReference) return false;
        var parent = _baseline.GetTypeReference((TypeReferenceHandle)type.BaseType);
        var name = _baseline.GetString(parent.Name);
        return _baseline.GetString(parent.Namespace) == "System" && name is "ValueType" or "Enum";
    }

    private sealed class SignatureReader
    {
        private readonly byte[] _data;
        public readonly bool HasThis, IsGeneric;
        public readonly int ParameterCount, Position;

        public SignatureReader(byte[] signature)
        {
            _data = signature;
            HasThis = (_data[0] & 0x20) != 0;
            IsGeneric = (_data[0] & 0x10) != 0;
            var at = 1;
            if (IsGeneric) Compressed(ref at);
            ParameterCount = Compressed(ref at);
            Position = at;
        }

        private int Compressed(ref int at)
        {
            var first = _data[at++];
            if ((first & 0x80) == 0) return first;
            if ((first & 0x40) == 0) return ((first & 0x3F) << 8) | _data[at++];
            var value = ((first & 0x1F) << 24) | (_data[at] << 16) | (_data[at + 1] << 8) | _data[at + 2];
            at += 3;
            return value;
        }

        public int SkipType(int at)
        {
            var kind = _data[at++];
            switch (kind)
            {
                case 0x1F or 0x20: Compressed(ref at); return SkipType(at); // custom modifier
                case 0x0F or 0x10 or 0x1D or 0x45: return SkipType(at); // pointer, byref, vector, pinned
                case 0x11 or 0x12 or 0x13 or 0x1E: Compressed(ref at); return at; // value type, class, type or method variable
                case 0x14: // array
                    at = SkipType(at);
                    Compressed(ref at);
                    for (var sizes = Compressed(ref at); sizes > 0; sizes--) Compressed(ref at);
                    for (var bounds = Compressed(ref at); bounds > 0; bounds--) Compressed(ref at);
                    return at;
                case 0x15: // generic instance
                    at++;
                    Compressed(ref at);
                    for (var count = Compressed(ref at); count > 0; count--) at = SkipType(at);
                    return at;
                case 0x1B: // function pointer
                    var generic = (_data[at++] & 0x10) != 0;
                    if (generic) Compressed(ref at);
                    var parameters = Compressed(ref at);
                    for (var i = 0; i <= parameters; i++)
                    {
                        if (_data[at] == 0x41) at++;
                        at = SkipType(at);
                    }
                    return at;
                default: return at; // primitives, object, string, typed reference, void
            }
        }
    }
}
