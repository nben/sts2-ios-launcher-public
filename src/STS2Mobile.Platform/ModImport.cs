using System.Text;

namespace STS2Mobile.Platform;

/// <summary>
/// The limits and the pack check for mods added on the phone. <see cref="ModPackageImport"/> applies these limits
/// to a picked archive or an unpacked mod folder, and <see cref="CheckPack"/> refuses a Godot .pck that carries a library, a C# source or
/// another package, or that would replace a file the engine or this app needs to start, and names the files that hold scripts
/// or can load one from outside the pack.
/// </summary>
public static class ModImport
{
    public const long MaxArchiveEntries = 1024;
    public const long MaxUncompressedBytes = 1L << 30;
    private const uint PackMagic = 0x43504447; // "GDPC"
    private const int PackFormat = 3;          // Godot 4.4 and later
    private const uint PackEncrypted = 1, PackRelativeBase = 2;
    private const uint FileEncrypted = 1, FileRemoval = 2;

    // Files that load native code or other packages, C# sources (a prepared pack has none), and encrypted scripts, which cannot be read.
    private static readonly string[] RefusedExtensions = [".gde", ".cs", ".gdextension", ".dll", ".so", ".dylib", ".framework", ".a", ".wasm", ".pck", ".zip"];
    private static readonly string[] ScriptExtensions = [".gd", ".gdc"];
    private static readonly string[] RefusedPaths = ["project.godot", "project.binary", "override.cfg", "export_presets.cfg", "Launcher.tscn"];
    private static readonly string[] RefusedFolders = [".godot/mono/", "addons/", "warmup/", "native/", "staged/"];
    private static readonly string[] RefusedEngineFiles = ["global_script_class_cache.cfg", "uid_cache.bin", "extension_list.cfg"];
    // Type names a scene or resource uses to embed or attach code.
    private static readonly byte[][] CodeMarkers = [.. new[] { "GDScript", "CSharpScript", "GDExtension", "ScriptExtension", "NativeScript" }.Select(Encoding.ASCII.GetBytes)];
    // A resource can also load a script from the app's writable folder, outside the pack.
    private static readonly byte[][] ResourceMarkers = [.. CodeMarkers, Encoding.ASCII.GetBytes("user://")];
    // Godot parses these as text, where an escape such as \u0047 or \S can spell any of the above.
    private static readonly string[] TextResourceExtensions = [".tscn", ".tres", ".remap", ".import"];
    // The escapes whose character is never a letter, ':' or '/'.
    private static readonly byte[] PlainEscapes = Encoding.ASCII.GetBytes("\"\\ntrbf");

    /// <summary>One file in a pack: its path as stored, the path the engine resolves it to, and where its bytes are.</summary>
    internal sealed record PackEntry(string Stored, string Path, long Offset, long Size, byte[] Md5);

    internal sealed record PackDirectory(uint Major, uint Minor, uint Patch, IReadOnlyList<PackEntry> Entries);

    /// <summary>
    /// Reads a Godot 4 pack's directory and every file in it, refusing what a mod's pack cannot carry, and returns the files that
    /// hold a script or can load one from outside the pack, which make the pack code.
    /// </summary>
    public static IReadOnlyList<string> CheckPack(Stream pack)
    {
        var entries = ReadPack(pack).Entries;
        foreach (var entry in entries) CheckRefusedPath(entry.Path);
        var scripts = new List<string>();
        var buffer = new byte[1 << 16];
        long scannedBytes = 0;
        foreach (var (_, path, offset, size, _) in entries)
        {
            if (size > MaxUncompressedBytes - scannedBytes)
                throw new InvalidDataException("The .pck is larger than 1 GB.");
            scannedBytes += size;
            string lower = path.ToLowerInvariant();
            bool text = TextResourceExtensions.Any(extension => lower.EndsWith(extension, StringComparison.Ordinal));
            if (HasExtension(lower, ScriptExtensions) || ReachesCode(pack, path, offset, size, text, buffer)) scripts.Add(path);
        }
        return scripts;
    }

