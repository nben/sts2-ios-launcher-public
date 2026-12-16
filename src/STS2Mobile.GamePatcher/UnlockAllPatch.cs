using Mono.Cecil.Cil;

namespace STS2Mobile.GamePatcher;

/// <summary>
/// Unlock all from the launcher's Tools screen: the game tells the app when it has read the player's progress, before its main menu, and
/// the app runs the game's own <c>unlock all</c> console command then, once. A build without that command plays without the step, and
/// Tools does not offer Unlock all.
/// </summary>
public static class UnlockAllPatch
{
    public const string Name = "Unlock all from the launcher";
    public const string Command = "MegaCrit.Sts2.Core.DevConsole.ConsoleCommands.UnlockConsoleCmd";

    internal static PatchStep Step => new(Name, false, Apply);

    private static void Apply(GamePatch patch)
    {
        var command = patch.Type(Command);
        bool runnable = command.Methods.Any(m => m.IsConstructor && !m.IsStatic && m.IsPublic && !m.HasParameters)
            && command.Methods.Any(m => m.Name == "Process" && m.IsPublic && m.Parameters.Count == 2 && m.Parameters[1].ParameterType.FullName == "System.String[]");
        if (!runnable) throw new InvalidOperationException(Command + " cannot be run the way the app runs it in this game version.");
        var method = patch.Method("MegaCrit.Sts2.Core.Saves.SaveManager", "InitProgressData");
        var loaded = patch.Adapter("RuntimeServices", "ProgressLoaded");
        var returns = method.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToArray();
        patch.Expect(returns.Length, 1, "returns from SaveManager.InitProgressData");
        var il = method.Body.GetILProcessor();
        foreach (var ret in returns)
        {
            // The return becomes the call, so a branch to it still makes the call; the value it returns stays on the stack.
            ret.Set(OpCodes.Call, loaded);
            il.InsertAfter(ret, il.Create(OpCodes.Ret));
        }
        patch.Record(method.FullName, "Tell the launcher the player's progress is read, for its queued Unlock all.");
    }
}
