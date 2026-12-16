using Mono.Cecil;
using Mono.Cecil.Cil;

namespace STS2Mobile.GamePatcher;

// Mods: the game's own loader runs (consent, toggles, dependencies, versions, separate modded saves),
// but it reads only the manifests the app published for this start, and it loads mod code only through
// the app: a mod woven in at preparation, or the DLL of an imported mod stored with code, whose PatchAll
// runs on the app's own Harmony copy, which applies patches as Mono hot reload updates because iOS allows
// no JIT. Every redirect fails closed.
internal static class ModLoaderPatches
{
    private const string ModManager = "MegaCrit.Sts2.Core.Modding.ModManager";

    public static IEnumerable<PatchStep> Steps =>
    [
        new("Mods from the app's own folder", false, patch =>
        {
            var scan = StateMachineBody(patch.Method(ModManager, "Initialize"));
            Only(scan, i => Calls(i, "Godot.OS", "GetExecutablePath"), "executable path").Operand = patch.Adapter("BuiltInMods", "ModLoaderAnchor");
            patch.Record(scan.FullName, "Look for mods in the app's own mods folder, not inside the read-only app bundle.");
        }),
        new("No Steam Workshop check", true, patch =>
            patch.Complete(patch.Method(ModManager, "CheckSteamBranchSupport"), "The game's own Steam Workshop query needs Steamworks; Workshop mods come through the launcher's importer.")),
        new("Only manifests the app published", true, patch =>
        {
            var read = patch.Method(ModManager, "ReadModManifest");
            if (!read.IsStatic || read.Parameters.FirstOrDefault()?.ParameterType.FullName != "System.String" || read.ReturnType.IsValueType)
                throw new InvalidOperationException("Unexpected signature of ReadModManifest.");
            var il = read.Body.GetILProcessor();
            var first = read.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, patch.Adapter("BuiltInMods", "ReadsManifest")));
            il.InsertBefore(first, il.Create(OpCodes.Brtrue, first));
            il.InsertBefore(first, il.Create(OpCodes.Ldnull));
            il.InsertBefore(first, il.Create(OpCodes.Ret));
            patch.Record(read.FullName, "The loader reads a .json file as a mod manifest only when the app published it for this start.");
        }),
        new("Mod code only from the app", true, LoadModsFromTheApp),
        new("Mods screen opens Files", false, patch =>
            patch.Replace(patch.Method("MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModdingScreen", "OnGetModsPressed"),
                "The Steam Workshop button opens the Files picker for a mod's .zip; the host checks it and asks before installing a mod with code.", il =>
                {
                    il.Emit(OpCodes.Call, patch.Adapter("ModImportRequests", "Request"));
                    il.Emit(OpCodes.Ret);
                })),
        new("No Harmony in the game's assembly", true, patch =>
        {
            var harmony = patch.Method(ModManager, "HasHarmonyPatches");
            var resolve = patch.Method(ModManager, "HandleAssemblyResolveFailure");
            patch.Noop(harmony, "Says no without asking Harmony, so a launch with mods off loads none. Only the removed crash reporter and the feedback form's modded flag ask, and that flag also follows the loaded mods.");
            patch.Noop(resolve, "Resolves nothing: its fallback names the game's own Harmony. A mod's references to sts2 and to the app's Harmony resolve by name.");
        }),
    ];

    /// <summary>
    /// For the assembly the launcher loads with mods on only (<c>sts2.dll</c>), so the plain one keeps the played bytes: the game's
    /// mods agreement is the launcher's switch (<see cref="STS2Mobile.Platform.ModLaunchSettings"/>), not its Settings &gt; Mods popup,
    /// whose Load button quits the game. The save file's setting is left as it is. A build without the getter is
    /// left to ask the player itself, with a note.
    /// </summary>
    public static List<PatchChange> AgreeToMods(AssemblyDefinition game, ModuleDefinition platform, bool tolerant)
    {
        var patch = new GamePatch(game, platform) { Tolerant = tolerant };
        MethodDefinition getter;
        try { getter = patch.Method(ModManager, "get_PlayerAgreedToModLoading"); }
        catch (InvalidOperationException error) when (tolerant)
        {
            return [new PatchChange(ModManager + ".PlayerAgreedToModLoading", null, "Not changed: " + error.Message + " The game asks for the mods agreement itself.")];
        }
        patch.Replace(getter, "The launcher's mods switch is the player's agreement; the game's own popup would quit the game to apply it.", il =>
        {
            il.Emit(OpCodes.Call, patch.Adapter("ModLaunchSettings", "PlayerAgreedToModLoading"));
            il.Emit(OpCodes.Ret);
        });
        return patch.Changes;
    }

    /// <summary>
    /// For <c>sts2.dll</c> only: mods patch the game with hot reload updates, and Mono applies one only to an assembly whose
    /// <c>DebuggableAttribute</c> turns optimizations off. The game is a release build, so its attribute does not.
    /// </summary>
    public static PatchChange MarkUpdatable(AssemblyDefinition game)
    {
        const int disableOptimizations = 0x100;
        var debuggable = game.CustomAttributes.Where(a => a.AttributeType.FullName == "System.Diagnostics.DebuggableAttribute").ToList();
        if (debuggable is not [{ ConstructorArguments: [var modes] } attribute])
            throw new InvalidOperationException("The game has no DebuggableAttribute(DebuggingModes) to mark it updatable.");
        attribute.ConstructorArguments[0] = new CustomAttributeArgument(modes.Type, Convert.ToInt32(modes.Value) | disableOptimizations);
        return new PatchChange(null, game.Name.Name, "Optimizations off in the assembly's DebuggableAttribute, so mods can patch it with hot reload updates.");
    }

    private static void LoadModsFromTheApp(GamePatch patch)
    {
        var load = patch.Method(ModManager, "TryLoadMod");
        var fromPath = Only(load, i => Calls(i, "System.Runtime.Loader.AssemblyLoadContext", "LoadFromAssemblyPath"), "assembly load");
        if (fromPath.Previous.OpCode.Code is not (Code.Ldloc or Code.Ldloc_S or Code.Ldloc_0 or Code.Ldloc_1 or Code.Ldloc_2 or Code.Ldloc_3))
            throw new InvalidOperationException("Unexpected assembly path in TryLoadMod.");
        var assemblyPath = fromPath.Previous.GetLocal(load.Body);
        var fileCheck = Only(load, i => Calls(i, "MegaCrit.Sts2.Core.Modding.IModManagerFileIo", "FileExists") && i.Previous.IsLoad(assemblyPath, load.Body), "assembly file check");
        var loadContext = Only(load, i => Calls(i, "System.Runtime.Loader.AssemblyLoadContext", "GetLoadContext"), "load context");
        var harmony = Only(load, i => i.OpCode == OpCodes.Newobj && Calls(i, "HarmonyLib.Harmony", ".ctor"), "Harmony instance");
        var patchAll = Only(load, i => Calls(i, "HarmonyLib.Harmony", "PatchAll"), "Harmony.PatchAll");

        fileCheck.Set(OpCodes.Call, patch.Adapter("BuiltInMods", "AssemblyFileExists"));
        loadContext.Set(OpCodes.Call, patch.Adapter("BuiltInMods", "LoadContext"));
        fromPath.Set(OpCodes.Call, patch.Adapter("BuiltInMods", "LoadFromAssemblyPath"));
        harmony.Set(OpCodes.Call, patch.Adapter("BuiltInMods", "CreatePatcher"));
        patchAll.Set(OpCodes.Call, patch.Adapter("BuiltInMods", "PatchAll"));
        foreach (var local in load.Body.Variables.Where(v => v.VariableType.FullName == "HarmonyLib.Harmony")) local.VariableType = patch.Module.TypeSystem.Object;
        patch.Record(load.FullName, "Mod code loads only through the app: a woven mod, or the DLL of an imported mod the app published, with PatchAll on the app's Harmony copy.");
    }

    private static MethodDefinition StateMachineBody(MethodDefinition method) =>
        method.CustomAttributes.SingleOrDefault(a => a.AttributeType.Name == "AsyncStateMachineAttribute") is { } machine
            ? ((TypeReference)machine.ConstructorArguments[0].Value).Resolve().Methods.Single(m => m.Name == "MoveNext") : method;

    private static Instruction Only(MethodDefinition method, Func<Instruction, bool> match, string what) =>
        method.Body.Instructions.Where(match).ToArray() is [var single] ? single
            : throw new InvalidOperationException($"Expected exactly one {what} in {method.FullName}.");

    private static bool Calls(Instruction i, string type, string name) => i.Operand is MethodReference r && r.DeclaringType.FullName == type && r.Name == name;
}
