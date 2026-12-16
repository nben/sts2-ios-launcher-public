using System.Security.Cryptography;
using System.Text;

namespace STS2Mobile.Platform;

/// <summary>What preparing a mod's pack left out, and the kept files that hold a script, which make the pack code.</summary>
public sealed record PreparedPackFiles(IReadOnlyList<string> Omitted, IReadOnlyList<string> Scripts);

/// <summary>
/// Makes the pack a mod mounts from the pack it was imported with, which is kept. What Godot's C# export writes into every
/// pack and the game never reads from a mod's is left out; every other file is kept as it is, and the result must pass
/// <see cref="ModImport.CheckPack"/>.
/// </summary>
public static class ModPackPreparation
{
    public const string PolicyVersion = "mod-pack-2";
    private const long FileBase = 128;

    // The game reads its own project settings at start. The engine reads both caches again each time a pack is mounted,
    // where a mod's could rename the game's script classes or point the game's resource ids at its own files.
    private static readonly string[] ExportFiles = ["project.binary", ".godot/global_script_class_cache.cfg", ".godot/uid_cache.bin"];

    /// <summary>
    /// When nothing is left out the pack is copied unchanged. A failed check leaves an existing destination unchanged; input
    /// and output must be different files.
    /// </summary>
    public static PreparedPackFiles Prepare(string inputPath, string outputPath)
    {
        if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Pack preparation needs a separate output file.", nameof(outputPath));
        string temporary = outputPath + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using var input = File.OpenRead(inputPath);
            string hash = Convert.ToHexStringLower(SHA256.HashData(input));
            var pack = ModImport.ReadPack(input);
            var leftovers = new List<ModImport.PackEntry>();
            IReadOnlyList<string> scripts;
            var kept = new List<ModImport.PackEntry>();
            foreach (var entry in pack.Entries) (IsExportLeftover(entry) ? leftovers : kept).Add(entry);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                if (leftovers.Count == 0)
                {
                    input.Position = 0;
                    input.CopyTo(output);
                }
                else
                    Write(input, output, pack, kept);
                output.Flush();
                scripts = ModImport.CheckPack(output);
            }
            // The same open input is checked again so a concurrent source change cannot be accepted.
            input.Position = 0;
            if (Convert.ToHexStringLower(SHA256.HashData(input)) != hash)
                throw new InvalidDataException("The mod pack changed while it was being prepared. Try importing it again.");
            File.Move(temporary, outputPath, overwrite: true);
            return new([.. leftovers.Select(entry => entry.Path)], scripts);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("The .pck is damaged.", error);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    // In place of each C# source file the export writes a line break, or the source when asked to. A release engine never
    // opens it: a C# script is found by its path in the loaded assemblies.
    private static bool IsExportLeftover(ModImport.PackEntry entry) =>
        ExportFiles.Contains(entry.Path, StringComparer.OrdinalIgnoreCase) || entry.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private static void Write(Stream input, Stream output, ModImport.PackDirectory pack, IReadOnlyList<ModImport.PackEntry> kept)
    {
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(new byte[FileBase]);
        var offsets = new List<long>();
        var buffer = new byte[64 * 1024];
        long totalCopied = 0;
        foreach (var entry in kept)
        {
            if (entry.Size > ModImport.MaxUncompressedBytes - totalCopied)
                throw new InvalidDataException("The .pck is larger than 1 GB.");
            if (entry.Size > input.Length - totalCopied)
                throw new InvalidDataException("The .pck has overlapping entry data.");
            totalCopied += entry.Size;
            Pad(output);
            offsets.Add(output.Position - FileBase);
            input.Position = entry.Offset;
            for (long remaining = entry.Size; remaining > 0;)
            {
                int part = (int)Math.Min(buffer.Length, remaining);
                input.ReadExactly(buffer, 0, part);
                output.Write(buffer, 0, part);
                remaining -= part;
            }
        }
        Pad(output);
        long directory = output.Position;
        writer.Write(kept.Count);
        for (int i = 0; i < kept.Count; i++)
        {
            byte[] name = Encoding.UTF8.GetBytes(kept[i].Stored);
            int padded = (name.Length + 3) & ~3;
            writer.Write(padded);
            writer.Write(name);
            writer.Write(new byte[padded - name.Length]);
            writer.Write(offsets[i]);
            writer.Write(kept[i].Size);
            writer.Write(kept[i].Md5);
            writer.Write(0u);
        }
        output.Position = 0;
        foreach (uint value in new[] { 0x43504447u, 3u, pack.Major, pack.Minor, pack.Patch, 2u }) writer.Write(value);
        writer.Write(FileBase);
        writer.Write(directory);
        writer.Flush();
    }

    private static void Pad(Stream output)
    {
        int count = (int)(-output.Position & 31);
        if (count != 0) output.Write(new byte[count]);
    }
}
