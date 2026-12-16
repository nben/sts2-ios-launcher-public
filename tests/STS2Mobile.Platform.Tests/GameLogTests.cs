namespace STS2Mobile.Platform.Tests;

public sealed class GameLogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("game-log-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private string Shared => Path.Combine(_root, "shared");

    [Fact]
    public void NoLogFromTheLaunchBeforeHasNothingToShare()
    {
        Assert.False(GameLog.HasLastLaunch(_root));
        Assert.Null(GameLog.CopyForSharing(_root, Shared));
    }

    [Fact]
    public void TheCopyIsNamedForTheLaunchAndReplacesAnEarlierCopy()
    {
        string log = Path.Combine(_root, GameLog.LastLaunchFile);
        File.WriteAllText(log, "first");
        File.SetLastWriteTime(log, new DateTime(2026, 11, 24, 9, 5, 0));
        GameLog.CopyForSharing(_root, Shared);
        File.WriteAllText(log, "second");
        File.SetLastWriteTime(log, new DateTime(2026, 11, 25, 14, 30, 0));

        string copy = GameLog.CopyForSharing(_root, Shared)!;

        Assert.Equal("game-log-2026-11-25-1430.txt", Path.GetFileName(copy));
        Assert.Equal("second", File.ReadAllText(copy));
        Assert.Equal([copy], Directory.GetFiles(Shared));
    }

    [Fact]
    public void MarkGameLaunchStartedCreatesMarkerFile()
    {
        string marker = Path.Combine(_root, GameLog.GameLaunchMarkerFile);
        Assert.False(File.Exists(marker));

        GameLog.MarkGameLaunchStarted(_root);

        Assert.True(File.Exists(marker));
    }

    [Fact]
    public void CopyForSharingPrefersPreservedGameLogOverPreviousLauncherLog()
    {
        string lastGame = Path.Combine(_root, GameLog.LastGameLaunchFile);
        string previous = Path.Combine(_root, GameLog.LastLaunchFile);
        File.WriteAllText(lastGame, "real game session log\n");
        File.SetLastWriteTime(lastGame, new DateTime(2026, 11, 28, 20, 15, 0));
        File.WriteAllText(previous, "launcher only open\n");
        File.SetLastWriteTime(previous, new DateTime(2026, 11, 28, 20, 20, 0));

        string copy = GameLog.CopyForSharing(_root, Shared)!;

        Assert.Equal("game-log-2026-11-28-2015.txt", Path.GetFileName(copy));
        Assert.Equal("real game session log\n", File.ReadAllText(copy));
    }

    [Fact]
    public void IncludesWatchLogWhenPresentAndNonEmpty()
    {
        string lastGame = Path.Combine(_root, GameLog.LastGameLaunchFile);
        File.WriteAllText(lastGame, "game output line\n");
        File.SetLastWriteTime(lastGame, new DateTime(2026, 11, 29, 10, 45, 0));
        File.WriteAllText(Path.Combine(_root, GameLog.WatchLogFile), "2026-11-29 10:44:00.000 GPU error 1\n");

        string copy = GameLog.CopyForSharing(_root, Shared)!;
        string text = File.ReadAllText(copy);
        Assert.Equal("game-log-2026-11-29-1045.txt", Path.GetFileName(copy));
        Assert.Contains("game output line\n", text);
        Assert.Contains("--- watch.log ---\n", text);
        Assert.Contains("GPU error 1", text);
    }

    [Fact]
    public void SharesWatchLogAloneWhenNoGameLogExists()
    {
        string watch = Path.Combine(_root, GameLog.WatchLogFile);
        File.WriteAllText(watch, "2026-11-29 11:00:00.000 Main thread stalled\n");
        File.SetLastWriteTime(watch, new DateTime(2026, 11, 29, 11, 0, 0));

        Assert.True(GameLog.HasLastLaunch(_root));
        string copy = GameLog.CopyForSharing(_root, Shared)!;
        Assert.Equal("game-log-2026-11-29-1100.txt", Path.GetFileName(copy));
        Assert.Contains("Main thread stalled", File.ReadAllText(copy));
    }
}
