using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace STS2Mobile.Platform;

/// <summary>What triggered a local save backup under <c>save-backups/</c>.</summary>
public enum SaveBackupKind
{
    Manual,
    BeforeCloudGet,
    BeforeCloudSend,
    BeforeSwitchToStable,
    BeforeSwitchToBeta,
    BeforeUnlockAll,
    BeforeModdedSync,
    BeforeRestore,
    BeforeImport,
    Other,
}

/// <summary>One restorable save backup on this device for a Steam account.</summary>
public sealed record SaveBackupEntry(
    string Id,
    DateTime CreatedUtc,
    SaveBackupKind Kind,
    int Files,
    int Profiles,
    int FinishedRuns,
    long TotalBytes,
    bool HasModded);

/// <summary>Outcome of restoring a local backup.</summary>
public sealed record RestoreResult(string RestoredId, string? SafetyBackupId, int FilesRestored);

/// <summary>
/// Lists, inspects, restores and deletes the dated save backups kept under <c>save-backups/</c>.
/// Every restore first copies the current live saves to a <c>-before-restore</c> safety backup so
/// restoring is always reversible, and preserves device-only settings files.
/// </summary>
public sealed class SaveBackupStore
{
    private const string BackupsFolder = "save-backups";
    private const string SavesFolder = "steam";
    private const string ModdedDirectory = "modded";
    internal static readonly string[] DeviceFiles = ["settings.save", "settings.save.backup"];
    private readonly string _userRoot;

    public SaveBackupStore(string userRoot) => _userRoot = Path.GetFullPath(userRoot);

    private string BackupsRoot => Path.Combine(_userRoot, BackupsFolder);

