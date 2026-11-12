using Mono.Cecil;
using Mono.Cecil.Cil;

namespace STS2Mobile.GamePatcher;

internal static class AdapterPatches
{
    // The metrics uploader, the daily run's time server request and the feedback screen.
    private const int ExpectedHttpClients = 3;

    public static IEnumerable<PatchStep> Steps(ModuleDefinition gameAdapters) =>
    [
        new("The game's web requests go through the app's guard", true, GuardHttp),
        new("Save upgrades without run-time JSON code", true, StaticJsonNodes),
        new("Texture atlases read without run-time JSON code", true, patch => UseAtlasAdapter(patch, gameAdapters)),
    ];

    private static void GuardHttp(GamePatch patch)
    {
        int clients = 0;
        foreach (var method in patch.MethodsWithBodies)
            foreach (var instruction in method.Body.Instructions)
                if (instruction.OpCode == OpCodes.Newobj && instruction.Operand is MethodReference target && target.DeclaringType.FullName == "System.Net.Http.HttpClient")
                {
                    if (target.Parameters.Count != 0) throw new InvalidOperationException("Unexpected HTTP constructor: " + method.FullName);
                    instruction.Set(OpCodes.Call, patch.Adapter("GameHttp", "CreateClient"));
                    patch.Record(method.FullName, "Guard game HTTP including environment URL overrides.");
                    clients++;
                }
        patch.Expect(clients, ExpectedHttpClients, "game HTTP clients");
    }

    private static void StaticJsonNodes(GamePatch patch)
    {
        foreach (var method in patch.MethodsWithBodies)
            foreach (var instruction in method.Body.Instructions)
                if (instruction.Operand is GenericInstanceMethod generic && generic.DeclaringType.FullName == "System.Text.Json.Nodes.JsonArray" && generic.Name == "Add")
                {
                    string argument = generic.GenericArguments.Single().FullName;
                    string adapter = argument switch
                    {
                        "System.String" => "AddString",
                        "System.Text.Json.Nodes.JsonObject" => "AddObject",
                        _ => throw new InvalidOperationException("Unexpected generic JsonArray.Add: " + argument)
                    };
                    instruction.Set(OpCodes.Call, patch.Adapter("JsonNodes", adapter));
                    patch.Record(method.FullName, "Use static JsonNode creation in save migrations.");
                }
    }

    private static void UseAtlasAdapter(GamePatch patch, ModuleDefinition gameAdapters)
    {
        var deserialize = patch.Module.ImportReference(gameAdapters.GetType("STS2Mobile.GameAdapters.AtlasJson").Methods.Single(m => m.Name == "Deserialize"));
        // The method that reads an atlas's sheet changes name between game versions (LoadAtlasInternal in v0.111.0,
        // BuildAtlasData in v0.113.0), so find it by the one reflection-based TpSheetData read in AtlasManager.
        static bool ReadsSheet(Instruction i) => i.Operand is GenericInstanceMethod m && m.DeclaringType.FullName == "System.Text.Json.JsonSerializer"
            && m.Name == "Deserialize" && m.GenericArguments is [{ FullName: "MegaCrit.Sts2.Core.Assets.TpSheetData" }];
        var reads = patch.Type("MegaCrit.Sts2.Core.Assets.AtlasManager").Methods.Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions.Where(ReadsSheet).Select(i => (Method: m, Call: i))).ToArray();
        if (reads is not [var (atlas, call)])
            throw new InvalidOperationException($"Expected exactly one JsonSerializer.Deserialize<TpSheetData> in AtlasManager, found {reads.Length}.");
        if (call.Operand is not GenericInstanceMethod original || original.Parameters.Count != 2
            || original.Parameters[0].ParameterType.FullName != "System.String"
            || original.Parameters[1].ParameterType.FullName != "System.Text.Json.JsonSerializerOptions")
            throw new InvalidOperationException("AtlasManager reads its sheet with a JsonSerializer.Deserialize overload the adapter does not replace.");
        call.Set(OpCodes.Call, deserialize);
        patch.Record(atlas.FullName, "Use source-generated atlas JSON metadata instead of reflection-based serialization.");
    }
}
