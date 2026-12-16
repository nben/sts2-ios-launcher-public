using System.Globalization;

namespace STS2Mobile.Platform;

/// <summary>Byte sizes of the four major storage categories under the app's sandbox.</summary>
public sealed record StorageBreakdown(
    long GameBytes,
    long ModsBytes,
    long SaveBackupsBytes,
    long ShaderCacheBytes)
{
    public long TotalBytes => GameBytes + ModsBytes + SaveBackupsBytes + ShaderCacheBytes;
}

/// <summary>Outcome of clearing the engine and Metal shader caches so shaders re-warm on the next launch.</summary>
public sealed record ShaderCacheClearResult(long FreedBytes, int RemovedItems, bool WarmupMarkerCleared);

/// <summary>
/// Measures app storage categories (game files, mods, save backups, shader cache) and clears
/// the shader cache (<c>Documents/shader_cache</c>, <c>Documents/shader-warmup-done.txt</c>, and Metal
/// caches under <c>Library/Caches</c>) without touching game files, saves, or mods.
/// </summary>
public static class AppStorage
{
    public const string GameFolder = "game";
    public const string DownloadStateFile = "game.download.json";
    public const string ModInputsFolder = ModPackageImport.FolderName;
    public const string PublishedModsFolder = "mods";
    public const string SaveBackupsFolder = "save-backups";
    public const string SaveImportFolder = "save-import";
    public const string ShaderCacheFolder = "shader_cache";
    public const string ShaderWarmupMarkerFile = "shader-warmup-done.txt";

    private static readonly string[] MetalFileNames = ["functions.data", "libraries.data", "maps.data"];
    private static readonly string[] MetalExtensions = [".metallib", ".metalcache"];

    public static StorageBreakdown Measure(string userRoot, string? cachesRoot = null, string? bundleId = null)
    {
        string root = Path.GetFullPath(userRoot);
        long game = DirectoryBytes(Path.Combine(root, GameFolder)) + FileBytes(Path.Combine(root, DownloadStateFile));
        long mods = DirectoryBytes(Path.Combine(root, ModInputsFolder)) + DirectoryBytes(Path.Combine(root, PublishedModsFolder));
        long backups = DirectoryBytes(Path.Combine(root, SaveBackupsFolder)) + DirectoryBytes(Path.Combine(root, SaveImportFolder));
        long shaders = DirectoryBytes(Path.Combine(root, ShaderCacheFolder)) + FileBytes(Path.Combine(root, ShaderWarmupMarkerFile));

        if (ResolveCachesRoot(root, cachesRoot) is { } caches)
        {
            foreach (string target in FindMetalCacheTargets(caches, bundleId))
                shaders += PathBytes(target);
        }

        return new StorageBreakdown(game, mods, backups, shaders);
    }