    /// <summary>All valid backups belonging to <paramref name="account"/>, newest first.</summary>
    public IReadOnlyList<SaveBackupEntry> List(string account)
    {
        ValidateAccount(account);
        var backupsRoot = new DirectoryInfo(BackupsRoot);
        if (!backupsRoot.Exists || IsLink(backupsRoot)) return [];
        var entries = new List<SaveBackupEntry>();
        foreach (DirectoryInfo directory in backupsRoot.EnumerateDirectories())
        {
            if (IsLink(directory)) continue;
            string id = directory.Name;
            if (id.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) continue;
            if (Inspect(directory.FullName, id, account) is { } entry) entries.Add(entry);
        }
        return entries
            .OrderByDescending(entry => entry.CreatedUtc)
            .ThenByDescending(entry => entry.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Creates an on-demand manual snapshot of <paramref name="account"/>'s live saves under
    /// <c>save-backups/&lt;stamp&gt;-manual</c>. Returns null when the account has no save files to back up.
    /// </summary>
    public SaveBackupEntry? CreateManualBackup(string account, DateTime utc)
    {
        ValidateAccount(account);
        string? savesDir = TryGetRealDirectory(_userRoot, SavesFolder, account);
        if (savesDir == null || SummarizeAccountDirectory("check", utc, SaveBackupKind.Manual, savesDir) == null)
            return null;
        string? backupId = CreateAccountBackup(account, savesDir, "-manual", utc);
        return backupId == null ? null : Inspect(Path.Combine(BackupsRoot, backupId), backupId, account);
    }

    /// <summary>
    /// Restores <paramref name="backupId"/> for <paramref name="account"/> after backing up the
    /// current live saves to <c>&lt;stamp&gt;-before-restore</c>.
    /// </summary>
    public RestoreResult Restore(string account, string backupId, DateTime utc)
    {
        ValidateAccount(account);
        string backupDir = ResolveBackupDirectory(backupId);
        var entry = Inspect(backupDir, backupId, account)
            ?? throw new FileNotFoundException($"Save backup '{backupId}' was not found for this account.");

        string savesDir = Path.Combine(_userRoot, SavesFolder, account);
        RecoverInterruptedRestore(savesDir);
        if (entry.Kind == SaveBackupKind.BeforeModdedSync)
            RecoverInterruptedRestore(Path.Combine(savesDir, ModdedDirectory));
        string? safetyId = CreateAccountBackup(account, savesDir, "-before-restore", utc);
        int restored;
        switch (entry.Kind)
        {
            case SaveBackupKind.BeforeCloudSend:
                restored = RestoreCloudSendBackup(backupDir, account, savesDir);
                break;
            case SaveBackupKind.BeforeModdedSync:
            {
                string moddedSource = TryGetRealDirectory(backupDir, SavesFolder, account, ModdedDirectory)
                    ?? throw new FileNotFoundException($"Save backup '{backupId}' was not found for this account.");
                restored = RestoreModdedBackup(moddedSource, Path.Combine(savesDir, ModdedDirectory));
                break;
            }
            case SaveBackupKind.Manual:
            case SaveBackupKind.BeforeSwitchToStable:
            case SaveBackupKind.BeforeSwitchToBeta:
            case SaveBackupKind.BeforeUnlockAll:
            case SaveBackupKind.BeforeRestore:
            case SaveBackupKind.BeforeImport:
            {
                string accountSource = TryGetRealDirectory(backupDir, SavesFolder, account)
                    ?? throw new FileNotFoundException($"Save backup '{backupId}' was not found for this account.");
                restored = RestoreFullAccountDirectory(accountSource, savesDir);
                break;
            }
            default:
            {
                string? sourceDir = ResolveAccountBackupSource(backupDir, account, out bool skipImportManifest);
                if (sourceDir == null)
                    throw new FileNotFoundException($"Save backup '{backupId}' was not found for this account.");
                restored = RestoreFullAccountDirectory(sourceDir, savesDir, skipImportManifest);
                break;
            }
        }
        return new RestoreResult(backupId, safetyId, restored);
    }

    /// <summary>Deletes one validated backup folder under <c>save-backups/</c>.</summary>
    public void Delete(string backupId)
    {
        string backupDir = ResolveBackupDirectory(backupId);
        var dirInfo = new DirectoryInfo(backupDir);
        if (IsLink(dirInfo))
        {
            dirInfo.Delete(recursive: false);
            return;
        }
        if (!dirInfo.Exists) throw new FileNotFoundException($"Save backup '{backupId}' does not exist.");
        dirInfo.Delete(recursive: true);
    }

    public static string DescribeKind(SaveBackupKind kind) => kind switch
    {
        SaveBackupKind.Manual => "Manual backup",
        SaveBackupKind.BeforeCloudGet => "Before Cloud Get",
        SaveBackupKind.BeforeCloudSend => "Steam Cloud copy before Send",
        SaveBackupKind.BeforeSwitchToStable => "Before switch to Stable",
        SaveBackupKind.BeforeSwitchToBeta => "Before switch to Beta",
        SaveBackupKind.BeforeUnlockAll => "Before Unlock all",
        SaveBackupKind.BeforeModdedSync => "Before modded save sync",
        SaveBackupKind.BeforeRestore => "Before Restore",
        SaveBackupKind.BeforeImport => "Before save import",
        _ => "Save backup",
    };

    private SaveBackupEntry? Inspect(string directory, string id, string account)
    {
        var dirInfo = new DirectoryInfo(directory);
        if (!dirInfo.Exists || IsLink(dirInfo)) return null;
        var (createdUtc, kind) = ParseName(id, directory);
        if (kind == SaveBackupKind.BeforeCloudSend)
        {
            string? manifestPath = TryGetRealFile(directory, "manifest.json");
            string? filesDir = TryGetRealDirectory(directory, "files");
            if (manifestPath == null || filesDir == null) return null;
            if (!ManifestMatchesAccount(manifestPath, account)) return null;
            return SummarizeFiles(id, createdUtc, kind, filesDir, hasModded: false);
        }
        if (kind is SaveBackupKind.Manual or SaveBackupKind.BeforeSwitchToStable or SaveBackupKind.BeforeSwitchToBeta
            or SaveBackupKind.BeforeUnlockAll or SaveBackupKind.BeforeRestore or SaveBackupKind.BeforeImport)
        {
            string? accountDir = TryGetRealDirectory(directory, SavesFolder, account);
            if (accountDir == null) return null;
            return SummarizeAccountDirectory(id, createdUtc, kind, accountDir);
        }
        if (kind == SaveBackupKind.BeforeModdedSync)
        {
            string? moddedDir = TryGetRealDirectory(directory, SavesFolder, account, ModdedDirectory);
            if (moddedDir == null) return null;
            return SummarizeFiles(id, createdUtc, kind, moddedDir, hasModded: true);
        }
        string? accountSource = ResolveAccountBackupSource(directory, account, out _);
        return accountSource == null ? null : SummarizeAccountDirectory(id, createdUtc, kind, accountSource);
    }

    private static string? ResolveAccountBackupSource(string directory, string account, out bool skipImportManifest)
    {
        skipImportManifest = false;
        string importManifestPath = Path.Combine(directory, "import-manifest.json");
        if (IsLink(new FileInfo(importManifestPath))) return null;
        string? importManifest = TryGetRealFile(directory, "import-manifest.json");
        if (importManifest != null && !ManifestMatchesAccount(importManifest, account)) return null;
        string steamPath = Path.Combine(directory, SavesFolder);
        if (Directory.Exists(steamPath) || IsLink(new DirectoryInfo(steamPath)))
            return TryGetRealDirectory(directory, SavesFolder, account);
        if (importManifest == null) return null;
        skipImportManifest = true;
        return directory;
    }

    private static SaveBackupEntry? SummarizeAccountDirectory(string id, DateTime createdUtc, SaveBackupKind kind, string accountDir)
    {
        var names = new List<string>();
        long bytes = 0;
        bool hasModded = false;
        foreach (FileInfo file in EnumerateRegularFiles(accountDir))
        {
            string rel = Path.GetRelativePath(accountDir, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
            if (rel == "import-manifest.json") continue;
            if (rel.StartsWith(ModdedDirectory + "/", StringComparison.OrdinalIgnoreCase))
            {
                hasModded = true;
                continue;
            }
            if (!SaveImportStore.IsImportable(rel)) continue;
            names.Add(rel);
            bytes += file.Length;
        }
        if (names.Count == 0 && !hasModded) return null;
        var (profiles, runs) = SaveImportStore.Describe(names);
        return new SaveBackupEntry(id, createdUtc, kind, names.Count, profiles, runs, bytes, hasModded);
    }

    private static SaveBackupEntry? SummarizeFiles(string id, DateTime createdUtc, SaveBackupKind kind, string rootDir, bool hasModded)
    {
        var names = new List<string>();
        long bytes = 0;
        foreach (FileInfo file in EnumerateRegularFiles(rootDir))
        {
            string rel = Path.GetRelativePath(rootDir, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
            if (!SaveImportStore.IsImportable(rel)) continue;
            names.Add(rel);
            bytes += file.Length;
        }
        if (names.Count == 0) return null;
        var (profiles, runs) = SaveImportStore.Describe(names);
        return new SaveBackupEntry(id, createdUtc, kind, names.Count, profiles, runs, bytes, hasModded);
    }

    private static (DateTime CreatedUtc, SaveBackupKind Kind) ParseName(string id, string directory)
    {
        DateTime created = Directory.GetCreationTimeUtc(directory);
        string suffix = "";
        if (id.Length >= 16 && DateTime.TryParseExact(id[..16], "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime parsed))
        {
            created = parsed;
            suffix = id[16..];
        }
        // Strip collision counter suffix like -2, -3 if present after the tag.
        string tag = StripNumericSuffix(suffix);
        SaveBackupKind kind = tag switch
        {
            "" => SaveBackupKind.BeforeCloudGet,
            "-manual" => SaveBackupKind.Manual,
            "-steam-cloud" => SaveBackupKind.BeforeCloudSend,
            "-before-stable" => SaveBackupKind.BeforeSwitchToStable,
            "-before-beta" => SaveBackupKind.BeforeSwitchToBeta,
            "-before-unlock-all" => SaveBackupKind.BeforeUnlockAll,
            "-before-restore" => SaveBackupKind.BeforeRestore,
            "-before-import" => SaveBackupKind.BeforeImport,
            "-modded" => SaveBackupKind.BeforeModdedSync,
            _ => SaveBackupKind.Other,
        };
        return (created, kind);
    }

    private static string StripNumericSuffix(string suffix)
    {
        if (suffix.Length == 0) return "";
        int dash = suffix.LastIndexOf('-');
        if (dash >= 0 && dash + 1 < suffix.Length && suffix[(dash + 1)..].All(char.IsAsciiDigit))
            return suffix[..dash];
        return suffix;
    }

    private static bool ManifestMatchesAccount(string manifestPath, string account)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            return doc.RootElement.TryGetProperty("account", out JsonElement prop) && prop.GetString() == account;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal string? CreateSafetyBackup(string account, DateTime utc, string tag)
    {
        ValidateAccount(account);
        return CreateAccountBackup(account, Path.Combine(_userRoot, SavesFolder, account), tag, utc);
    }

    private string? CreateAccountBackup(string account, string savesDir, string tag, DateTime utc)
    {
        if (!EnumerateRegularFiles(savesDir).Any())
            return null;
        string name = utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + tag;
        string target = SaveImportStore.UniqueDirectory(Path.Combine(BackupsRoot, name));
        string partial = target + ".partial";
        DeleteDirectoryOrLink(partial);
        Directory.CreateDirectory(BackupsRoot);
        try
        {
            CopyTree(savesDir, Path.Combine(partial, SavesFolder, account));
            Directory.Move(partial, target);
            return Path.GetFileName(target);
        }
        catch
        {
            DeleteDirectoryOrLink(partial);
            throw;
        }
    }

    private static int RestoreFullAccountDirectory(string sourceDir, string targetSavesDir, bool skipImportManifest = false)
    {
        var sourceInfo = new DirectoryInfo(sourceDir);
        if (!sourceInfo.Exists || IsLink(sourceInfo)) throw new DirectoryNotFoundException("Backup folder is missing.");

        return RestoreStagedDirectory(targetSavesDir, staging =>
        {
            // Preserve current device settings after any interrupted restore has been recovered.
            var keptSettings = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string deviceFile in DeviceFiles)
            {
                string? existing = TryGetRealFile(targetSavesDir, deviceFile);
                if (existing != null) keptSettings[deviceFile] = File.ReadAllBytes(existing);
            }

            int count = 0;
            foreach (FileInfo file in EnumerateRegularFiles(sourceDir))
            {
                string rel = Path.GetRelativePath(sourceDir, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (skipImportManifest && rel == "import-manifest.json") continue;
                string dest = Path.Combine(staging, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file.FullName, dest);
                File.SetLastWriteTimeUtc(dest, file.LastWriteTimeUtc);
                if (SaveImportStore.IsImportable(rel)) count++;
            }
            foreach (var (deviceFile, bytes) in keptSettings)
                File.WriteAllBytes(Path.Combine(staging, deviceFile), bytes);
            return count;
        });
    }

    private static int RestoreModdedBackup(string sourceDir, string targetModdedDir)
    {
        var sourceInfo = new DirectoryInfo(sourceDir);
        if (!sourceInfo.Exists || IsLink(sourceInfo)) throw new DirectoryNotFoundException("Backup folder is missing.");
        return RestoreStagedDirectory(targetModdedDir, staging =>
        {
            int count = 0;
            foreach (FileInfo file in EnumerateRegularFiles(sourceDir))
            {
                string rel = Path.GetRelativePath(sourceDir, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                string dest = Path.Combine(staging, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file.FullName, dest);
                File.SetLastWriteTimeUtc(dest, file.LastWriteTimeUtc);
                count++;
            }
            return count;
        });
    }

    private static int RestoreCloudSendBackup(string backupDir, string account, string targetSavesDir)
    {
        string manifestPath = TryGetRealFile(backupDir, "manifest.json")
            ?? throw new InvalidDataException("Backup manifest is missing.");
        string filesDir = TryGetRealDirectory(backupDir, "files")
            ?? throw new InvalidDataException("Backup files folder is missing.");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        JsonElement root = doc.RootElement;
        if (root.GetProperty("account").GetString() != account)
            throw new InvalidDataException("This backup belongs to a different Steam account.");

        // Verify all backed-up cloud files before writing any of them.
        var verified = new List<(string Name, byte[] Content, long UnixTime)>();
        foreach (JsonElement entry in root.GetProperty("files").EnumerateArray())
        {
            string name = entry.GetProperty("name").GetString() ?? "";
            if (!SaveImportStore.IsImportable(name))
                throw new InvalidDataException("Backup manifest contains an invalid save path: " + name);
            string? source = TryGetRealFile(filesDir, name);
            if (source == null)
                throw new InvalidDataException("Backup file is missing: " + name);
            byte[] content = File.ReadAllBytes(source);
            if (content.LongLength != entry.GetProperty("size").GetInt64() ||
                !Convert.ToHexStringLower(SHA1.HashData(content)).Equals(entry.GetProperty("sha1").GetString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Backup file does not match its manifest: " + name);
            long time = entry.TryGetProperty("time", out JsonElement t) ? t.GetInt64() : 0;
            verified.Add((name, content, time));
        }

        return RestoreStagedDirectory(targetSavesDir, staging =>
        {
            bool syncModded = TryGetRealDirectory(targetSavesDir, ModdedDirectory) != null;
            if (TryGetRealDirectory(targetSavesDir) != null) CopyTree(targetSavesDir, staging);
            if (syncModded) Directory.CreateDirectory(Path.Combine(staging, ModdedDirectory));
            foreach (var (name, content, unixTime) in verified)
            {
                string dest = Path.Combine(staging, name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, content);
                if (unixTime > 0) File.SetLastWriteTimeUtc(dest, DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime);
                if (syncModded && IsProfilePath(name))
                {
                    string moddedDest = Path.Combine(staging, ModdedDirectory, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(moddedDest)!);
                    File.WriteAllBytes(moddedDest, content);
                    if (unixTime > 0) File.SetLastWriteTimeUtc(moddedDest, DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime);
                }
            }
            return verified.Count;
        });
    }

    internal static bool RecoverInterruptedRestore(string targetDir)
    {
        string previous = targetDir + ".restore-previous";
        var previousInfo = new DirectoryInfo(previous);
        if (IsLink(previousInfo))
        {
            previousInfo.Delete(recursive: false);
            return false;
        }
        if (!previousInfo.Exists) return false;
        if (!Directory.Exists(targetDir) && !File.Exists(targetDir) && !IsLink(new DirectoryInfo(targetDir)))
        {
            Directory.Move(previous, targetDir);
            return true;
        }
        previousInfo.Delete(recursive: true);
        return false;
    }

    internal static int RestoreStagedDirectory(string targetDir, Func<string, int> populateStaging, Action? beforeSwap = null)
    {
        string parent = Path.GetDirectoryName(targetDir)!;
        Directory.CreateDirectory(parent);
        string staging = targetDir + ".restore-staging";
        string previous = targetDir + ".restore-previous";
        DeleteDirectoryOrLink(staging);
        RecoverInterruptedRestore(targetDir);

        try
        {
            Directory.CreateDirectory(staging);
            int count = populateStaging(staging);
            bool hadLive = Directory.Exists(targetDir);
            if (hadLive) Directory.Move(targetDir, previous);
            try
            {
                beforeSwap?.Invoke();
                Directory.Move(staging, targetDir);
            }
            catch
            {
                if (hadLive && Directory.Exists(previous) && !Directory.Exists(targetDir))
                    Directory.Move(previous, targetDir);
                throw;
            }
            DeleteDirectoryOrLink(previous);
            return count;
        }
        finally
        {
            DeleteDirectoryOrLink(staging);
        }
    }

    private static bool IsProfilePath(string name) =>
        name.Split('/')[0] is var first &&
        (first == "profile.save" || first.Length > 7 && first.StartsWith("profile", StringComparison.Ordinal) && first[7..].All(char.IsAsciiDigit));

    private static void CopyTree(string from, string to)
    {
        foreach (FileInfo file in EnumerateRegularFiles(from))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file.FullName, target);
            File.SetLastWriteTimeUtc(target, file.LastWriteTimeUtc);
        }
    }

    internal static bool IsLink(FileSystemInfo item) =>
        item.LinkTarget != null || (item.Exists && item.Attributes.HasFlag(FileAttributes.ReparsePoint));

    internal static IEnumerable<FileInfo> EnumerateRegularFiles(string rootPath)
    {
        var root = new DirectoryInfo(rootPath);
        if (!root.Exists || IsLink(root)) yield break;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            DirectoryInfo current = pending.Pop();
            foreach (FileSystemInfo item in current.EnumerateFileSystemInfos())
            {
                if (IsLink(item)) continue;
                if (item is DirectoryInfo dir) pending.Push(dir);
                else if (item is FileInfo file) yield return file;
            }
        }
    }

    internal static string? TryGetRealDirectory(string root, params string[] segments)
    {
        string current = root;
        var info = new DirectoryInfo(current);
        if (!info.Exists || IsLink(info)) return null;
        foreach (string segment in segments)
        {
            current = Path.Combine(current, segment);
            info = new DirectoryInfo(current);
            if (!info.Exists || IsLink(info)) return null;
        }
        return current;
    }

    internal static string? TryGetRealFile(string root, string relativePath)
    {
        string[] parts = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        string? parent = TryGetRealDirectory(root, parts[..^1]);
        if (parent == null) return null;
        string path = Path.Combine(parent, parts[^1]);
        var file = new FileInfo(path);
        return file.Exists && !IsLink(file) ? path : null;
    }

    internal static void DeleteDirectoryOrLink(string path)
    {
        var dir = new DirectoryInfo(path);
        if (IsLink(dir)) dir.Delete(recursive: false);
        else if (dir.Exists) dir.Delete(recursive: true);
    }

    private string ResolveBackupDirectory(string backupId)
    {
        if (string.IsNullOrWhiteSpace(backupId) || backupId.Contains('/') || backupId.Contains('\\') || backupId is "." or ".." || backupId.Contains(".."))
            throw new ArgumentException("Invalid backup identifier.", nameof(backupId));
        string full = Path.GetFullPath(Path.Combine(BackupsRoot, backupId));
        string rootWithSep = Path.GetFullPath(BackupsRoot) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSep, StringComparison.Ordinal))
            throw new ArgumentException("Backup path escapes the backups directory.", nameof(backupId));
        return full;
    }

    private static void ValidateAccount(string account)
    {
        if (account.Length == 0 || !account.All(char.IsAsciiDigit))
            throw new ArgumentException("A Steam account id is a number.", nameof(account));
    }
}
