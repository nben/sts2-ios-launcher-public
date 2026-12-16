using Mono.Cecil;
using Mono.Cecil.Cil;

// Harmony's replacement methods reference every method they call through MonoMod's importer, which keeps a field's custom
// modifiers but drops those of a method's return and parameters. Under the Cecil generator, which MonoMod picks on Mono,
// a call to an init-only setter (modreq(IsExternalInit)) or to an interface method with an `in` parameter then names a
// method that does not exist, and the replacement throws MissingMethodException. This adds them back the way the field
// import does, to each method reference the importer builds, before it is cached.
static class ImporterModifiers
{
    public static void Add(ModuleDefinition module)
    {
        var importer = module.GetType("MonoMod.Utils.MMReflectionImporter") ?? throw new InvalidOperationException("MMReflectionImporter is missing.");
        var importMethod = Import(importer, "System.Reflection.MethodBase");
        var cache = importer.Fields.Single(f => f.Name == "CachedMethods");

        // The new reference sits in local 0 when the method stores it in the cache, the last of four cache reads, after its
        // parameter loop.
        var instructions = importMethod.Body.Instructions;
        var reads = instructions.Where(i => i.OpCode == OpCodes.Ldfld && i.Operand == cache).ToArray();
        var store = reads[^1].Previous;
        if (reads.Length != 4 || store.OpCode != OpCodes.Ldarg_0 || store.Next.Next.Next.OpCode != OpCodes.Ldloc_0
            || importMethod.Body.Variables[0].VariableType.FullName != "Mono.Cecil.MethodReference"
            || instructions.Any(i => i.Operand == store || (i.Operand is Instruction[] targets && targets.Contains(store))))
            throw new InvalidOperationException("Unexpected MMReflectionImporter._ImportReference(MethodBase) body.");

        var restore = Restore(module, importer, Modified(module, importer));
        var il = importMethod.Body.GetILProcessor();
        il.InsertBefore(store, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(store, il.Create(OpCodes.Ldloc_0));
        il.InsertBefore(store, il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(store, il.Create(OpCodes.Call, restore));
    }

    private static MethodDefinition Import(TypeDefinition importer, string from) =>
        importer.Methods.Single(m => m.Name == "_ImportReference" && m.Parameters.Count == 3 && m.Parameters[0].ParameterType.FullName == from);

    // void RestoreModifiers(MethodReference reference, MethodBase method): the return's modifiers, then each parameter's.
    private static MethodDefinition Restore(ModuleDefinition module, TypeDefinition importer, MethodDefinition modified)
    {
        var cecilMethod = Cecil(module, "MethodReference");
        var parameterReference = Cecil(module, "ParameterReference");
        var parameterDefinition = Cecil(module, "ParameterDefinition");
        var methodInfo = Reflection(module, "MethodInfo");
        var parameterInfo = Reflection(module, "ParameterInfo");

        var method = new MethodDefinition("RestoreModifiers", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
        method.Parameters.Add(new ParameterDefinition("reference", ParameterAttributes.None, cecilMethod));
        method.Parameters.Add(new ParameterDefinition("method", ParameterAttributes.None, Reflection(module, "MethodBase")));
        method.Body.Variables.Add(new VariableDefinition(methodInfo));
        method.Body.Variables.Add(new VariableDefinition(new ArrayType(parameterInfo)));
        method.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
        method.Body.Variables.Add(new VariableDefinition(parameterDefinition));

        var collection = module.GetType("Mono.Collections.Generic.Collection`1");
        var item = new MethodReference("get_Item", collection.GenericParameters[0], new GenericInstanceType(collection) { GenericArguments = { parameterDefinition } }) { HasThis = true };
        item.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));

        var il = method.Body.GetILProcessor();
        var parameters = il.Create(OpCodes.Ldarg_2);
        var loop = il.Create(OpCodes.Ldarg_1);
        var check = il.Create(OpCodes.Ldloc_2);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Isinst, methodInfo);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Brfalse, parameters);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, Accessor(cecilMethod, "ReturnType", set: false));
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Callvirt, new MethodReference("get_ReturnParameter", parameterInfo, methodInfo) { HasThis = true });
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, modified);
        il.Emit(OpCodes.Callvirt, Accessor(cecilMethod, "ReturnType", set: true));
        il.Append(parameters);
        il.Emit(OpCodes.Callvirt, new MethodReference("GetParameters", new ArrayType(parameterInfo), Reflection(module, "MethodBase")) { HasThis = true });
        il.Emit(OpCodes.Stloc_1);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc_2);
        il.Emit(OpCodes.Br, check);
        il.Append(loop);
        il.Emit(OpCodes.Callvirt, Accessor(cecilMethod, "Parameters", set: false));
        il.Emit(OpCodes.Ldloc_2);
        il.Emit(OpCodes.Callvirt, item);
        il.Emit(OpCodes.Stloc_3);
        il.Emit(OpCodes.Ldloc_3);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc_3);
        il.Emit(OpCodes.Callvirt, Accessor(parameterReference, "ParameterType", set: false));
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldloc_2);
        il.Emit(OpCodes.Ldelem_Ref);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, modified);
        il.Emit(OpCodes.Callvirt, Accessor(parameterReference, "ParameterType", set: true));
        il.Emit(OpCodes.Ldloc_2);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc_2);
        il.Append(check);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Blt, loop);
        il.Emit(OpCodes.Ret);
        importer.Methods.Add(method);
        return method;
    }

    // TypeReference AddModifiers(TypeReference type, ParameterInfo parameter, IGenericParameterProvider context): the type
    // wrapped in the parameter's required modifiers, then its optional ones, in the field import's order.
    private static MethodDefinition Modified(ModuleDefinition module, TypeDefinition importer)
    {
        var importType = Import(importer, "System.Type");
        var typeReference = Cecil(module, "TypeReference");
        var parameterInfo = Reflection(module, "ParameterInfo");
        var types = new ArrayType(new TypeReference("System", "Type", module, module.TypeSystem.CoreLibrary));

        var method = new MethodDefinition("AddModifiers", MethodAttributes.Private | MethodAttributes.HideBySig, typeReference);
        var type = new ParameterDefinition("type", ParameterAttributes.None, typeReference);
        method.Parameters.Add(type);
        method.Parameters.Add(new ParameterDefinition("parameter", ParameterAttributes.None, parameterInfo));
        method.Parameters.Add(new ParameterDefinition("context", ParameterAttributes.None, Cecil(module, "IGenericParameterProvider")));
        method.Body.Variables.Add(new VariableDefinition(types));
        method.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));

        var il = method.Body.GetILProcessor();
        foreach (var (modifiers, wrapper) in new[] { ("GetRequiredCustomModifiers", "RequiredModifierType"), ("GetOptionalCustomModifiers", "OptionalModifierType") })
        {
            var loop = il.Create(OpCodes.Ldarg_0);
            var check = il.Create(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Callvirt, new MethodReference(modifiers, types, parameterInfo) { HasThis = true });
            il.Emit(OpCodes.Stloc_0);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Stloc_1);
            il.Emit(OpCodes.Br, check);
            il.Append(loop);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Ldelem_Ref);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, importType);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Newobj, Cecil(module, wrapper).Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 2));
            il.Emit(OpCodes.Starg, type);
            il.Emit(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc_1);
            il.Append(check);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_I4);
            il.Emit(OpCodes.Blt, loop);
        }
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ret);
        importer.Methods.Add(method);
        return method;
    }

    private static TypeDefinition Cecil(ModuleDefinition module, string name) =>
        module.GetType("Mono.Cecil." + name) ?? throw new InvalidOperationException($"Mono.Cecil.{name} is missing.");

    private static TypeReference Reflection(ModuleDefinition module, string name) =>
        new("System.Reflection", name, module, module.TypeSystem.CoreLibrary);

    private static MethodDefinition Accessor(TypeDefinition type, string property, bool set)
    {
        var found = type.Properties.Single(p => p.Name == property);
        return (set ? found.SetMethod : found.GetMethod) ?? throw new InvalidOperationException($"{type.Name}.{property} has no {(set ? "setter" : "getter")}.");
    }
}