    public static ShaderCacheClearResult ClearShaderCache(string userRoot, string? cachesRoot = null, string? bundleId = null)
    {
        string root = Path.GetFullPath(userRoot);
        long freed = 0;
        int removed = 0;
        bool markerCleared = false;

        string marker = Path.Combine(root, ShaderWarmupMarkerFile);
        if (File.Exists(marker) && !IsLink(new FileInfo(marker)))
        {
            long size = FileBytes(marker);
            File.Delete(marker);
            freed += size;
            removed++;
            markerCleared = true;
        }

        string engineCache = Path.Combine(root, ShaderCacheFolder);
        if (Directory.Exists(engineCache) && !IsLink(new DirectoryInfo(engineCache)))
        {
            var (bytes, count) = DeleteTreeBestEffort(engineCache);
            freed += bytes;
            removed += count;
        }

        if (ResolveCachesRoot(root, cachesRoot) is { } caches)
        {
            foreach (string target in FindMetalCacheTargets(caches, bundleId))
            {
                if (Directory.Exists(target) && !IsLink(new DirectoryInfo(target)))
                {
                    var (bytes, count) = DeleteTreeBestEffort(target);
                    freed += bytes;
                    removed += count;
                }
                else if (File.Exists(target) && !IsLink(new FileInfo(target)))
                {
                    long size = FileBytes(target);
                    try
                    {
                        File.Delete(target);
                        freed += size;
                        removed++;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
            }
        }

        return new ShaderCacheClearResult(freed, removed, markerCleared);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1L << 10) return (bytes / (double)(1L << 10)).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    private static string? ResolveCachesRoot(string userRoot, string? cachesRoot)
    {
        if (!string.IsNullOrWhiteSpace(cachesRoot))
        {
            string full = Path.GetFullPath(cachesRoot);
            return Directory.Exists(full) ? full : null;
        }
        string trimmed = userRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Path.GetFileName(trimmed).Equals("Documents", StringComparison.OrdinalIgnoreCase)) return null;
        string? container = Path.GetDirectoryName(trimmed);
        if (string.IsNullOrEmpty(container)) return null;
        string derived = Path.Combine(container, "Library", "Caches");
        return Directory.Exists(derived) ? derived : null;
    }

    private static List<string> FindMetalCacheTargets(string cachesRoot, string? bundleId)
    {
        var targets = new List<string>();
        var rootInfo = new DirectoryInfo(cachesRoot);
        if (!rootInfo.Exists || IsLink(rootInfo)) return targets;

        string rootWithSep = rootInfo.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (FileSystemInfo item in SafeEnumerate(rootInfo))
        {
            if (IsLink(item)) continue;
            if (IsMetalDirectoryName(item.Name) && IsContained(item.FullName, rootWithSep))
                targets.Add(item.FullName);
        }

        if (IsSafeSingleSegment(bundleId))
        {
            string bundleDir = Path.Combine(rootInfo.FullName, bundleId!);
            if (IsContained(bundleDir, rootWithSep))
                AddBundleMetalTargets(new DirectoryInfo(bundleDir), targets);
        }
        else
        {
            foreach (FileSystemInfo item in SafeEnumerate(rootInfo))
            {
                if (item is not DirectoryInfo subDir || IsLink(subDir) || IsMetalDirectoryName(subDir.Name)) continue;
                foreach (FileSystemInfo child in SafeEnumerate(subDir))
                {
                    if (!IsLink(child) && IsMetalDirectoryName(child.Name) && IsContained(child.FullName, rootWithSep))
                        targets.Add(child.FullName);
                }
            }
        }
        return targets;
    }

    private static void AddBundleMetalTargets(DirectoryInfo bundleDir, List<string> targets)
    {
        if (!bundleDir.Exists || IsLink(bundleDir)) return;
        string bundleWithSep = bundleDir.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (FileSystemInfo child in SafeEnumerate(bundleDir))
        {
            if (IsLink(child) || !IsContained(child.FullName, bundleWithSep)) continue;
            if (IsMetalDirectoryName(child.Name))
            {
                targets.Add(child.FullName);
                continue;
            }
            if (child is FileInfo && IsMetalFileName(child.Name))
                targets.Add(child.FullName);
        }
    }

    private static bool IsMetalDirectoryName(string name) =>
        name.StartsWith("com.apple.metal", StringComparison.OrdinalIgnoreCase);

    private static bool IsMetalFileName(string name) =>
        MetalFileNames.Any(known => name.Equals(known, StringComparison.OrdinalIgnoreCase))
        || MetalExtensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static bool IsSafeSingleSegment(string? segment) =>
        !string.IsNullOrWhiteSpace(segment)
        && segment is not "." and not ".."
        && !segment.Contains('/') && !segment.Contains('\\') && !segment.Contains('\0');

    private static bool IsContained(string candidate, string rootWithSep) =>
        Path.GetFullPath(candidate).StartsWith(rootWithSep, StringComparison.Ordinal);

    private static long PathBytes(string path) =>
        Directory.Exists(path) ? DirectoryBytes(path) : FileBytes(path);

    private static long FileBytes(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && !IsLink(info) ? info.Length : 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static long DirectoryBytes(string path)
    {
        var root = new DirectoryInfo(path);
        if (!root.Exists || IsLink(root)) return 0;
        long total = 0;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            DirectoryInfo current = pending.Pop();
            foreach (FileSystemInfo item in SafeEnumerate(current))
            {
                if (IsLink(item)) continue;
                if (item is DirectoryInfo dir) pending.Push(dir);
                else if (item is FileInfo file)
                {
                    try { total += file.Length; }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        return total;
    }

    private static (long FreedBytes, int RemovedItems) DeleteTreeBestEffort(string path)
    {
        var root = new DirectoryInfo(path);
        if (!root.Exists || IsLink(root)) return (0, 0);
        long freed = 0;
        int removed = 0;
        foreach (FileSystemInfo item in SafeEnumerate(root))
        {
            if (IsLink(item)) continue;
            if (item is DirectoryInfo dir)
            {
                var (bytes, count) = DeleteTreeBestEffort(dir.FullName);
                freed += bytes;
                removed += count;
            }
            else if (item is FileInfo file)
            {
                long size = FileBytes(file.FullName);
                try
                {
                    file.Delete();
                    freed += size;
                    removed++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
        try { root.Delete(recursive: false); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return (freed, removed);
    }

    private static IEnumerable<FileSystemInfo> SafeEnumerate(DirectoryInfo directory)
    {
        try { return directory.GetFileSystemInfos(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsLink(FileSystemInfo item) =>
        item.LinkTarget != null || item.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
