// Writes a copy of Harmony whose detour, method body reads and patch table lookups go to delegates the host installs in
// HarmonyLib.HostDetour, which tells the host where a PatchAll or PatchCategory call starts and ends, whose
// AccessTools.Identifiable resolves inherited methods without MonoMod's platform backend, and whose replacement methods
// keep the custom modifiers of the methods they call (ImporterModifiers.cs) and claim no default values they do not hold.
// Everything else is Harmony's own.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using STS2Mobile.Tools;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: HarmonyEdit <0Harmony.dll> <new output.dll>");
    return 2;
}
if (!DependencyPins.HarmonySha256.Contains(CecilHelpers.Sha256(args[0])))
    throw new InvalidOperationException("Unsupported 0Harmony assembly.");
if (File.Exists(args[1]) || Path.GetFullPath(args[1]).StartsWith(Path.GetDirectoryName(Path.GetFullPath(args[0]))! + Path.DirectorySeparatorChar))
    throw new InvalidOperationException("Use a new output file outside the package cache.");

using var module = ModuleDefinition.ReadModule(args[0]);
var tools = module.GetType("HarmonyLib.PatchTools") ?? throw new InvalidOperationException("HarmonyLib.PatchTools is missing.");
var detour = tools.Methods.Single(m => m.Name == "DetourMethod");
if (detour.Parameters.Count != 2 || detour.Parameters.Any(p => p.ParameterType.FullName != "System.Reflection.MethodBase"))
    throw new InvalidOperationException("Unexpected DetourMethod signature.");

var methodBase = detour.Parameters[0].ParameterType;
var open = new TypeReference("System", "Action`2", module, module.TypeSystem.CoreLibrary);
open.GenericParameters.Add(new GenericParameter(open));
open.GenericParameters.Add(new GenericParameter(open));
var action = open.MakeGenericInstanceType(methodBase, methodBase);
var host = new TypeDefinition("HarmonyLib", "HostDetour",
    TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.TypeSystem.Object);
var apply = new FieldDefinition("Apply", FieldAttributes.Public | FieldAttributes.Static, action);
host.Fields.Add(apply);
module.Types.Add(host);

var invoke = new MethodReference("Invoke", module.TypeSystem.Void, action) { HasThis = true };
invoke.Parameters.Add(new ParameterDefinition(open.GenericParameters[0]));
invoke.Parameters.Add(new ParameterDefinition(open.GenericParameters[1]));

detour.Body = new MethodBody(detour);
var il = detour.Body.GetILProcessor();
il.Emit(OpCodes.Ldsfld, apply);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Ldarg_1);
il.Emit(OpCodes.Callvirt, invoke);
il.Emit(OpCodes.Ret);

// Harmony reads a target's body again each time a patch is added or removed. After a redirect that body is the jump,
// so every read goes to the host, which answers with the body from before the first redirect.
var methodBody = new TypeReference("System.Reflection", "MethodBody", module, module.TypeSystem.CoreLibrary);
var func = new TypeReference("System", "Func`2", module, module.TypeSystem.CoreLibrary);
func.GenericParameters.Add(new GenericParameter(func));
func.GenericParameters.Add(new GenericParameter(func));
var reader = func.MakeGenericInstanceType(methodBase, methodBody);
var body = new FieldDefinition("Body", FieldAttributes.Public | FieldAttributes.Static, reader);
host.Fields.Add(body);
var read = new MethodReference("Invoke", func.GenericParameters[1], reader) { HasThis = true };
read.Parameters.Add(new ParameterDefinition(func.GenericParameters[0]));
var getBody = new MethodDefinition("GetBody", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, methodBody);
getBody.Parameters.Add(new ParameterDefinition("method", ParameterAttributes.None, methodBase));
il = getBody.Body.GetILProcessor();
il.Emit(OpCodes.Ldsfld, body);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Callvirt, read);
il.Emit(OpCodes.Ret);
host.Methods.Add(getBody);

var reads = 0;
foreach (var type in module.GetTypes())
    foreach (var method in type.Methods.Where(m => m.HasBody && m != getBody))
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is MethodReference { Name: "GetMethodBody", Parameters.Count: 0 } called &&
                called.DeclaringType.Namespace == "System.Reflection")
            {
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = getBody;
                reads++;
            }
        }
// Harmony 2.4.2 reads method bodies in five places, the same in both pinned builds.
const int expectedReads = 5;
if (reads != expectedReads)
    throw new InvalidOperationException($"Expected exactly {expectedReads} method body reads, found {reads}.");