    /// <summary>
    /// <see cref="CheckPack"/> for a mod woven into the game's code, whose pack may hold no script: the weaver audits a woven
    /// mod's code through its DLL, and a script would run outside that audit.
    /// </summary>
    public static void CheckWovenPack(Stream pack)
    {
        if (CheckPack(pack) is [var script, ..])
            throw new InvalidDataException($"The .pck holds a script ({script}), and a mod prepared into the game's code cannot carry code in its pack.");
    }

    // A data file that merely contains such a name is counted too, so its mod is asked about rather than refused.
    private static bool ReachesCode(Stream pack, string path, long offset, long size, bool text, byte[] buffer)
    {
        pack.Position = offset;
        var start = new byte[Math.Min(4, size)];
        if (pack.Read(start, 0, start.Length) != start.Length) throw new InvalidDataException("The .pck is damaged.");
        string magic = start.Length == 4 ? Encoding.ASCII.GetString(start) : "";
        // A compressed resource cannot be read for its contents here, so it is refused rather than trusted.
        if (magic == "RSCC") throw new InvalidDataException($"{path} is a compressed resource, so it cannot be checked.");
        var markers = text || magic == "RSRC" ? ResourceMarkers : CodeMarkers;
        pack.Position = offset;
        int overlap = markers.Max(m => m.Length) - 1;
        long remaining = size;
        int carry = 0;
        while (remaining > 0)
        {
            int read = pack.Read(buffer, carry, (int)Math.Min(buffer.Length - carry, remaining));
            if (read <= 0) throw new InvalidDataException("The .pck is damaged.");
            remaining -= read;
            var window = buffer.AsSpan(0, carry + read);
            foreach (var marker in markers)
                if (window.IndexOf(marker) >= 0) return true;
            if (text && HasSpellingEscape(window)) return true;
            carry = Math.Min(overlap, window.Length);
            window[^carry..].CopyTo(buffer);
        }
        return false;
    }

    // A backslash at the window's end is looked at again with the next block, which starts with the carried bytes.
    private static bool HasSpellingEscape(ReadOnlySpan<byte> window)
    {
        for (int at = 0; at + 1 < window.Length; at++)
            if (window[at] == '\\' && Array.IndexOf(PlainEscapes, window[at + 1]) < 0) return true;
        return false;
    }

    /// <summary>Reads a Godot 4 pack's header and directory, refusing a damaged or ambiguous one, without judging what the files are.</summary>
    internal static PackDirectory ReadPack(Stream pack)
    {
        try
        {
            return ReadPackDirectory(pack);
        }
        catch (Exception error) when (error is EndOfStreamException or DecoderFallbackException)
        {
            throw new InvalidDataException("The .pck is damaged.");
        }
    }

