using System.Globalization;

namespace STS2Mobile.Platform;

public static class ShaderWarmupCache
{
    private const string Particles = "ParticlesShaderRD";
    private const string Canvas = "CanvasShaderRD";

    public static bool IsCurrent(string userRoot, string stamp)
    {
        string marker = Path.Combine(userRoot, AppStorage.ShaderWarmupMarkerFile);
        if (!File.Exists(marker)) return false;
        try
        {
            var lines = File.ReadAllLines(marker);
            if (lines.Length < 4 || lines[^1] != stamp) return false;
            var required = lines[..^1];
            if (!HasEffects(required)) return false;
            var files = Entries(userRoot);
            foreach (string entry in required)
            {
                int separator = entry.LastIndexOf(' ');
                if (separator < 1 || !long.TryParse(entry.AsSpan(separator + 1), NumberStyles.None,
                        CultureInfo.InvariantCulture, out long size) || size <= 0) return false;
                // Godot can add another compiled variant to the same file during play.
                if (!files.TryGetValue(entry[..separator], out long current) || current < size) return false;
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static int Record(string userRoot, string stamp)
    {
        var files = Entries(userRoot);
        if (!HasEffects(files.Keys))
            throw new IOException("The renderer did not save the warmed particle and canvas shaders.");

        string marker = Path.Combine(userRoot, AppStorage.ShaderWarmupMarkerFile);
        string pending = marker + ".partial";
        try
        {
            var entries = files.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture));
            File.WriteAllLines(pending, entries.Append(stamp));
            File.Move(pending, marker, overwrite: true);
        }
        finally { File.Delete(pending); }
        return files.Count;
    }

    // Renderer startup alone can create the cache directories and a default particle shader.
    private static bool HasEffects(IEnumerable<string> files) =>
        files.Count(file => file.StartsWith(Particles + "/", StringComparison.Ordinal)) > 1 &&
        files.Any(file => file.StartsWith(Canvas + "/", StringComparison.Ordinal));

    private static Dictionary<string, long> Entries(string userRoot)
    {
        string root = Path.Combine(userRoot, AppStorage.ShaderCacheFolder);
        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string family in new[] { Particles, Canvas })
        {
            var directory = new DirectoryInfo(Path.Combine(root, family));
            if (!directory.Exists) continue;
            foreach (var file in directory.EnumerateFiles("*.metal.cache", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 1,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
            }))
            {
                if (file.Length > 0) files.Add(Path.GetRelativePath(root, file.FullName), file.Length);
            }
        }
        return files;
    }
}