// The runtime hands out new method objects after an update, and Harmony's patch table is keyed by the object,
// so both of its lookups first ask the host for the one object that stands for the method.
var same = func.MakeGenericInstanceType(methodBase, methodBase);
var identity = new FieldDefinition("Identity", FieldAttributes.Public | FieldAttributes.Static, same);
host.Fields.Add(identity);
var identify = new MethodReference("Invoke", func.GenericParameters[1], same) { HasThis = true };
identify.Parameters.Add(new ParameterDefinition(func.GenericParameters[0]));
var state = module.GetType("HarmonyLib.HarmonySharedState") ?? throw new InvalidOperationException("HarmonyLib.HarmonySharedState is missing.");
var keyed = state.Methods.Where(m => m.Name is "GetPatchInfo" or "UpdatePatchInfo").ToArray();
if (keyed.Length != 2 || keyed.Any(m => !m.IsStatic || !m.HasBody || m.Parameters.Count == 0 || m.Parameters[0].ParameterType.FullName != "System.Reflection.MethodBase"))
    throw new InvalidOperationException("Unexpected GetPatchInfo or UpdatePatchInfo signature.");
foreach (var lookup in keyed)
{
    il = lookup.Body.GetILProcessor();
    var first = lookup.Body.Instructions[0];
    il.InsertBefore(first, il.Create(OpCodes.Ldsfld, identity));
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, il.Create(OpCodes.Callvirt, identify));
    il.InsertBefore(first, il.Create(OpCodes.Starg, lookup.Parameters[0]));
}

// Each detour is an update of the game's assembly, so the host holds the detours of one PatchAll or PatchCategory call and
// applies them together when it returns. The overloads without an assembly find the caller's from the stack and call these,
// so these are bracketed in place rather than wrapped in a new frame.
var flag = new TypeReference("System", "Action`1", module, module.TypeSystem.CoreLibrary);
flag.GenericParameters.Add(new GenericParameter(flag));
var batching = flag.MakeGenericInstanceType(module.TypeSystem.Boolean);
var batch = new FieldDefinition("Batch", FieldAttributes.Public | FieldAttributes.Static, batching);
host.Fields.Add(batch);
var signal = new MethodReference("Invoke", module.TypeSystem.Void, batching) { HasThis = true };
signal.Parameters.Add(new ParameterDefinition(flag.GenericParameters[0]));
var harmony = module.GetType("HarmonyLib.Harmony") ?? throw new InvalidOperationException("HarmonyLib.Harmony is missing.");
var batched = harmony.Methods.Where(m => m.Name is "PatchAll" or "PatchAllUncategorized" or "PatchCategory"
    && m.Parameters.Count > 0 && m.Parameters[0].ParameterType.FullName == "System.Reflection.Assembly").ToArray();
if (batched.Length != 3 || batched.Any(m => m.IsStatic || m.ReturnType.FullName != "System.Void"))
    throw new InvalidOperationException("Unexpected PatchAll, PatchAllUncategorized or PatchCategory overloads.");
foreach (var method in batched)
{
    il = method.Body.GetILProcessor();
    var start = method.Body.Instructions[0];
    var end = il.Create(OpCodes.Ret);
    foreach (var exit in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
    {
        exit.OpCode = OpCodes.Leave;
        exit.Operand = end;
    }
    il.InsertBefore(start, il.Create(OpCodes.Ldsfld, batch));
    il.InsertBefore(start, il.Create(OpCodes.Ldc_I4_1));
    il.InsertBefore(start, il.Create(OpCodes.Callvirt, signal));
    var handler = il.Create(OpCodes.Ldsfld, batch);
    il.Append(handler);
    il.Append(il.Create(OpCodes.Ldc_I4_0));
    il.Append(il.Create(OpCodes.Callvirt, signal));
    il.Append(il.Create(OpCodes.Endfinally));
    il.Append(end);
    method.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
    {
        TryStart = start, TryEnd = handler, HandlerStart = handler, HandlerEnd = end,
    });
}

ImporterModifiers.Add(module);

// Harmony gives a replacement's parameters the original's attributes but not their default values, so under MonoMod's Cecil
// generator a parameter is flagged as having a default with none stored. Mono's reflection aborts the process on that, for
// example when an exception's stack trace names the replacement. The detour passes every argument, so the flag goes.
var patcherTools = module.GetType("HarmonyLib.MethodPatcherTools") ?? throw new InvalidOperationException("HarmonyLib.MethodPatcherTools is missing.");
var createReplacement = patcherTools.Methods.Single(m => m.Name == "CreateDynamicMethod");
var copiedAttributes = createReplacement.Body.Instructions
    .Where(i => i.Operand is MethodReference { Name: "set_Attributes" } set && set.DeclaringType.FullName == "Mono.Cecil.ParameterDefinition")
    .ToArray();
if (copiedAttributes.Length != 1)
    throw new InvalidOperationException($"Expected one copy of parameter attributes in CreateDynamicMethod, found {copiedAttributes.Length}.");