    private static PackDirectory ReadPackDirectory(Stream pack)
    {
        using var reader = new BinaryReader(pack, Encoding.UTF8, leaveOpen: true);
        pack.Position = 0;
        if (pack.Length < 104 || reader.ReadUInt32() != PackMagic) throw new InvalidDataException("The .pck is not a Godot pack.");
        uint format = reader.ReadUInt32();
        uint major = reader.ReadUInt32(), minor = reader.ReadUInt32(), patch = reader.ReadUInt32();
        uint flags = reader.ReadUInt32();
        if (format != PackFormat) throw new InvalidDataException($"The .pck was made by an engine version this game does not use (pack format {format}).");
        if ((flags & PackEncrypted) != 0) throw new InvalidDataException("The .pck is encrypted, so it cannot be checked.");
        if ((flags & ~(PackEncrypted | PackRelativeBase)) != 0) throw new InvalidDataException("The .pck has unsupported flags.");
        ulong fileBase = reader.ReadUInt64(), directory = reader.ReadUInt64();
        ulong packLength = (ulong)pack.Length;
        if (packLength > (ulong)MaxUncompressedBytes) throw new InvalidDataException("The .pck is larger than 1 GB.");
        if (directory < 104 || directory > packLength - 4
            || ((flags & PackRelativeBase) != 0 && (fileBase < 104 || fileBase > packLength)))
            throw new InvalidDataException("The .pck is damaged.");
        pack.Position = (long)directory;
        uint count = reader.ReadUInt32();
        if (count > 100_000) throw new InvalidDataException("The .pck is damaged.");
        var entries = new List<PackEntry>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var strictUtf8 = new UTF8Encoding(false, true);
        for (uint i = 0; i < count; i++)
        {
            uint length = reader.ReadUInt32();
            if (length is 0 or > 4096 || (ulong)(pack.Length - pack.Position) < length + 36UL)
                throw new InvalidDataException("The .pck is damaged.");
            string stored = strictUtf8.GetString(reader.ReadBytes((int)length)).TrimEnd('\0');
            ulong offset = reader.ReadUInt64(), size = reader.ReadUInt64();
            byte[] md5 = reader.ReadBytes(16);
            uint fileFlags = reader.ReadUInt32();
            if ((fileFlags & FileEncrypted) != 0) throw new InvalidDataException($"{stored} is encrypted, so it cannot be checked.");
            if ((fileFlags & FileRemoval) != 0) throw new InvalidDataException($"The .pck removes {stored} from the game.");
            if ((fileFlags & ~(FileEncrypted | FileRemoval)) != 0) throw new InvalidDataException($"{stored} has unsupported flags.");
            ulong start = (flags & PackRelativeBase) != 0 ? fileBase : 0;
            // Subtraction bounds both additions, including offset + fileBase, before they happen.
            if (offset > packLength - start || size > packLength - start - offset)
                throw new InvalidDataException("The .pck is damaged.");
            ulong absolute = start + offset;
            if (absolute < 104) throw new InvalidDataException("The .pck is damaged.");
            string path = ResolvePackPath(stored);
            if (!paths.Add(path)) throw new InvalidDataException($"The .pck contains a duplicate path ({stored}).");
            entries.Add(new PackEntry(stored, path, (long)absolute, (long)size, md5));
        }
        long directoryEnd = pack.Position;
        long totalBytes = 0;
        long previousEnd = 0;
        foreach (var entry in entries.OrderBy(e => e.Offset))
        {
            if (entry.Size > 0 && entry.Offset < directoryEnd && entry.Offset + entry.Size > (long)directory)
                throw new InvalidDataException("The .pck has resource data inside its directory.");
            if (entry.Size > MaxUncompressedBytes - totalBytes)
                throw new InvalidDataException("The .pck is larger than 1 GB.");
            totalBytes += entry.Size;
            if (entry.Size > 0)
            {
                if (entry.Offset < previousEnd)
                    throw new InvalidDataException("The .pck has overlapping entry data.");
                previousEnd = entry.Offset + entry.Size;
            }
        }
        return new PackDirectory(major, minor, patch, entries);
    }

    private static string ResolvePackPath(string stored)
    {
        string path = stored.StartsWith("res://", StringComparison.Ordinal) ? stored[6..] : stored;
        if (path.Length == 0 || path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl)
            || path.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"The .pck contains an invalid path ({stored}).");
        return path;
    }

    private static void CheckRefusedPath(string path)
    {
        string lower = path.ToLowerInvariant();
        string logical = StripMetadataSuffixes(lower);
        if (HasExtension(lower, RefusedExtensions))
            throw new InvalidDataException($"The .pck contains {path}: a mod's pack cannot carry native libraries, C# sources, encrypted scripts or other packages.");
        if (RefusedPaths.Contains(logical, StringComparer.OrdinalIgnoreCase)
            || RefusedFolders.Any(folder => lower.StartsWith(folder, StringComparison.Ordinal))
            || RefusedEngineFiles.Contains(Path.GetFileName(logical), StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"The .pck replaces a file the app needs to start ({path}).");
    }

    // A remapped or imported file keeps its source's name with .remap or .import added.
    private static string StripMetadataSuffixes(string lower)
    {
        while (true)
        {
            if (lower.EndsWith(".remap", StringComparison.Ordinal)) lower = lower[..^6];
            else if (lower.EndsWith(".import", StringComparison.Ordinal)) lower = lower[..^7];
            else return lower;
        }
    }

    private static bool HasExtension(string lower, string[] extensions)
    {
        string logical = StripMetadataSuffixes(lower);
        return extensions.Any(e => logical.EndsWith(e, StringComparison.Ordinal));
    }
}
