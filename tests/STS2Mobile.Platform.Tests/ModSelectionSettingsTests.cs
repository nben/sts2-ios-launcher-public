namespace STS2Mobile.Platform.Tests;

public sealed class ModSelectionSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mod-selection-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void WithoutAFileEveryModIsOn()
    {
        var selection = ModSelectionSettings.Read(_root);
        Assert.True(selection.IsEnabled("Example"));
    }

    [Fact]
    public void SwitchesSurviveAWriteAndRead()
    {
        ModSelectionSettings.Empty.Added("Beta").Added("Alpha").WithEnabled("Beta", false).Write(_root);
        var read = ModSelectionSettings.Read(_root);
        Assert.False(read.IsEnabled("Beta"));
        Assert.True(read.IsEnabled("Alpha"));
        Assert.False(File.Exists(Path.Combine(_root, ModSelectionSettings.FileName + ".partial")));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("[]")]
    [InlineData("{\"disabled\":\"Example\"}")]
    public void ADamagedFileTurnsNothingOff(string text)
    {
        File.WriteAllText(Path.Combine(_root, ModSelectionSettings.FileName), text);
        Assert.True(ModSelectionSettings.Read(_root).IsEnabled("Example"));
    }

    [Fact]
    public void InvalidIdsInTheFileAreIgnored()
    {
        File.WriteAllText(Path.Combine(_root, ModSelectionSettings.FileName), """{"disabled":["../x", 3, "Ok"]}""");
        var read = ModSelectionSettings.Read(_root);
        Assert.Equal(["Ok"], read.DisabledIds);
    }

    [Fact]
    public void AReplacedModKeepsItsSwitchAndADeletedOneIsForgotten()
    {
        var selection = ModSelectionSettings.Empty.Added("A").Added("B").WithEnabled("A", false).Added("A");
        Assert.False(selection.IsEnabled("A"));
        Assert.True(selection.Removed("A").IsEnabled("A"));
    }

    [Fact]
    public void WorkshopRecordsSurviveAWriteAndReadAndGoWithTheirMod()
    {
        var record = new ModWorkshopRecord(3512345678, 1763900000, 9876543210987654321);
        ModSelectionSettings.Empty.Added("FromSteam", record).Added("FromZip").Write(_root);
        var read = ModSelectionSettings.Read(_root);
        Assert.Equal(record, read.Workshop["FromSteam"]);
        Assert.False(read.Workshop.ContainsKey("FromZip"));
        Assert.Empty(read.Removed("FromSteam").Workshop);
        Assert.Empty(read.Added("FromSteam").Workshop);
    }

    [Fact]
    public void AWorkshopItemsModsShareItsRecordAndLeaveTogether()
    {
        var first = new ModWorkshopRecord(1, 10, 100);
        var selection = ModSelectionSettings.Empty.Added(["Lib", "LibHelper", "Old"], first).Added("Other", new ModWorkshopRecord(2, 20, 200));
        var update = selection.Added(["Lib", "LibHelper"], new ModWorkshopRecord(1, 11, 101));
        Assert.Equal(["Lib", "LibHelper", "Other"], update.Workshop.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(101UL, update.Workshop["LibHelper"].Manifest);
        var removed = update.WithEnabled("Lib", false).Removed("LibHelper");
        Assert.Equal(["Other"], removed.Workshop.Keys);
        Assert.False(removed.IsEnabled("Lib"));
    }

    [Fact]
    public void AWorkshopRecordThatDoesNotReadWholeIsDroppedAlone()
    {
        File.WriteAllText(Path.Combine(_root, ModSelectionSettings.FileName),
            """{"disabled":["Off"],"workshop":{"Good":{"item":"1","updated":2,"manifest":"3"},"Bad":{"item":1,"updated":"2","manifest":"3"},"../x":{"item":"1","updated":2,"manifest":"3"}}}""");
        var read = ModSelectionSettings.Read(_root);
        Assert.Equal(["Good"], read.Workshop.Keys);
        Assert.False(read.IsEnabled("Off"));
    }
}
