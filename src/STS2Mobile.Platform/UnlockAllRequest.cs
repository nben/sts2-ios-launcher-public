namespace STS2Mobile.Platform;

/// <summary>
/// The player's Unlock all from the launcher's Tools screen, waiting for the next game start: an empty file in the launcher's folder. The
/// game applies it once, after it has read the player's progress and before its main menu.
/// </summary>
public static class UnlockAllRequest
{
    public const string FileName = "pending-unlock-all";

    public static bool IsQueued(string launcherFolder) => File.Exists(PathIn(launcherFolder));

    public static void Queue(string launcherFolder)
    {
        Directory.CreateDirectory(launcherFolder);
        File.WriteAllText(PathIn(launcherFolder), "");
    }

    public static void Cancel(string launcherFolder) => File.Delete(PathIn(launcherFolder));

    /// <summary>
    /// True once for a queued request, which it removes first: a request that fails or stops the game is not tried again at every start.
    /// </summary>
    public static bool Take(string launcherFolder)
    {
        string path = PathIn(launcherFolder);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    private static string PathIn(string launcherFolder) => Path.Combine(launcherFolder, FileName);
}
