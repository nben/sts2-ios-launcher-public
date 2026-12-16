using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Godot;
using HarmonyLib;
using Neighbour;

namespace SelfLoading;

// Every line it logs starts "SelfLoading:".
[HarmonyPatch]
internal static class MainMenuCreated
{
    private static bool _checked;

    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu:Create");

    private static void Postfix()
    {
        if (_checked) return;
        _checked = true;
        try { Check(); }
        catch (Exception error) { Line($"failed: {error.GetType().Name}: {error.Message}"); }
    }

    private static void Check()
    {
        string folder = Path.GetDirectoryName(typeof(MainMenuCreated).Assembly.Location)!;
        Line($"loaded from {Path.GetFileName(Path.GetDirectoryName(folder))}/{Path.GetFileName(folder)}");

        // Each line of the manifest is "<sha256> <path from the mod's folder>".
        var listed = File.ReadAllLines(Path.Combine(folder, "selfloading-variants.manifest"))
            .Where(line => line.Length > 0).Select(line => line.Split(' ', 2)).ToArray();
        foreach (var entry in listed)
        {
            using var file = File.OpenRead(Path.Combine(folder, entry[1]));
            if (Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant() != entry[0]) throw new InvalidDataException(entry[1] + " differs from its hash");
        }
        Line($"{listed.Length} files match the hashes in its manifest");

        AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(folder, "lib", "1.0", "Neighbour.dll"));
        UseNeighbour();

        using var assets = ZipFile.OpenRead(Path.Combine(folder, "assets.zip"));
        using var reader = new StreamReader(assets.GetEntry("data/greeting.txt")!.Open());
        Line($"assets.zip read in place: {reader.ReadToEnd().Trim()}");
    }

    // Its own method, so the reference to Neighbour is resolved after the library is loaded. The project is compiled against
    // a publicized Neighbour, as the mod template's Publicize option compiles a mod against the game.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseNeighbour()
    {
        Line($"neighbour library loaded by path: {Greeting.Text()}");
        new Harmony("selfloading.neighbour").Patch(AccessTools.Method(typeof(Greeting), nameof(Greeting.Text)),
            postfix: new HarmonyMethod(typeof(MainMenuCreated), nameof(AfterText)));
        Line($"neighbour library patched by Harmony: {Greeting.Text()}");
        Line($"neighbour library's private members reached directly: {Greeting.Name()} asked {Greeting._asked} times");
    }

    private static void AfterText(ref string __result) => __result += ", patched";

    private static void Line(string text) => GD.Print("SelfLoading: " + text);
}