il = createReplacement.Body.GetILProcessor();
il.InsertBefore(copiedAttributes[0], il.Create(OpCodes.Ldc_I4, ~(int)ParameterAttributes.HasDefault & 0xFFFF));
il.InsertBefore(copiedAttributes[0], il.Create(OpCodes.And));

// After the edits above, AccessTools.Identifiable is the only HarmonyLib call into MonoMod.Core.Platforms.PlatformTriple. On
// a physical iPhone, uname().machine is the hardware model (for example "iPhone12,3"), which MonoMod's PlatformDetection does
// not match to Arm64, so MacOSSystem's constructor would throw NotImplementedException. Because detours go through HostDetour
// rather than MonoMod's native backend, MonoMod never pins methods, so normalizing ReflectedType to DeclaringType is enough.
var accessTools = module.GetType("HarmonyLib.AccessTools") ?? throw new InvalidOperationException("HarmonyLib.AccessTools is missing.");
var identifiable = accessTools.Methods.Single(m => m.Name == "Identifiable");
if (!identifiable.IsStatic || !identifiable.HasBody || identifiable.Parameters.Count != 1
    || identifiable.Parameters[0].ParameterType.FullName != "System.Reflection.MethodInfo"
    || identifiable.ReturnType.FullName != "System.Reflection.MethodInfo"
    || !identifiable.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "get_Current" } m
        && m.DeclaringType.FullName == "MonoMod.Core.Platforms.PlatformTriple"))
    throw new InvalidOperationException("Unexpected AccessTools.Identifiable signature or body.");

var methodInfo = identifiable.ReturnType;
var memberInfo = new TypeReference("System.Reflection", "MemberInfo", module, module.TypeSystem.CoreLibrary);
var systemType = new TypeReference("System", "Type", module, module.TypeSystem.CoreLibrary);
var runtimeMethodHandle = new TypeReference("System", "RuntimeMethodHandle", module, module.TypeSystem.CoreLibrary, true);
var runtimeTypeHandle = new TypeReference("System", "RuntimeTypeHandle", module, module.TypeSystem.CoreLibrary, true);
var argumentNullException = new TypeReference("System", "ArgumentNullException", module, module.TypeSystem.CoreLibrary);
var argumentNullCtor = new MethodReference(".ctor", module.TypeSystem.Void, argumentNullException) { HasThis = true };
argumentNullCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var getDeclaringType = new MethodReference("get_DeclaringType", systemType, memberInfo) { HasThis = true };
var getReflectedType = new MethodReference("get_ReflectedType", systemType, memberInfo) { HasThis = true };
var getMethodHandle = new MethodReference("get_MethodHandle", runtimeMethodHandle, methodBase) { HasThis = true };
var getTypeHandle = new MethodReference("get_TypeHandle", runtimeTypeHandle, systemType) { HasThis = true };
var getMethodFromHandle = new MethodReference("GetMethodFromHandle", methodBase, methodBase);
getMethodFromHandle.Parameters.Add(new ParameterDefinition(runtimeMethodHandle));
getMethodFromHandle.Parameters.Add(new ParameterDefinition(runtimeTypeHandle));

identifiable.Body = new MethodBody(identifiable) { InitLocals = true };
identifiable.Body.Variables.Add(new VariableDefinition(systemType));
il = identifiable.Body.GetILProcessor();
var nonNull = il.Create(OpCodes.Ldarg_0);
var returnOriginal = il.Create(OpCodes.Ldarg_0);
var done = il.Create(OpCodes.Ret);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Brtrue, nonNull);
il.Emit(OpCodes.Ldstr, "method");
il.Emit(OpCodes.Newobj, argumentNullCtor);
il.Emit(OpCodes.Throw);
il.Append(nonNull);
il.Emit(OpCodes.Callvirt, getDeclaringType);
il.Emit(OpCodes.Stloc_0);
il.Emit(OpCodes.Ldloc_0);
il.Emit(OpCodes.Brfalse, returnOriginal);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Callvirt, getReflectedType);
il.Emit(OpCodes.Ldloc_0);
il.Emit(OpCodes.Beq, returnOriginal);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Callvirt, getMethodHandle);
il.Emit(OpCodes.Ldloc_0);
il.Emit(OpCodes.Callvirt, getTypeHandle);
il.Emit(OpCodes.Call, getMethodFromHandle);
il.Emit(OpCodes.Isinst, methodInfo);
il.Emit(OpCodes.Dup);
il.Emit(OpCodes.Brtrue, done);
il.Emit(OpCodes.Pop);
il.Append(returnOriginal);
il.Append(done);

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
module.Write(args[1]);
Console.WriteLine($"Redirected the detour, {reads} body reads and {keyed.Length} patch table lookups, batched {batched.Length} patching calls, bypassed PlatformTriple in Identifiable, kept method modifiers and dropped default flags without values in {args[1]}");
return 0;
