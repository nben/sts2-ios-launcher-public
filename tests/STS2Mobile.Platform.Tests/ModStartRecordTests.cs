namespace STS2Mobile.Platform.Tests;

public sealed class ModStartRecordTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mod-start-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly FailedPatch Refused = new("Godot.PackedScene.Instantiate",
        "Godot.PackedScene.Instantiate is in GodotSharp, which cannot take updates: only the game's assembly and assemblies loaded from files in the app's mods folder can.");

    [Fact]
    public void RecordReadsBackAsWritten()
    {
        var started = new DateTimeOffset(2026, 11, 25, 8, 30, 0, TimeSpan.Zero);
        var record = new ModStartRecord(started, true, [
            new("BaseLib", "BaseLib", ModStartState.Loaded, FailedPatches: [Refused], RefusedHosts: ["telemetry.example"], SteamCalls: ["ClientRequestFriendData"]),
            new("Broken", "Broken mod", ModStartState.Failed, "Exception thrown when calling mod initializer of type Broken.Main: boom"),
        ]);
        record.Write(_folder);

        var read = ModStartRecord.Read(_folder)!;
        Assert.Equal(started, read.Started);
        Assert.True(read.ReachedMenu);
        Assert.Equal(2, read.Mods.Count);
        Assert.Equal([Refused], read.Mods[0].FailedPatches);
        Assert.Equal(["telemetry.example"], read.Mods[0].RefusedHosts);
        Assert.Empty(read.Mods[1].RefusedHosts);
        Assert.Equal(["ClientRequestFriendData"], read.Mods[0].SteamCalls);
        Assert.Empty(read.Mods[1].SteamCalls);
        Assert.Equal("Exception thrown when calling mod initializer of type Broken.Main: boom", read.Mods[1].Reason);
        Assert.Equal(ModStartState.Failed, read.Mods[1].State);
        Assert.False(File.Exists(Path.Combine(_folder, ModStartRecord.FileName + ".partial")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"started\": \"not a date\", \"reachedMenu\": true, \"mods\": []}")]
    [InlineData("{\"reachedMenu\": false}")]
    [InlineData("not json")]
    public void MissingOrDamagedRecordIsNone(string? text)
    {
        if (text != null) File.WriteAllText(Path.Combine(_folder, ModStartRecord.FileName), text);
        Assert.Null(ModStartRecord.Read(_folder));
    }

    [Fact]
    public void EachModSaysWhatTheLastStartDidWithIt()
    {
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, true, [
            new("Plain", "Plain", ModStartState.Loaded),
            new("BaseLib", "BaseLib", ModStartState.Loaded, FailedPatches: [Refused]),
            new("Broken", "Broken", ModStartState.Failed, "Tried to load mod Broken, but it depends on mods which have not been loaded: Missing!"),
            new("Off", "Off", ModStartState.Skipped, "the game's loader left it Disabled."),
        ]);

        Assert.Equal(new ModStartLine("Loaded at the last start.", false), record.Line("Plain"));
        Assert.Equal(new ModStartLine("Loaded at the last start, but 1 patch could not apply: " + Refused.Reason, true), record.Line("BaseLib"));
        Assert.Equal(new ModStartLine("Failed at the last start: Tried to load mod Broken, but it depends on mods which have not been loaded: Missing!", true), record.Line("Broken"));
        Assert.Equal(new ModStartLine("Not loaded at the last start: the game's loader left it Disabled.", true), record.Line("Off"));
        Assert.Null(record.Line("AddedSince"));
        Assert.Null(record.StopSummary);
    }

    [Fact]
    public void ARecordWrittenBeforeRefusedHostsWereKeptStillReads()
    {
        File.WriteAllText(Path.Combine(_folder, ModStartRecord.FileName), """
            {"started": "2026-11-25T08:30:00+00:00", "reachedMenu": true,
             "mods": [{"id": "Plain", "name": "Plain", "state": "Loaded", "reason": null, "failedPatches": []}]}
            """);
        Assert.Empty(ModStartRecord.Read(_folder)!.Mods[0].RefusedHosts);
        Assert.True(ModStartRecord.Read(_folder)!.SteamMultiplayer);
    }

    [Fact]
    public void AModThatFailedInAStartWithoutSteamMultiplayerIsToldToTurnItOn()
    {
        new ModStartRecord(DateTimeOffset.UnixEpoch, true, [new("QuickMatch", "QuickMatch", ModStartState.Failed, "The launcher has not bound Steam lobbies.")],
            SteamMultiplayer: false).Write(_folder);

        var record = ModStartRecord.Read(_folder)!;

        Assert.False(record.SteamMultiplayer);
        Assert.Equal("Failed at the last start: The launcher has not bound Steam lobbies. That start had no Steam multiplayer: if this mod uses Steam lobbies, "
            + "turn on Steam multiplayer before Play.", record.Line("QuickMatch")!.Text);
    }

    [Fact]
    public void RefusedConnectionsAreAddedToTheModsLine()
    {
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, true, [
            new("Lib", "Lib", ModStartState.Loaded, RefusedHosts: ["ritsulib-telemetry.ritsukage.com", "api.github.com"]),
        ]);
        Assert.Equal(new ModStartLine("Loaded at the last start. The app refused its connections to ritsulib-telemetry.ritsukage.com, api.github.com: "
            + "mods may reach only Steam and Mega Crit.", false), record.Line("Lib"));
    }

    [Fact]
    public void SteamCallsOutsideTheLobbiesMakeTheModsLineAProblem()
    {
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, true, [
            new("One", "One", ModStartState.Loaded, RefusedHosts: ["telemetry.example"], SteamCalls: ["ClientRequestFriendData", "Cloud.BeginAppUploadBatch"]),
            new("Many", "Many", ModStartState.Loaded, SteamCalls: Enumerable.Range(1, 7).Select(i => "Call" + i).ToArray()),
        ]);

        Assert.Equal(new ModStartLine("Loaded at the last start. The app refused its connections to telemetry.example: mods may reach only Steam and Mega Crit. "
            + "It sent requests to Steam as you, outside the app's lobbies: ClientRequestFriendData, Cloud.BeginAppUploadBatch.", true), record.Line("One"));
        Assert.EndsWith("lobbies: Call1, Call2, Call3, Call4, Call5 and 2 more.", record.Line("Many")!.Text);
    }

    [Fact]
    public void RefusedConnectionsNoModIsNamedForAreSaidOnceForTheStart()
    {
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, true, [new("Lib", "Lib", ModStartState.Loaded, RefusedHosts: ["named.example"])],
            ["named.example", "unnamed.example"]);
        record.Write(_folder);
        Assert.Equal("At the last start with mods the app refused connections to unnamed.example from mod code it could not name: "
            + "mods may reach only Steam and Mega Crit.", ModStartRecord.Read(_folder)!.UnnamedRefusalSummary);
        Assert.Null((record with { UnnamedRefusedHosts = ["named.example"] }).UnnamedRefusalSummary);
    }

    [Fact]
    public void ManyFailedPatchesAreCountedAndTheFirstNamed()
    {
        var patches = Enumerable.Range(1, 5).Select(i => new FailedPatch("Game.Method" + i, "generic, which cannot be redirected.")).ToArray();
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, true, [new("Many", "Many", ModStartState.Loaded, FailedPatches: patches)]);

        Assert.Equal("Loaded at the last start, but 5 patches could not apply: Game.Method1: generic, which cannot be redirected. "
            + "Game.Method2: generic, which cannot be redirected. Game.Method3: generic, which cannot be redirected. And 2 more.", record.Line("Many")!.Text);
    }

    [Fact]
    public void StartThatStoppedNamesTheModThatWasLoading()
    {
        var record = new ModStartRecord(DateTimeOffset.UnixEpoch, false, [
            new("Helper", "Helper", ModStartState.Loaded),
            new("BaseLib", "Base Lib", ModStartState.NotReached),
            new("Content", "Content", ModStartState.NotReached),
        ]);

        Assert.Equal("BaseLib", record.StoppedIn);
        Assert.Equal("The last start with mods stopped before the main menu, while Base Lib was loading.", record.StopSummary);
        Assert.Equal(new ModStartLine("The last start stopped while this mod was loading.", true), record.Line("BaseLib"));
        Assert.Equal(new ModStartLine("The last start stopped before this mod loaded.", true), record.Line("Content"));
        Assert.Equal(new ModStartLine("Loaded at the last start.", false), record.Line("Helper"));
    }

    [Fact]
    public void StartThatStoppedOutsideAModSaysWhen()
    {
        Assert.Equal("The last start with mods stopped before the main menu, before any mod loaded.",
            new ModStartRecord(DateTimeOffset.UnixEpoch, false, []).StopSummary);
        Assert.Equal("The last start with mods stopped before the main menu, after every mod had loaded.",
            new ModStartRecord(DateTimeOffset.UnixEpoch, false, [new("Plain", "Plain", ModStartState.Loaded)]).StopSummary);
    }
}
