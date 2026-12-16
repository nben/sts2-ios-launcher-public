using System.Text.Json;
using Mono.Cecil;
using STS2Mobile.Platform;

namespace STS2Mobile.GamePatcher.Tests;

public sealed class ImportedModFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("imported-mod-folder-").FullName;
    private string Inputs => Path.Combine(_root, "mod-inputs");
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(string id, bool code = true, bool pack = true, string[]? dependencies = null)
    {
        string folder = Path.Combine(Inputs, id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, id + ".json"), JsonSerializer.Serialize(new { id, has_dll = code, has_pck = pack, dependencies = dependencies ?? [] }));
        if (code) File.WriteAllText(Path.Combine(folder, id + ".dll"), "source code metadata");
        if (pack)
        {
            File.WriteAllText(Path.Combine(folder, id + ".pck"), "original pack");
            File.WriteAllText(Path.Combine(folder, "prepared.pck"), "cleaned pack");
        }
        return folder;
    }

    [Fact]
    public void ListsTheCodeModsAndSkipsResourceModsAndInterruptedImports()
    {
        Add("Zed");
        Add("Resources", code: false);
        Add("Alpha", pack: false);
        Directory.CreateDirectory(Path.Combine(Inputs, ".incoming-interrupted"));
        Assert.Equal(["Alpha", "Zed"], ImportedModFolder.CodeModsOn(Inputs));
    }

    [Fact]
    public void ACodeModWithoutItsPreparedPackIsRefused()
    {
        File.Delete(Path.Combine(Add("Example"), "prepared.pck"));
        Assert.Contains("prepared.pck", Assert.Throws<InvalidDataException>(() => ImportedModFolder.CodeModsOn(Inputs)).Message);
    }

    [Theory]
    [InlineData("sts2")]
    [InlineData("sts2.unmodded")]
    [InlineData("GodotSharp")]
    [InlineData("STS2Mobile.Platform")]
    public void RefusesGameOrAppAssemblyNames(string id)
    {
        Add(id);
        Assert.Throws<InvalidDataException>(() => ImportedModFolder.CodeModsOn(Inputs));
    }

    [Fact]
    public void InvalidImportsBecomeAResultInsteadOfThrowingFromForApp()
    {
        string folder = Add("Broken");
        File.Delete(Path.Combine(folder, "Broken.dll"));
        string game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(game, "original"));
        File.WriteAllText(Path.Combine(game, "original", "sts2.dll"), "game");
        var preparation = InstalledGame.WithoutBuiltIns(game);
        var result = preparation.Run();
        Assert.Equal(PreparationStatus.Refused, result.Status);
        Assert.Contains("imported mods", result.Message);
        Assert.Contains("Broken.dll", result.Message);
    }

    [Fact]
    public void TheLaunchersCheckAfterAChangeNamesABrokenImportAndBuildsNothing()
    {
        string game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(game, "original"));
        File.WriteAllText(Path.Combine(game, "original", "sts2.dll"), "game");
        Add("Fine");
        Assert.Null(InstalledGame.WithoutBuiltIns(game).CheckMods());
        File.Delete(Path.Combine(Add("Broken"), "Broken.dll"));
        Assert.Contains("Broken.dll", InstalledGame.WithoutBuiltIns(game).CheckMods());
    }

    [Fact]
    public void TurnedOffModsAreLeftOut()
    {
        Add("Kept");
        Add("Off");
        Assert.Equal(["Kept"], ImportedModFolder.CodeModsOn(Inputs, ModSelectionSettings.Empty.WithEnabled("Off", false)));
    }

    [Theory]
    [InlineData("2.4.2.0")]
    [InlineData("2.3.6.0")]
    public void ImportedCodeModsAreNeverWovenWhateverHarmonyTheGameUses(string gameHarmony)
    {
        string game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(game, "original"));
        using (var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("sts2", new Version(1, 0)), "sts2", ModuleKind.Dll))
        {
            assembly.MainModule.AssemblyReferences.Add(new AssemblyNameReference("0Harmony", Version.Parse(gameHarmony)));
            assembly.Write(Path.Combine(game, "original", "sts2.dll"));
        }
        string? Fingerprint() => GameAssemblyPreparation.ForApp(game, true, _ => [], new HashSet<string>()).ModInputs;
        string? without = Fingerprint();
        Add("Mod");
        Assert.Equal(without, Fingerprint());
    }
}
