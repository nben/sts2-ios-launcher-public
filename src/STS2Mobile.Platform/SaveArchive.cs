using System.Globalization;
using System.IO.Compression;

namespace STS2Mobile.Platform;

/// <summary>Outcome of zipping a Steam account's local saves for sharing.</summary>
public sealed record SaveExportResult(string ArchivePath, int Files, int Profiles, int FinishedRuns, long ArchiveBytes);

/// <summary>Summary of a validated save archive before the player confirms importing it.</summary>
public sealed record SaveArchiveInspection(
    int Files,
    int Profiles,
    int FinishedRuns,
    long UncompressedBytes,
    bool HasModded,
    string? ArchiveAccount);

/// <summary>Outcome of importing a validated save archive after creating a safety backup.</summary>
public sealed record SaveImportArchiveResult(int FilesImported, string? SafetyBackupId);

/// <summary>
/// Exports an account's local saves under <c>steam/&lt;account&gt;/</c> to a <c>.zip</c> and validates
/// and imports save <c>.zip</c> archives. Imports validate every path, reject symlinks, enforce entry
/// count and actual uncompressed byte limits, check Slay the Spire 2 save structure, preserve device
/// settings, create a <c>-before-import</c> safety backup first, and swap live saves atomically.
/// </summary>
public static class SaveArchive
{
    public const int DefaultMaxEntries = 8192;
    public const long DefaultMaxUncompressedBytes = 128L * 1024 * 1024;
    private const string SavesFolder = "steam";
    private const string ModdedDirectory = "modded";

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".save",
        ".backup",
        ".run",
        ".json",
        ".replay",
        ".cfg",
        ".txt",
    };

    private sealed record ValidatedEntry(ZipArchiveEntry Entry, string RelativePath, bool IsModded, bool IsStandardImportable);

    private sealed record ValidatedArchive(List<ValidatedEntry> Entries, string? ArchiveAccount, bool HasModded);

    /// <summary>
    /// Creates a dated <c>.zip</c> of <paramref name="account"/>'s local saves in <paramref name="outputFolder"/>,
    /// replacing any earlier export there. Returns null when the account has no save files to export.
    /// </summary>
    public static SaveExportResult? Export(string userRoot, string account, string outputFolder, DateTime utc)
    {
        ValidateAccount(account);
        string root = Path.GetFullPath(userRoot);
        string savesDir = Path.Combine(root, SavesFolder, account);
        if (!Directory.Exists(savesDir)) return null;

        var files = CollectExportFiles(savesDir);
        var standardNames = new List<string>();
        var moddedProfileNames = new List<string>();
        bool hasAnySave = false;
        foreach (var (_, rel) in files)
        {
            if (rel.StartsWith(ModdedDirectory + "/", StringComparison.OrdinalIgnoreCase))
            {
                hasAnySave = true;
                string inner = rel[(ModdedDirectory.Length + 1)..];
                if (SaveImportStore.IsImportable(inner)) moddedProfileNames.Add(inner);
            }
            else if (SaveImportStore.IsImportable(rel))
            {
                hasAnySave = true;
                standardNames.Add(rel);
            }
        }
        if (!hasAnySave) return null;

        string targetFolder = Path.GetFullPath(outputFolder);
        if (Directory.Exists(targetFolder)) Directory.Delete(targetFolder, recursive: true);
        Directory.CreateDirectory(targetFolder);

        string archivePath = Path.Combine(targetFolder, $"sts2-saves-{utc.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}.zip");
        string partial = archivePath + ".partial";
        try
        {
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (var (fullPath, rel) in files)
                {
                    var entry = zip.CreateEntry($"{SavesFolder}/{account}/{rel}", CompressionLevel.Optimal);
                    DateTime modified = File.GetLastWriteTimeUtc(fullPath);
                    if (modified.Year >= 1980 && modified.Year <= 2107)
                        entry.LastWriteTime = new DateTimeOffset(modified, TimeSpan.Zero);
                    using Stream source = File.OpenRead(fullPath);
                    using Stream dest = entry.Open();
                    source.CopyTo(dest);
                }
            }
            File.Move(partial, archivePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(partial)) File.Delete(partial);
            throw;
        }

        var (profiles, runs) = SaveImportStore.Describe(standardNames.Count > 0 ? standardNames : moddedProfileNames);
        return new SaveExportResult(archivePath, files.Count, profiles, runs, new FileInfo(archivePath).Length);
    }

    /// <summary>
    /// Validates <paramref name="archivePath"/> (structure, paths, symlinks, entry count, and actual
    /// decompressed bytes) and summarizes its saves for a confirmation prompt without touching live saves.
    /// </summary>
    public static SaveArchiveInspection Inspect(string archivePath, int maxEntries = DefaultMaxEntries, long maxBytes = DefaultMaxUncompressedBytes)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        var validated = ParseAndValidate(zip, maxEntries, maxBytes);

        long actualBytes = 0;
        byte[] buffer = new byte[16 * 1024];
        foreach (var item in validated.Entries)
        {
            using Stream stream = item.Entry.Open();
            while (true)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read == 0) break;
                if (read > maxBytes - actualBytes)
                    throw new InvalidDataException("The save zip exceeds the maximum allowed uncompressed size.");
                actualBytes += read;
            }
        }

        var (profiles, runs) = SummarizeProfilesAndRuns(validated.Entries);
        return new SaveArchiveInspection(validated.Entries.Count, profiles, runs, actualBytes, validated.HasModded, validated.ArchiveAccount);
    }

    /// <summary>
    /// Validates and extracts <paramref name="archivePath"/> into <paramref name="account"/>'s live save
    /// folder after creating a <c>-before-import</c> safety backup. Preserves device-only settings files
    /// and rolls back live saves if replacing fails.
    /// </summary>
    public static SaveImportArchiveResult Import(string userRoot, string account, string archivePath, DateTime utc) =>
        Import(userRoot, account, archivePath, utc, DefaultMaxEntries, DefaultMaxUncompressedBytes, beforeSwap: null);

    internal static SaveImportArchiveResult Import(
        string userRoot,
        string account,
        string archivePath,
        DateTime utc,
        int maxEntries,
        long maxBytes,
        Action? beforeSwap = null)
    {
        ValidateAccount(account);
        string root = Path.GetFullPath(userRoot);
        string savesDir = Path.Combine(root, SavesFolder, account);

        using var zip = ZipFile.OpenRead(archivePath);
        var validated = ParseAndValidate(zip, maxEntries, maxBytes);

        string? safetyBackupId = null;
        int imported = SaveBackupStore.RestoreStagedDirectory(savesDir, staging =>
        {
            var keptSettings = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string deviceFile in SaveBackupStore.DeviceFiles)
            {
                string? existing = SaveBackupStore.TryGetRealFile(savesDir, deviceFile);
                if (existing != null) keptSettings[deviceFile] = File.ReadAllBytes(existing);
            }

            string stagingRootWithSep = Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            long actualBytes = 0;
            byte[] buffer = new byte[16 * 1024];
            foreach (var item in validated.Entries)
            {
                string dest = Path.GetFullPath(Path.Combine(staging, item.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!dest.StartsWith(stagingRootWithSep, StringComparison.Ordinal))
                    throw new InvalidDataException($"The zip entry escapes the save folder ({item.RelativePath}).");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using (Stream source = item.Entry.Open())
                using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    while (true)
                    {
                        int read = source.Read(buffer, 0, buffer.Length);
                        if (read == 0) break;
                        if (read > maxBytes - actualBytes)
                            throw new InvalidDataException("The save zip exceeds the maximum allowed uncompressed size.");
                        output.Write(buffer, 0, read);
                        actualBytes += read;
                    }
                }
                if (item.Entry.LastWriteTime.UtcDateTime.Year >= 1980)
                    File.SetLastWriteTimeUtc(dest, item.Entry.LastWriteTime.UtcDateTime);
            }

            foreach (var (deviceFile, bytes) in keptSettings)
                File.WriteAllBytes(Path.Combine(staging, deviceFile), bytes);

            // Create the safety backup only after all entries have extracted into staging without an error,
            // immediately before the atomic swap touches live saves.
            safetyBackupId = new SaveBackupStore(root).CreateSafetyBackup(account, utc, "-before-import");
            return validated.Entries.Count;
        }, beforeSwap);

        return new SaveImportArchiveResult(imported, safetyBackupId);
    }

    private static List<(string FullPath, string RelativePath)> CollectExportFiles(string savesDir)
    {
        var results = new List<(string FullPath, string RelativePath)>();
        var root = new DirectoryInfo(savesDir);
        if (IsLink(root)) return results;

        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            DirectoryInfo current = pending.Pop();
            foreach (FileSystemInfo item in current.EnumerateFileSystemInfos())
            {
                if (IsLink(item)) continue;
                if (item is DirectoryInfo dir)
                {
                    if (dir.Name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)
                        || dir.Name.EndsWith(".restore-staging", StringComparison.OrdinalIgnoreCase)
                        || dir.Name.EndsWith(".restore-previous", StringComparison.OrdinalIgnoreCase))
                        continue;
                    pending.Push(dir);
                }
                else if (item is FileInfo file)
                {
                    string rel = Path.GetRelativePath(savesDir, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                    if (TryValidateSavePath(rel, out bool isDeviceSettings, out _, out _) && !isDeviceSettings)
                        results.Add((file.FullName, rel));
                }
            }
        }
        results.Sort((a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));
        return results;
    }

    private static ValidatedArchive ParseAndValidate(ZipArchive zip, int maxEntries, long maxBytes)
    {
        if (zip.Entries.Count == 0)
            throw new InvalidDataException("The zip is empty.");
        if (zip.Entries.Count > maxEntries)
            throw new InvalidDataException($"The zip has too many entries (limit {maxEntries}).");

        var rawFiles = new List<(ZipArchiveEntry Entry, string Path)>();
        long declaredBytes = 0;

        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            int unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixMode == 0xA000)
                throw new InvalidDataException("The zip contains a symbolic link.");
            if (unixMode != 0 && unixMode != 0x8000 && unixMode != 0x4000)
                throw new InvalidDataException("The zip contains an unsupported file type.");

            string path = entry.FullName.Replace('\\', '/');
            if (path.EndsWith('/'))
            {
                if (path.Length > 1) CheckSafeRelativePath(path[..^1]);
                continue;
            }
            CheckSafeRelativePath(path);

            string[] parts = path.Split('/');
            if (IsArchiveMetadata(parts)) continue;

            if (entry.Length < 0 || entry.Length > maxBytes - declaredBytes)
                throw new InvalidDataException("The save zip exceeds the maximum allowed uncompressed size.");
            declaredBytes += entry.Length;
            rawFiles.Add((entry, path));
        }

        if (rawFiles.Count == 0)
            throw new InvalidDataException("The zip does not contain any save files.");

        var (prefix, archiveAccount) = DetectPrefix(rawFiles);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<ValidatedEntry>();
        bool hasCoreSave = false;
        bool hasModded = false;

        foreach (var (entry, fullPath) in rawFiles)
        {
            if (prefix.Length > 0 && !fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The zip contains files outside its save folder ({fullPath}).");

            string rel = prefix.Length > 0 ? fullPath[prefix.Length..] : fullPath;
            CheckSafeRelativePath(rel);

            if (!seen.Add(rel))
                throw new InvalidDataException($"The zip contains duplicate paths ({rel}).");

            ValidateSavePath(rel, out bool isDeviceSettings, out bool isModded, out bool isCoreSave);
            if (isDeviceSettings) continue;

            if (isModded) hasModded = true;
            if (isCoreSave) hasCoreSave = true;
            entries.Add(new ValidatedEntry(entry, rel, isModded, !isModded && SaveImportStore.IsImportable(rel)));
        }

        if (!hasCoreSave || entries.Count == 0)
            throw new InvalidDataException("The zip does not contain Slay the Spire 2 save files.");

        return new ValidatedArchive(entries, archiveAccount, hasModded);
    }

    private static (string Prefix, string? Account) DetectPrefix(List<(ZipArchiveEntry Entry, string Path)> files)
    {
        string first = files[0].Path;
        string[] firstParts = first.Split('/');

        if (firstParts.Length >= 3 && firstParts[0].Equals(SavesFolder, StringComparison.OrdinalIgnoreCase) && IsAccountDigits(firstParts[1]))
        {
            string account = firstParts[1];
            string prefix = SavesFolder + "/" + account + "/";
            foreach (var (_, path) in files)
            {
                string[] parts = path.Split('/');
                if (parts.Length >= 2 && parts[0].Equals(SavesFolder, StringComparison.OrdinalIgnoreCase) && IsAccountDigits(parts[1]) && parts[1] != account)
                    throw new InvalidDataException("The zip contains saves for more than one Steam account.");
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The zip contains unexpected files outside steam/{account}/ ({path}).");
            }
            return (prefix, account);
        }

        if (firstParts.Length >= 2 && IsAccountDigits(firstParts[0]))
        {
            string account = firstParts[0];
            string prefix = account + "/";
            foreach (var (_, path) in files)
            {
                string[] parts = path.Split('/');
                if (parts.Length >= 1 && IsAccountDigits(parts[0]) && parts[0] != account)
                    throw new InvalidDataException("The zip contains saves for more than one Steam account.");
                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                    throw new InvalidDataException($"The zip contains unexpected files outside {account}/ ({path}).");
            }
            return (prefix, account);
        }

        return ("", null);
    }

    private static void ValidateSavePath(string rel, out bool isDeviceSettings, out bool isModded, out bool isCoreSave)
    {
        if (!TryValidateSavePath(rel, out isDeviceSettings, out isModded, out isCoreSave))
            throw new InvalidDataException($"The zip contains an unexpected or unsupported file ({rel}).");
    }

    private static bool TryValidateSavePath(string rel, out bool isDeviceSettings, out bool isModded, out bool isCoreSave)
    {
        isDeviceSettings = false;
        isModded = false;
        isCoreSave = false;

        string[] parts = rel.Split('/');
        string top = parts[0];

        if (parts.Length == 1)
        {
            if (IsDeviceSetting(top))
            {
                isDeviceSettings = true;
                return true;
            }
            if (top is "profile.save" or "profile.save.backup")
            {
                isCoreSave = true;
                return true;
            }
            return false;
        }

        string ext = Path.GetExtension(parts[^1]);
        if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext))
            return false;

        if (IsProfileFolder(top))
        {
            isCoreSave = ext.Equals(".save", StringComparison.OrdinalIgnoreCase) || ext.Equals(".run", StringComparison.OrdinalIgnoreCase);
            return true;
        }

        if (top.Equals(ModdedDirectory, StringComparison.OrdinalIgnoreCase))
        {
            isModded = true;
            if ((parts.Length == 2 && parts[1] is "profile.save" or "profile.save.backup")
                || (parts.Length >= 3 && IsProfileFolder(parts[1]) && (ext.Equals(".save", StringComparison.OrdinalIgnoreCase) || ext.Equals(".run", StringComparison.OrdinalIgnoreCase))))
            {
                isCoreSave = true;
            }
            return true;
        }

        return false;
    }

    private static (int Profiles, int FinishedRuns) SummarizeProfilesAndRuns(List<ValidatedEntry> entries)
    {
        var standard = entries.Where(e => e.IsStandardImportable).Select(e => e.RelativePath).ToList();
        if (standard.Count > 0) return SaveImportStore.Describe(standard);
        var modded = entries
            .Where(e => e.IsModded && e.RelativePath.Length > ModdedDirectory.Length + 1)
            .Select(e => e.RelativePath[(ModdedDirectory.Length + 1)..])
            .Where(SaveImportStore.IsImportable)
            .ToList();
        return SaveImportStore.Describe(modded);
    }

    private static bool IsArchiveMetadata(string[] parts) =>
        parts[0].Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)
        || parts[^1].Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
        || parts[^1].StartsWith("._", StringComparison.Ordinal);

    private static bool IsDeviceSetting(string rel) =>
        SaveBackupStore.DeviceFiles.Any(name => name.Equals(rel, StringComparison.OrdinalIgnoreCase));

    private static bool IsProfileFolder(string segment) =>
        segment.Length > 7 && segment.StartsWith("profile", StringComparison.Ordinal) && segment[7..].All(char.IsAsciiDigit);

    private static bool IsAccountDigits(string segment) =>
        segment.Length >= 5 && segment.All(char.IsAsciiDigit);

    private static bool IsLink(FileSystemInfo item) =>
        item.LinkTarget != null || item.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static void CheckSafeRelativePath(string path)
    {
        if (path.Length == 0 || path.StartsWith('/') || path.Contains(':') || path.Contains('\0'))
            throw new InvalidDataException($"The zip contains an unsafe path ({path}).");
        string[] parts = path.Split('/');
        if (parts.Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"The zip contains an unsafe path ({path}).");
    }

    private static void ValidateAccount(string account)
    {
        if (account.Length == 0 || !account.All(char.IsAsciiDigit))
            throw new ArgumentException("A Steam account id is a number.", nameof(account));
    }
}
