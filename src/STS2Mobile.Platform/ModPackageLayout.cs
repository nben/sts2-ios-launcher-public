using System.Text;
using System.Text.Json;

namespace STS2Mobile.Platform;

/// <param name="Length">The size the zip header or the file system reports, trusted only to refuse early.</param>
internal sealed record PackageSource(string Path, long Length, Func<Stream> Open);

/// <summary>One mod of a package: its manifest's id and flags, and its files by the path they are stored at under its own folder.</summary>
internal sealed record PackageMod(string Id, bool HasDll, bool HasPack, Dictionary<string, PackageSource> Files);

/// <summary>
/// Splits a zip or folder into its mods the way the game's loader reads a mod folder: every .json that reads as a manifest is a mod,
/// whose folder is the one holding that .json and whose code and pack are the &lt;id&gt;.dll and &lt;id&gt;.pck it declares there.
/// A mod keeps every file of its folder under its own name, whatever kind of file it is, since a mod may load its own libraries and
/// data from there. A file in a folder that holds a deeper manifest belongs to that deeper mod instead. Mods whose manifests share
/// a folder each get a copy of its files, less one another's code and pack. A file in no mod's folder is not part of any mod.
/// </summary>
internal static class ModPackageLayout
{
    private const int MaxTextBytes = 65536;

    private sealed record Manifest(PackageSource Source, string Folder, PackageMod Mod);

    /// <returns>The mods in the order of their manifests' paths.</returns>
    public static IReadOnlyList<PackageMod> Split(IEnumerable<PackageSource> sources)
    {
        var files = new Dictionary<string, PackageSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources.Where(s => !IsJunk(s.Path)))
            if (!files.TryAdd(source.Path, source)) throw new InvalidDataException("The mod contains duplicate file names.");

        var manifests = new List<Manifest>();
        foreach (var source in files.Values.Where(s => s.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).OrderBy(s => s.Path, StringComparer.Ordinal))
        {
            if (ReadSmall(source) is not { } bytes) continue;
            (string Id, bool HasDll, bool HasPack) info;
            try { info = ModPackageImport.ReadManifest(Text(bytes)); }
            catch (Exception error) when (error is JsonException or InvalidDataException) { continue; }
            if (ModPackageImport.IsReservedId(info.Id)) throw new InvalidDataException($"The mod id {info.Id} conflicts with an app or framework assembly.");
            if (manifests.FirstOrDefault(m => m.Mod.Id.Equals(info.Id, StringComparison.OrdinalIgnoreCase)) is { } twin)
                throw new InvalidDataException($"Two manifests use the mod id {info.Id} ({twin.Source.Path}, {source.Path}).");
            var stored = new Dictionary<string, PackageSource>(StringComparer.OrdinalIgnoreCase)
            {
                [info.Id + ".json"] = source with { Open = () => new MemoryStream(bytes) },
            };
            manifests.Add(new(source, source.Path[..(source.Path.LastIndexOf('/') + 1)], new(info.Id, info.HasDll, info.HasPack, stored)));
        }
        if (manifests.Count == 0)
            throw new InvalidDataException("The mod has no manifest: a .json with a usable id that sets has_dll or has_pck to true.");

        foreach (var source in files.Values)
        {
            string path = source.Path;
            if (manifests.Any(m => m.Source == source)) continue;
            var holding = manifests.Where(m => path.StartsWith(m.Folder, StringComparison.Ordinal)).ToArray();
            if (holding.Length == 0) continue;
            int depth = holding.Max(m => m.Folder.Length);
            var owners = holding.Where(m => m.Folder.Length == depth).Select(m => m.Mod).ToArray();
            string relative = path[depth..];
            var named = owners.Where(mod => IsOwnBinary(mod, relative)).ToArray();
            foreach (var mod in named.Length > 0 ? named : owners)
            {
                if (relative.Equals(ModPackageImport.PreparedPack, StringComparison.OrdinalIgnoreCase) && mod.HasPack)
                    throw new InvalidDataException($"Unexpected file {path}: the app stores {mod.Id}'s prepared pack under that name.");
                if (!mod.Files.TryAdd(relative, source))
                    throw new InvalidDataException($"Unexpected file {path}: the manifest of {mod.Id} is stored under that name.");
            }
        }
        foreach (var mod in manifests.Select(m => m.Mod))
        {
            if (mod.HasDll && !mod.Files.ContainsKey(mod.Id + ".dll")) throw new InvalidDataException($"The manifest of {mod.Id} declares code, but {mod.Id}.dll is missing.");
            if (mod.HasPack && !mod.Files.ContainsKey(mod.Id + ".pck")) throw new InvalidDataException($"The manifest of {mod.Id} declares a pack, but {mod.Id}.pck is missing.");
        }
        return manifests.Select(m => m.Mod).ToArray();
    }

    private static bool IsOwnBinary(PackageMod mod, string relative) =>
        relative.Equals(mod.Id + ".dll", StringComparison.OrdinalIgnoreCase) || relative.Equals(mod.Id + ".pck", StringComparison.OrdinalIgnoreCase)
        || relative.Equals(mod.Id + ".pdb", StringComparison.OrdinalIgnoreCase);

    /// <summary>The file's bytes, or null when it is larger than a manifest or config may be.</summary>
    public static byte[]? ReadSmall(PackageSource source)
    {
        if (source.Length > MaxTextBytes) return null;
        using var stream = source.Open();
        var buffer = new byte[MaxTextBytes + 1];
        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return read > MaxTextBytes ? null : buffer[..read];
    }

    public static string Text(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsSpan(Encoding.UTF8.Preamble.Length) : bytes);

    private static bool IsJunk(string path) =>
        path.StartsWith("__MACOSX/", StringComparison.Ordinal) || Path.GetFileName(path) is ".DS_Store" or "Thumbs.db" or "desktop.ini";
}
