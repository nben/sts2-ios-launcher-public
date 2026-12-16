using System.Text.Json;

namespace STS2Mobile.Platform;

/// <summary>Where a mod package came from, as the code question names it, and the installed mods it updates: an update's code is
/// asked about again only when it has something the installed copy's code did not.</summary>
public sealed record ModPackageSource(string Name, IReadOnlySet<string> Updates)
{
    public static ModPackageSource Zip { get; } = new("the zip", new HashSet<string>());
    public static ModPackageSource Folder { get; } = new("the folder", new HashSet<string>());
}

/// <summary>What one mod's code is, for the code question: an assembly, scripts in its pack, and what its assemblies reach.</summary>
internal readonly record struct ModCode(bool Assembly, bool Scripts, ModCodeReach Reach)
{
    /// <summary>What this code has that <paramref name="installed"/> did not, in the code question's words; empty when nothing.</summary>
    public string[] AddedTo(ModCode installed)
    {
        var added = new List<string>();
        if (Assembly && !installed.Assembly) added.Add("contains .NET code");
        if (Scripts && !installed.Scripts) added.Add("holds scripts in its pack");
        var reach = Reach & ~installed.Reach;
        added.AddRange(ModPackageImport.ReachText.Where(item => reach.HasFlag(item.Reach)).Select(item => item.Text));
        if (reach.HasFlag(ModCodeReach.TooLarge)) added.Add("has code too large to check");
        return [.. added];
    }

    public static ModCodeReach Scan(IEnumerable<Func<Stream>> assemblies)
    {
        long budget = ModImport.MaxUncompressedBytes;
        var reach = ModCodeReach.None;
        foreach (var open in assemblies)
        {
            using var input = open();
            reach |= ModCodeScan.Scan(input, ref budget);
        }
        return reach;
    }

    public static ModCodeReach Scan(IEnumerable<PackageSource> assemblies, IDictionary<string, ModCodeReach> scanned, ref long remainingBudget)
    {
        var reach = ModCodeReach.None;
        foreach (var assembly in assemblies)
        {
            if (!scanned.TryGetValue(assembly.Path, out var entryReach))
            {
                using var input = assembly.Open();
                entryReach = ModCodeScan.Scan(input, ref remainingBudget);
                scanned[assembly.Path] = entryReach;
            }
            reach |= entryReach;
        }
        return reach;
    }

    public static bool IsAssembly(string path) => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    /// <summary>The stored copy of mod <paramref name="id"/> in <paramref name="folder"/>, scanned again so that both sides are read by
    /// the same rules; null when it cannot be read, so an update of it is asked about as a new mod.</summary>
    public static ModCode? Installed(string folder, string id)
    {
        try
        {
            var info = ModPackageImport.ReadManifest(File.ReadAllText(Path.Combine(folder, id + ".json")));
            string pack = Path.Combine(folder, ModPackageImport.PreparedPack);
            bool scripts = false;
            if (info.HasPack && File.Exists(pack))
            {
                using var stream = File.OpenRead(pack);
                scripts = ModImport.CheckPack(stream).Count > 0;
            }
            var assemblies = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(IsAssembly)
                .Select(path => (Func<Stream>)(() => File.OpenRead(path)));
            return new(info.HasDll, scripts, Scan(assemblies));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }
}
