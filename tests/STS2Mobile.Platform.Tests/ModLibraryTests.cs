namespace STS2Mobile.Platform.Tests;

public sealed class ModLibraryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mod-library-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private string Add(string id, string? name = null, string[]? dependencies = null, bool hasDll = true)
    {
        string folder = Path.Combine(_root, id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, id + ".json"),
            System.Text.Json.JsonSerializer.Serialize(new { id, name = name ?? id, has_dll = hasDll, dependencies = dependencies ?? [] }));
        if (hasDll) File.WriteAllBytes(Path.Combine(folder, id + ".dll"), [1]);
        return folder;
    }

    [Fact]
    public void OnlyACodeModThatIsOnCountsAsCodeInTheLaunch()
    {
        Add("Code");
        Add("Data", hasDll: false);
        var codeOff = ModSelectionSettings.Empty.WithEnabled("Code", false);

        Assert.True(ModLibrary.AnyCodeOn(_root, ModSelectionSettings.Empty));
        Assert.False(ModLibrary.AnyCodeOn(_root, codeOff));
    }

    [Fact]
    public void APackThatHoldsScriptsCountsAsCode()
    {
        foreach (var (id, file) in new[] { ("Scripted", "Mod/hack.gd"), ("Plain", "Mod/icon.png") })
        {
            string folder = Path.Combine(_root, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, id + ".json"),
                System.Text.Json.JsonSerializer.Serialize(new { id, name = id, has_dll = false, has_pck = true }));
            File.WriteAllBytes(Path.Combine(folder, ModPackageImport.PreparedPack), TestPack.Build((file, "extends Node"u8.ToArray())));
        }

        var items = ModLibrary.Read(_root, ModSelectionSettings.Empty, true, true);

        Assert.Equal([("Plain", false), ("Scripted", true)], items.Select(item => (item.Id, item.HasCode)));
        Assert.True(ModLibrary.AnyCodeOn(_root, ModSelectionSettings.Empty));
        Assert.False(ModLibrary.AnyCodeOn(_root, ModSelectionSettings.Empty.WithEnabled("Scripted", false)));
    }

    [Fact]
    public void MissingDirectoryIsAnEmptyLibrary() => Assert.Empty(ModLibrary.Read(Path.Combine(_root, "missing"), ModSelectionSettings.Empty, false, false));

    [Fact]
    public void EachModShowsWhatTheLastStartWithModsDidWithIt()
    {
        Add("Example");
        Add("AddedSince");
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, true, [new("Example", "Example", ModStartState.Loaded)]);

        var items = ModLibrary.Read(_root, ModSelectionSettings.Empty, true, true, lastStart: record);

        Assert.Equal([null, new ModStartLine("Loaded at the last start.", false)], items.Select(item => item.LastStart));
    }

    [Fact]
    public void AModOnHereButOffInTheGamesListSaysSo()
    {
        Add("OffThere");
        Add("OffBoth");
        Add("OnBoth");
        var selection = ModSelectionSettings.Empty.WithEnabled("OffBoth", false);

        var items = ModLibrary.Read(_root, selection, true, true, offInGame: new HashSet<string> { "OffThere", "OffBoth" });

        Assert.Equal(["OffThere"], items.Where(item => item.OffInGame).Select(item => item.Id));
    }

    [Fact]
    public void OffNeverClaimsPreparationEvenWhenPreviousOutputExists()
    {
        Add("Example", "Example mod");
        var item = Assert.Single(ModLibrary.Read(_root, ModSelectionSettings.Empty, false, true));
        Assert.Equal("Example mod", item.Name);
        Assert.Equal("Off for this launch", item.Status);
    }

    [Theory]
    [InlineData(false, "Waiting for preparation")]
    [InlineData(true, "Prepared for this launch")]
    public void PreparationStatusComesFromThisLaunch(bool prepared, string expected)
    {
        Add("Example");
        Assert.Equal(expected, Assert.Single(ModLibrary.Read(_root, ModSelectionSettings.Empty, true, prepared)).Status);
    }

    [Fact]
    public void BrokenManifestRemainsVisibleForDeletion()
    {
        string folder = Add("Broken");
        File.WriteAllText(Path.Combine(folder, "Broken.json"), "{invalid");
        var item = Assert.Single(ModLibrary.Read(_root, ModSelectionSettings.Empty, false, false));
        Assert.Equal("Broken", item.Id);
        Assert.True(item.Refused);
        Assert.Contains("manifest could not be read", item.Status);
    }

    [Fact]
    public void MissingDeclaredCodeIsRefusedAndTemporaryFoldersAreHidden()
    {
        string folder = Add("Example");
        File.Delete(Path.Combine(folder, "Example.dll"));
        Directory.CreateDirectory(Path.Combine(_root, ".incoming-test"));
        var item = Assert.Single(ModLibrary.Read(_root, ModSelectionSettings.Empty, true, true));
        Assert.True(item.Refused);
        Assert.Contains("code file is missing", item.Status);
    }
    [Theory]
    [InlineData("{\"id\":\"Example\",\"has_dll\":\"yes\"}", "must be true or false")]
    [InlineData("{\"id\":\"Example\",\"has_pck\":true}", "prepared pack is missing")]
    public void InvalidInputIsListedWithItsReason(string manifest, string expected)
    {
        string folder = Add("Example");
        File.WriteAllText(Path.Combine(folder, "Example.json"), manifest);
        var item = Assert.Single(ModLibrary.Read(_root, ModSelectionSettings.Empty, true, true));
        Assert.True(item.Refused);
        Assert.Contains(expected, item.Status);
    }

    [Theory]
    [InlineData(false, false, "Off")]
    [InlineData(false, true, "Off when the game next starts")]
    [InlineData(true, true, "On when the game next starts")]
    public void AModsOwnSwitchAndPendingChangesShowInItsStatus(bool on, bool changed, string expected)
    {
        Add("Example");
        var selection = ModSelectionSettings.Empty.WithEnabled("Example", on);
        var item = Assert.Single(ModLibrary.Read(_root, selection, true, true, changed ? new HashSet<string> { "Example" } : null));
        Assert.Equal(expected, item.Status);
        Assert.Equal(on, item.On);
        Assert.True(item.HasCode);
    }

    [Fact]
    public void IssuesAreListedOnTheModTheyStop()
    {
        Add("App", dependencies: ["Lib"]);
        Add("Lib", "The library");
        var items = ModLibrary.Read(_root, ModSelectionSettings.Empty.WithEnabled("Lib", false), true, true);
        var issue = Assert.Single(items.Single(item => item.Id == "App").Issues);
        Assert.Equal(ModIssueKind.DisabledDependency, issue.Kind);
        Assert.Empty(items.Single(item => item.Id == "Lib").Issues);
        Assert.Equal(["App", "Lib"], ModLibrary.Manifests(_root).Select(m => m.Id));
    }
}
