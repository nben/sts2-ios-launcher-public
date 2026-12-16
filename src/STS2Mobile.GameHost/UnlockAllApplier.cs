using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// The launcher's queued Unlock all: the game's own <c>unlock all</c> console command, run once when the game has read the player's
/// progress and before its main menu (the "Unlock all from the launcher" patch). The command saves the progress itself.
/// </summary>
internal static class UnlockAllApplier
{
    private const string Command = "MegaCrit.Sts2.Core.DevConsole.ConsoleCommands.UnlockConsoleCmd";

    /// <summary>Has the game apply a queued request when it has read the progress. A game prepared without the patch never does, and the request stays queued.</summary>
    public static void Bind(string launcherFolder) => RuntimeServices.WhenProgressLoaded(() => ApplyIfQueued(launcherFolder));

    private static void ApplyIfQueued(string launcherFolder)
    {
        try
        {
            if (!UnlockAllRequest.Take(launcherFolder)) return;
            // Reached by name through its public members: compiled against, the command would be on the list every game build must have,
            // and a build without it would be refused rather than play without Unlock all.
            var command = typeof(SaveManager).Assembly.GetType(Command, throwOnError: true)!;
            var process = command.GetMethod("Process", BindingFlags.Public | BindingFlags.Instance)!;
            object result = process.Invoke(Activator.CreateInstance(command), [null, new[] { "all" }])!;
            bool success = (bool)result.GetType().GetField("success")!.GetValue(result)!;
            string message = (string)result.GetType().GetField("msg")!.GetValue(result)!;
            if (success) GD.Print("Unlock all from the launcher: ", message.Trim());
            else GD.PushError("Unlock all from the launcher was refused: " + message);
        }
        catch (Exception error)
        {
            // The player's progress stays as the game read it, and the backup made before queueing is still there.
            GD.PushError("Unlock all from the launcher failed: " + error);
        }
    }
}
