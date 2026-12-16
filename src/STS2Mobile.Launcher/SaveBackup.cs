using System.Globalization;

namespace STS2Mobile.Launcher;

/// <summary>
/// Copies the player's saves aside before a switch between Stable and Beta, so a save the other version cannot read is still there
/// to go back to, and before Unlock all. The saves themselves stay where they are.
/// </summary>
public static class SaveBackup
{
    /// <summary>Where the game keeps every account's saves, under the user data folder (<c>UserDataPathProvider</c>, patched to "steam").</summary>
    public const string SavesFolder = "steam";
    public const string BackupsFolder = "save-backups";

    public const string BeforeUnlockAll = "unlock-all";
    public const string BeforeRestore = "restore";

    /// <summary>What a backup before a switch to <paramref name="branch"/> is named after.</summary>
    public static string BeforeSwitchTo(string branch) => branch == GameInstaller.BetaBranch ? "beta" : "stable";

    /// <summary>Copies <c>steam/</c> to <c>save-backups/&lt;stamp&gt;-before-&lt;what&gt;/steam</c>, and returns that folder, or null if there are no saves.</summary>
    /// <param name="before">What comes after the backup, for the folder's name: <see cref="BeforeSwitchTo"/>, <see cref="BeforeUnlockAll"/> or <see cref="BeforeRestore"/>.</param>
    public static string? Copy(string userRoot, string before, DateTime utc)
    {
        string saves = Path.Combine(userRoot, SavesFolder);
        if (!Directory.Exists(saves) || !Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories).Any()) return null;
        string name = utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + "-before-" + before;
        string backup = UniquePath(Path.Combine(userRoot, BackupsFolder, name));
        // Whole or not at all: a backup is copied under a temporary name and renamed when every file is there.
        string partial = backup + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        foreach (string file in Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(partial, SavesFolder, Path.GetRelativePath(saves, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        Directory.Move(partial, backup);
        return backup;
    }

    private static string UniquePath(string path)
    {
        if (!Directory.Exists(path)) return path;
        for (int suffix = 2; ; suffix++)
        {
            string candidate = $"{path}-{suffix}";
            if (!Directory.Exists(candidate)) return candidate;
        }
    }
}
