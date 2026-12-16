namespace STS2Mobile.Platform.Tests;

public sealed class ModDiagnosticsTests
{
    private static ModManifestInfo Mod(string id, string? version = null, string? minGame = null, params ModDependency[] dependencies) =>
        new(id, id + " name", version, dependencies, minGame);

    private static ModDependency Needs(string id, string? min = null) => new(id, min);

    private static readonly HashSet<string> NoneOff = [];

    [Fact]
    public void ManifestsGiveDependenciesInBothFormsAndTheVersions()
    {
        var info = ModManifestInfo.Parse("""
            {"id":"Mod","name":" ","version":"1.2.0","min_game_version":"0.113.0",
             "dependencies":["Old",{"id":"New","min_version":"2.0.0"},{"min_version":"1"},7]}
            """);
        Assert.Equal("Mod", info.Name);
        Assert.Equal("1.2.0", info.Version);
        Assert.Equal("0.113.0", info.MinGameVersion);
        Assert.Equal([new ModDependency("Old", null), new ModDependency("New", "2.0.0")], info.Dependencies);
    }

    [Fact]
    public void AMissingDependencyIsNamed()
    {
        var issue = Assert.Single(ModDiagnostics.Check([Mod("A", null, null, Needs("BaseLib"))], NoneOff, null));
        Assert.Equal(("A", ModIssueKind.MissingDependency), (issue.ModId, issue.Kind));
        Assert.Contains("BaseLib", issue.Text);
    }

    [Fact]
    public void ATurnedOffDependencyIsAnIssueOnlyForModsThatAreOn()
    {
        ModManifestInfo[] mods = [Mod("A", null, null, Needs("Lib")), Mod("Lib"), Mod("B", null, null, Needs("Lib"))];
        var issues = ModDiagnostics.Check(mods, new HashSet<string> { "Lib", "B" }, null);
        var issue = Assert.Single(issues);
        Assert.Equal(("A", ModIssueKind.DisabledDependency), (issue.ModId, issue.Kind));
        Assert.Contains("Lib name", issue.Text);
    }

    [Theory]
    [InlineData("1.9.9", true)]
    [InlineData(null, true)]
    [InlineData("two", true)]
    [InlineData("2.0.0-beta", true)]
    [InlineData("2.0.0", false)]
    [InlineData("v2.1", false)]
    public void ADependencyOlderThanItsMinimumIsAnIssue(string? installed, bool issue)
    {
        var issues = ModDiagnostics.Check([Mod("A", null, null, Needs("Lib", "2.0.0")), Mod("Lib", installed)], NoneOff, null);
        Assert.Equal(issue, issues.Any(i => i.Kind == ModIssueKind.DependencyTooOld));
    }

    [Theory]
    [InlineData("0.113.1", "0.113.0", false)]
    [InlineData("0.113.1", "0.113.1", false)]
    [InlineData("0.113.1", "0.114.0", true)]
    [InlineData("0.113.1", "soon", true)]
    [InlineData(null, "0.114.0", false)]
    public void AModNeedingANewerGameIsAnIssue(string? game, string minimum, bool issue) =>
        Assert.Equal(issue, ModDiagnostics.Check([Mod("A", null, minimum)], NoneOff, game).Any(i => i.Kind == ModIssueKind.NeedsNewerGame));

    [Fact]
    public void ModsInADependencyLoopAreNamed()
    {
        ModManifestInfo[] mods = [Mod("A", null, null, Needs("B")), Mod("B", null, null, Needs("A")), Mod("C", null, null, Needs("A"))];
        var looped = ModDiagnostics.Check(mods, NoneOff, null).Where(i => i.Kind == ModIssueKind.DependencyLoop).Select(i => i.ModId);
        Assert.Equal(["A", "B", "C"], looped);
    }

    [Fact]
    public void EnablingDependenciesTurnsOnEveryModNeededThroughOthersAndNothingElse()
    {
        ModManifestInfo[] mods = [Mod("A", null, null, Needs("B"), Needs("Gone")), Mod("B", null, null, Needs("C")), Mod("C"), Mod("D")];
        var disabled = ModDiagnostics.EnableRequiredDependencies(mods, new HashSet<string> { "B", "C", "D" }, "A");
        Assert.Equal(["D"], disabled);
    }

    [Theory]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("v1.2", "1.2.0", 0)]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.0.0-alpha", "1.0.0", -1)]
    [InlineData("1.0.0+build", "1.0.0", 0)]
    [InlineData("1.0.0-alpha", "1.0.0-beta", -1)]
    public void VersionsCompareAsSemanticVersions(string a, string b, int expected) => Assert.Equal(expected, Math.Sign(ModDiagnostics.Compare(a, b)!.Value));

    [Theory]
    [InlineData("")]
    [InlineData("1.0.0.0")]
    [InlineData("1.x")]
    [InlineData("1.0.0-")]
    public void UnreadableVersionsDoNotCompare(string version) => Assert.Null(ModDiagnostics.Compare(version, "1.0.0"));
}
