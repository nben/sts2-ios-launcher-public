using System;
using System.Reflection;
using Godot;
using Godot.Bridge;
using HarmonyLib;

namespace ScriptScene;

// No initializer: the game's loader applies this with its own Harmony.PatchAll. Every line it logs starts "ScriptScene:".
[HarmonyPatch]
internal static class MainMenuCreated
{
    private const string OwnScene = "res://ScriptScene/check_panel.tscn";
    private const string BaseLibScene = "res://BaseLib/scenes/LogWindow.tscn";
    private static bool _checked;

    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu:Create");

    private static void Postfix()
    {
        if (_checked) return;
        _checked = true;
        try
        {
            // The mod template's initializer makes this call; without it Godot knows no script for the scene's path.
            ScriptManagerBridge.LookupScriptsInAssembly(typeof(CheckPanel).Assembly);
            CheckOwnScene();
            if (ResourceLoader.Exists(BaseLibScene)) CheckBaseLibScene();
        }
        catch (Exception error)
        {
            Line($"failed: {error.GetType().Name}: {error.Message}");
        }
    }

    private static void CheckOwnScene()
    {
        var node = GD.Load<PackedScene>(OwnScene).Instantiate();
        if (node is not CheckPanel panel)
        {
            Line($"own scene instantiated as {node.GetType().FullName}, not {typeof(CheckPanel).FullName}");
            node.Free();
            return;
        }
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(panel);
        Line($"own scene instantiated as {panel.GetType().FullName}, exported Marker {panel.Marker}, _Ready called {panel.ReadyCalled}");
        panel.QueueFree();
    }

    private static void CheckBaseLibScene()
    {
        var node = GD.Load<PackedScene>(BaseLibScene).Instantiate();
        Line($"BaseLib's log window instantiated as {node.GetType().FullName} from {node.GetType().Assembly.GetName().Name}");
        node.Free();
    }

    private static void Line(string text) => GD.Print("ScriptScene: " + text);
}
