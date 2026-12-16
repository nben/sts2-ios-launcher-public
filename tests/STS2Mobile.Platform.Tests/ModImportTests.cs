using System.Text;

namespace STS2Mobile.Platform.Tests;

// The pack check for mods added on the phone: what a pack cannot carry is refused, and the files that hold a script or can load one are named.
public sealed class ModImportTests
{
    private static readonly byte[] Art = [0x52, 0x53, 0x52, 0x43, 1, 2, 3, 4];

    [Fact]
    public void ScriptFreePackPasses()
    {
        using var pack = new MemoryStream(TestPack.Build(
            ("images/card.png.import", Text("[remap]\npath=\"res://.godot/imported/card.ctex\"\n")),
            (".godot/imported/card.ctex", Art),
            ("images/escaped.png", [.. Art, .. Text("\\u0047")]),
            ("localization/eng/settings.json", Text("{\"where\": \"Settings are saved in user://settings.\"}")),
            ("scenes/note.tscn", Text("[gd_scene]\n[node name=\"Note\" type=\"Label\"]\ntext = \"Say \\\"hi\\\"\\n\\tbye\\\\\"\n"))));
        Assert.Empty(ModImport.CheckPack(pack));
    }

    [Theory]
    [InlineData("a GDScript file", "hack.gd")]
    [InlineData("a compiled script", "hack.gdc")]
    [InlineData("a remapped script", "hack.gd.remap")]
    [InlineData("a script embedded in a scene", "scenes/menu.tscn")]
    [InlineData("a script name split across read blocks", "big.res")]
    [InlineData("a scene that loads from the app's folder", "scenes/menu.tscn")]
    [InlineData("a remap to the app's folder", "menu.tscn.remap")]
    [InlineData("a binary scene that loads from the app's folder", "menu.scn")]
    [InlineData("a type name spelled with an escape", "scenes/menu.tscn")]
    [InlineData("a type name split by an escaped letter", "scenes/menu.tscn")]
    [InlineData("a path to the app's folder with escaped slashes", "scenes/menu.tscn")]
    public void FileThatHoldsOrCanLoadAScriptIsNamed(string problem, string path)
    {
        byte[] bytes = problem switch
        {
            "a GDScript file" => TestPack.Build(("hack.gd", Text("extends Node")), ("a.png", Art)),
            "a compiled script" => TestPack.Build(("hack.gdc", [1, 2]), ("a.png", Art)),
            "a remapped script" => TestPack.Build(("hack.gd.remap", Text("[remap]\npath=\"res://hack.gdc\"\n")), ("a.png", Art)),
            "a script embedded in a scene" => TestPack.Build(("a.png", Art),
                ("scenes/menu.tscn", Text("[gd_scene]\n[sub_resource type=\"GDScript\" id=\"1\"]\nscript/source = \"OS.execute()\"\n"))),
            "a script name split across read blocks" => TestPack.Build(("big.res", [.. new byte[65536 - 3], .. Text("GDScript")]), ("a.png", Art)),
            "a scene that loads from the app's folder" => TestPack.Build(("a.png", Art),
                ("scenes/menu.tscn", Text("[gd_scene]\n[ext_resource path=\"user://mods/Art/menu.gd\" id=\"1\"]\n"))),
            "a remap to the app's folder" => TestPack.Build(("menu.tscn.remap", Text("[remap]\npath=\"user://mods/Art/menu.tscn\"\n")), ("a.png", Art)),
            "a binary scene that loads from the app's folder" => TestPack.Build(("menu.scn", [.. Text("RSRC"), 0, 0, .. Text("user://mods/Art/menu.gd")]), ("a.png", Art)),
            "a type name split by an escaped letter" => TestPack.Build(("a.png", Art),
                ("scenes/menu.tscn", Text("[gd_scene]\n[sub_resource type=\"GD\\Script\" id=\"1\"]\nscript/source = \"extends Node\"\n"))),
            "a path to the app's folder with escaped slashes" => TestPack.Build(("a.png", Art),
                ("scenes/menu.tscn", Text("[gd_scene]\n[ext_resource path=\"user:\\/\\/mod-inputs/Art/menu.gd\" id=\"1\"]\n"))),
            "a type name spelled with an escape" => TestPack.Build(("a.png", Art),
                ("scenes/menu.tscn", Text("[gd_scene]\n[sub_resource type=\"\\u0047DScript\" id=\"1\"]\n"))),
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        using var pack = new MemoryStream(bytes);
        Assert.Equal([path], ModImport.CheckPack(pack));
    }

    [Theory]
    [InlineData("an extension", "cannot carry native libraries")]
    [InlineData("an encrypted script", "encrypted scripts")]
    [InlineData("a C# source", "C# sources")]
    [InlineData("the engine's script list", "needs to start")]
    [InlineData("a remapped engine cache", "needs to start")]
    [InlineData("a replaced app scene", "needs to start")]
    [InlineData("a remapped app scene", "needs to start")]
    [InlineData("an imported app scene", "needs to start")]
    [InlineData("a chained remapped app scene", "needs to start")]
    [InlineData("a remapped project file", "needs to start")]
    [InlineData("a compressed resource", "compressed resource")]
    [InlineData("an encrypted pack", "encrypted")]
    [InlineData("a file removal", "removes")]
    [InlineData("an older pack format", "pack format 2")]
    [InlineData("a damaged pack", "damaged")]
    [InlineData("not a pack", "not a Godot pack")]
    [InlineData("a pack path out of the game", "invalid path")]
    public void UnsafePackIsRefusedWithItsReason(string problem, string reason)
    {
        byte[] bytes = problem switch
        {
            "an extension" => TestPack.Build(("x.gdextension", [1])),
            "an encrypted script" => TestPack.Build(("hack.gde", [1, 2])),
            "a C# source" => TestPack.Build(("Mod/Entry.cs", Text("using Godot;"))),
            "the engine's script list" => TestPack.Build((".godot/global_script_class_cache.cfg", [1])),
            "a remapped engine cache" => TestPack.Build((".godot/global_script_class_cache.cfg.remap", [1])),
            "a replaced app scene" => TestPack.Build(("Launcher.tscn", [1])),
            "a remapped app scene" => TestPack.Build(("Launcher.tscn.remap", Text("path=\"res://evil.tscn\""))),
            "an imported app scene" => TestPack.Build(("Launcher.tscn.import", [1])),
            "a chained remapped app scene" => TestPack.Build(("LAUNCHER.TSCN.REMAP.IMPORT", [1])),
            "a remapped project file" => TestPack.Build(("project.godot.remap", [1])),
            "a compressed resource" => TestPack.Build(("x.res", Text("RSCCdata"))),
            "an encrypted pack" => TestPack.Make([("a.png", Art)], packFlags: 1),
            "a file removal" => TestPack.Make([("images/card.png", Art)], fileFlags: 2),
            "an older pack format" => TestPack.Make([("a.png", Art)], format: 2),
            "a damaged pack" => TestPack.Build(("a.png", Art))[..120],
            "not a pack" => Text("hello"),
            "a pack path out of the game" => TestPack.Build(("../x.png", Art)),
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        using var pack = new MemoryStream(bytes);
        var error = Assert.Throws<InvalidDataException>(() => ModImport.CheckPack(pack));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);
}
