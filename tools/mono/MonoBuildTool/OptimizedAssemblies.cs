using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace STS2Mobile.Tools.Mono;

public static class OptimizedAssemblies
{
    private const int DisableOptimizations = 0x100;

    /// <summary>
    /// Embedded assemblies must keep JIT optimizations enabled so Mono's hot reload shim
    /// (tools/mono/updatable_assembly.c) refuses mod patches against the app's own code.
    /// </summary>
    public static List<string> Unoptimized(IEnumerable<string> assemblies)
    {
        var unoptimized = new List<string>();
        foreach (var path in assemblies)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) continue;
            var metadata = pe.GetMetadataReader();
            if (HasDisabledOptimizations(metadata, metadata.GetAssemblyDefinition().GetCustomAttributes())
                || HasDisabledOptimizations(metadata, metadata.GetModuleDefinition().GetCustomAttributes()))
            {
                unoptimized.Add(Path.GetFileName(path));
            }
        }
        return unoptimized;
    }

    private static bool HasDisabledOptimizations(MetadataReader metadata, CustomAttributeHandleCollection handles)
    {
        foreach (var handle in handles)
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (!TryGetDebuggableParameterCount(metadata, attribute.Constructor, out var parameterCount)) continue;
            var value = metadata.GetBlobReader(attribute.Value);
            if (value.RemainingBytes < 4 || value.ReadUInt16() != 0x0001) continue;
            if (parameterCount == 1 && value.RemainingBytes >= 4 && (value.ReadInt32() & DisableOptimizations) != 0)
                return true;
            if (parameterCount == 2 && value.RemainingBytes >= 2)
            {
                _ = value.ReadBoolean();
                if (value.ReadBoolean()) return true;
            }
        }
        return false;
    }

    private static bool TryGetDebuggableParameterCount(MetadataReader metadata, EntityHandle constructor, out int parameterCount)
    {
        parameterCount = 0;
        EntityHandle type;
        BlobHandle signature;
        switch (constructor.Kind)
        {
            case HandleKind.MemberReference:
                var reference = metadata.GetMemberReference((MemberReferenceHandle)constructor);
                type = reference.Parent;
                signature = reference.Signature;
                break;
            case HandleKind.MethodDefinition:
                var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)constructor);
                type = definition.GetDeclaringType();
                signature = definition.Signature;
                break;
            default:
                return false;
        }
        var (ns, name) = type.Kind switch
        {
            HandleKind.TypeReference => (metadata.GetTypeReference((TypeReferenceHandle)type).Namespace, metadata.GetTypeReference((TypeReferenceHandle)type).Name),
            HandleKind.TypeDefinition => (metadata.GetTypeDefinition((TypeDefinitionHandle)type).Namespace, metadata.GetTypeDefinition((TypeDefinitionHandle)type).Name),
            _ => default,
        };
        if (name.IsNil
            || !metadata.StringComparer.Equals(ns, "System.Diagnostics")
            || !metadata.StringComparer.Equals(name, "DebuggableAttribute"))
        {
            return false;
        }
        var reader = metadata.GetBlobReader(signature);
        _ = reader.ReadSignatureHeader();
        parameterCount = reader.ReadCompressedInteger();
        return true;
    }
}
