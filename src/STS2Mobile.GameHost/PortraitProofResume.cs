using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    internal static void VerifyOfflineSimulator()
    {
        string? bundle = Path.GetDirectoryName(OS.GetExecutablePath());
        if (bundle == null || !File.Exists(Path.Combine(bundle, "Frameworks", "libsts2_simulator_metal.dylib")))
            throw new InvalidOperationException("Offline Play verification requires the simulator app.");

        const string probe = "api.steampowered.com";
        bool refusedProbe = false;
        if (!NetworkNameCheck.Install(host =>
            {
                if (host == probe) refusedProbe = true;
                return false;
            }))
            throw new InvalidOperationException("Could not install the offline Play verification rule.");

        try { Dns.GetHostAddresses(probe); }
        catch (SocketException) when (refusedProbe)
        {
            GD.Print("Offline Play proof: the installed deny-all rule refused the Steam lookup before Play.");
            return;
        }
        throw new InvalidOperationException("The offline Play verification rule did not block the Steam lookup.");
    }

    private static async Task BackgroundStepAsync(SceneTree tree, string step, string result, List<string> results)
    {
        bool away = false, returned = false;
        void OnExit()
        {
            away = true;
            GD.Print($"Sequence focus lost: {step}");
        }
        void OnEnter()
        {
            if (!away) return;
            returned = true;
            GD.Print($"Sequence focus returned: {step}");
        }
        tree.Root.FocusExited += OnExit;
        tree.Root.FocusEntered += OnEnter;
        try
        {
            await TouchStepAsync(tree, step, result, results);
            if (!returned) throw new InvalidOperationException($"No background and foreground observed during {step}.");
        }
        finally
        {
            tree.Root.FocusExited -= OnExit;
            tree.Root.FocusEntered -= OnEnter;
        }
    }

    private static async Task ResumeSequenceAsync(SceneTree tree)
    {
        ClearNextStepFile();
        const string path = "user://proof-checkpoint.txt";
        if (!Godot.FileAccess.FileExists(path)) throw new InvalidOperationException("Missing saved run expectation.");
        string expected = Godot.FileAccess.GetFileAsString(path).Trim();
        Control? button = null;
        for (int frame = 0; frame < 300 && button == null; frame++)
        {
            button = FindScreen(tree, "NMainMenuContinueButton");
            await WaitFramesAsync(tree, 1);
        }
        if (button == null) throw new InvalidOperationException("Continue is unavailable.");
        await TapAsync(tree, CentreOf(button));
        object manager = StaticProp(GameType("MegaCrit.Sts2.Core.Runs.RunManager"), "Instance")!;
        string? actual = null;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            await WaitFramesAsync(tree, 6);
            object? run = Call(manager, "DebugOnlyGetState");
            if (run == null || Prop(run, "CurrentRoom") == null || FindScreen(tree, "NTopBar") == null) continue;
            if (Prop(run, "Players") is IEnumerable players && players.Cast<object>().FirstOrDefault() is { } player)
                actual = SequenceCheckpoint(player);
            if (actual == expected) break;
        }
        await TouchStepAsync(tree, "sequence-resumed", $"pass={actual == expected} expected=[{expected}] actual=[{actual}]", []);
        if (actual != expected) throw new InvalidOperationException("Continue did not restore the saved room and inventory.");
    }
}
