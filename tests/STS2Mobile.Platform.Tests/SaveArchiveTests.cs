using System.IO.Compression;
using System.Text;

namespace STS2Mobile.Platform.Tests;

public sealed class SaveArchiveTests : IDisposable
{
    private const string Account = "76561198000000001";
    private const string OtherAccount = "76561198000000002";
    private readonly string _sandbox = Directory.CreateTempSubdirectory("sts2-save-archive-").FullName;

    public SaveArchiveTests()
    {
        Put($"steam/{Account}/settings.save", "device settings");
        Put($"steam/{Account}/settings.save.backup", "device settings backup");
        Put($"steam/{Account}/profile.save", "{\"current\":1}");
        Put($"steam/{Account}/profile1/saves/progress.save", "live progress");
        Put($"steam/{Account}/profile1/saves/history/1793500000.run", "run 1");
        Put($"steam/{Account}/modded/profile1/saves/progress.save", "live modded");
    }

    public void Dispose() => Directory.Delete(_sandbox, recursive: true);

    [Fact]
    public void ExportCreatesDatedArchiveReplacesPreviousAndSkipsDeviceSettingsAndCorruptFiles()
    {
        Put($"steam/{Account}/profile1/saves/progress.save.corrupt", "corrupt");
        string outDir = Path.Combine(_sandbox, "export");

        var first = SaveArchive.Export(_sandbox, Account, outDir, new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc));
        Assert.NotNull(first);
        var second = SaveArchive.Export(_sandbox, Account, outDir, new DateTime(2026, 11, 29, 14, 35, 0, DateTimeKind.Utc));
        Assert.NotNull(second);

        Assert.Equal("sts2-saves-2026-11-29-1435.zip", Path.GetFileName(second.ArchivePath));
        Assert.Equal([second.ArchivePath], Directory.GetFiles(outDir));
        Assert.Equal(4, second.Files);
        Assert.Equal(1, second.Profiles);
        Assert.Equal(1, second.FinishedRuns);

        using var zip = ZipFile.OpenRead(second.ArchivePath);
        var names = zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal([
            $"steam/{Account}/modded/profile1/saves/progress.save",
            $"steam/{Account}/profile.save",
            $"steam/{Account}/profile1/saves/history/1793500000.run",
            $"steam/{Account}/profile1/saves/progress.save",
        ], names);
    }

    [Fact]
    public void ExportReturnsNullWhenNoSavesExist()
    {
        Directory.Delete(Path.Combine(_sandbox, $"steam/{Account}"), recursive: true);
        Put($"steam/{Account}/settings.save", "only settings");

        Assert.Null(SaveArchive.Export(_sandbox, Account, Path.Combine(_sandbox, "export"), DateTime.UtcNow));
    }

    [Fact]
    public void ExportInspectAndImportRoundTripCreatesSafetyBackupAndKeepsDeviceSettings()
    {
        string exportDir = Path.Combine(_sandbox, "export");
        var exported = SaveArchive.Export(_sandbox, Account, exportDir, new DateTime(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc))!;

        // Mutate live saves to simulate older/different local state.
        Put($"steam/{Account}/profile1/saves/progress.save", "changed locally");
        Put($"steam/{Account}/settings.save", "updated device settings");

        var inspection = SaveArchive.Inspect(exported.ArchivePath);
        Assert.Equal(4, inspection.Files);
        Assert.Equal(1, inspection.Profiles);
        Assert.Equal(1, inspection.FinishedRuns);
        Assert.True(inspection.HasModded);
        Assert.Equal(Account, inspection.ArchiveAccount);

        var result = SaveArchive.Import(_sandbox, Account, exported.ArchivePath, new DateTime(2026, 11, 29, 11, 0, 0, DateTimeKind.Utc));
        Assert.Equal(4, result.FilesImported);
        Assert.Equal("20261129T110000Z-before-import", result.SafetyBackupId);
        Assert.Equal("live progress", Read($"steam/{Account}/profile1/saves/progress.save"));
        Assert.Equal("live modded", Read($"steam/{Account}/modded/profile1/saves/progress.save"));
        Assert.Equal("updated device settings", Read($"steam/{Account}/settings.save"));
        Assert.Equal("changed locally", Read($"save-backups/20261129T110000Z-before-import/steam/{Account}/profile1/saves/progress.save"));

        var backups = new SaveBackupStore(_sandbox).List(Account);
        Assert.Single(backups);
        Assert.Equal(SaveBackupKind.BeforeImport, backups[0].Kind);
        Assert.Equal("Before save import", SaveBackupStore.DescribeKind(backups[0].Kind));
    }

    [Fact]
    public void ImportAcceptsDirectProfileRootAndIgnoresMacOsMetadataAndArchiveSettings()
    {
        string zipPath = WriteZip("direct.zip", [
            ("__MACOSX/profile1/._progress.save", "mac metadata", 0),
            (".DS_Store", "finder", 0),
            ("settings.save", "foreign settings", 0),
            ("profile.save", "{\"current\":2}", 0),
            ("profile2/saves/progress.save", "imported progress", 0),
        ]);

        var inspection = SaveArchive.Inspect(zipPath);
        Assert.Equal(2, inspection.Files);
        Assert.Equal(1, inspection.Profiles);
        Assert.Null(inspection.ArchiveAccount);

        SaveArchive.Import(_sandbox, Account, zipPath, new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal("imported progress", Read($"steam/{Account}/profile2/saves/progress.save"));
        Assert.Equal("device settings", Read($"steam/{Account}/settings.save"));
        Assert.False(File.Exists(Path.Combine(_sandbox, $"steam/{Account}/profile1/saves/progress.save")));
    }

    [Fact]
    public void ImportAcceptsAccountRootLayoutFromAnotherAccount()
    {
        string zipPath = WriteZip("other-account.zip", [
            ($"{OtherAccount}/profile1/saves/progress.save", "from other", 0),
        ]);

        var inspection = SaveArchive.Inspect(zipPath);
        Assert.Equal(OtherAccount, inspection.ArchiveAccount);

        SaveArchive.Import(_sandbox, Account, zipPath, new DateTime(2026, 11, 29, 12, 30, 0, DateTimeKind.Utc));
        Assert.Equal("from other", Read($"steam/{Account}/profile1/saves/progress.save"));
    }

    [Theory]
    [InlineData("traversal", "../escape.save")]
    [InlineData("nested traversal", "steam/76561198000000001/../../escape.save")]
    [InlineData("absolute", "/etc/passwd")]
    [InlineData("drive", "C:/profile1/saves/progress.save")]
    [InlineData("dot segment", "./profile1/saves/progress.save")]
    [InlineData("unexpected extension", "profile1/saves/evil.dll")]
    [InlineData("unexpected root file", "readme.txt")]
    [InlineData("unexpected folder", "mods/MyMod/MyMod.dll")]
    public void RejectsUnsafePathsAndUnexpectedStructureWithoutTouchingLiveSaves(string _, string entryName)
    {
        string zipPath = WriteZip("unsafe.zip", [
            ("profile1/saves/progress.save", "valid", 0),
            (entryName, "bad", 0),
        ]);

        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(zipPath));
        Assert.Throws<InvalidDataException>(() => SaveArchive.Import(_sandbox, Account, zipPath, DateTime.UtcNow));
        AssertLiveSavesUntouched();
    }

    [Fact]
    public void RejectsSymlinkAndSpecialUnixFileEntries()
    {
        const int symlinkAttributes = (0xA000 << 16);
        const int fifoAttributes = (0x1000 << 16);

        string symlinkZip = WriteZip("symlink.zip", [
            ("profile1/saves/progress.save", "/etc/passwd", symlinkAttributes),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(symlinkZip));
        Assert.Throws<InvalidDataException>(() => SaveArchive.Import(_sandbox, Account, symlinkZip, DateTime.UtcNow));

        string fifoZip = WriteZip("fifo.zip", [
            ("profile1/saves/progress.save", "pipe", fifoAttributes),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(fifoZip));
        AssertLiveSavesUntouched();
    }

    [Fact]
    public void RejectsCorruptEmptyMultiAccountDuplicateAndSettingsOnlyArchives()
    {
        string corrupt = Path.Combine(_sandbox, "corrupt.zip");
        File.WriteAllText(corrupt, "not a zip file at all");
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(corrupt));

        string empty = WriteZip("empty.zip", []);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(empty));

        string multiAccount = WriteZip("multi.zip", [
            ($"steam/{Account}/profile1/saves/progress.save", "a", 0),
            ($"steam/{OtherAccount}/profile1/saves/progress.save", "b", 0),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(multiAccount));

        string duplicateCase = WriteZip("dup.zip", [
            ("profile1/saves/progress.save", "a", 0),
            ("Profile1/saves/progress.save", "b", 0),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(duplicateCase));

        string settingsOnly = WriteZip("settings-only.zip", [
            ("settings.save", "only settings", 0),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(settingsOnly));

        AssertLiveSavesUntouched();
    }

    [Fact]
    public void EnforcesEntryCountAndUncompressedByteLimits()
    {
        string many = WriteZip("many.zip", [
            ("profile1/saves/progress.save", "a", 0),
            ("profile1/saves/history/1.run", "b", 0),
            ("profile1/saves/history/2.run", "c", 0),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(many, maxEntries: 2));
        Assert.Throws<InvalidDataException>(() => SaveArchive.Import(_sandbox, Account, many, DateTime.UtcNow, maxEntries: 2, maxBytes: 1024));

        string bomb = WriteZip("bomb.zip", [
            ("profile1/saves/progress.save", new string('A', 2048), 0),
        ]);
        Assert.Throws<InvalidDataException>(() => SaveArchive.Inspect(bomb, maxBytes: 512));
        Assert.Throws<InvalidDataException>(() => SaveArchive.Import(_sandbox, Account, bomb, DateTime.UtcNow, maxEntries: 100, maxBytes: 512));
        AssertLiveSavesUntouched();
    }

    [Fact]
    public void RollsBackLiveSavesWhenSwapFails()
    {
        string zipPath = WriteZip("good.zip", [
            ("profile1/saves/progress.save", "new imported progress", 0),
        ]);

        Assert.Throws<IOException>(() => SaveArchive.Import(
            _sandbox,
            Account,
            zipPath,
            new DateTime(2026, 11, 29, 13, 0, 0, DateTimeKind.Utc),
            SaveArchive.DefaultMaxEntries,
            SaveArchive.DefaultMaxUncompressedBytes,
            beforeSwap: () => throw new IOException("simulated disk failure")));

        Assert.Equal("live progress", Read($"steam/{Account}/profile1/saves/progress.save"));
        Assert.Equal("device settings", Read($"steam/{Account}/settings.save"));
        Assert.False(Directory.Exists(Path.Combine(_sandbox, $"steam/{Account}.restore-staging")));
        Assert.False(Directory.Exists(Path.Combine(_sandbox, $"steam/{Account}.restore-previous")));
    }

    private void AssertLiveSavesUntouched()
    {
        Assert.Equal("live progress", Read($"steam/{Account}/profile1/saves/progress.save"));
        Assert.Equal("device settings", Read($"steam/{Account}/settings.save"));
        Assert.Empty(new SaveBackupStore(_sandbox).List(Account));
    }

    private string WriteZip(string name, (string Path, string Content, int ExternalAttributes)[] entries)
    {
        string path = Path.Combine(_sandbox, name);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
        foreach (var (entryPath, content, attrs) in entries)
        {
            var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
            if (attrs != 0) entry.ExternalAttributes = attrs;
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(content);
        }
        return path;
    }

    private void Put(string relative, string text)
    {
        string path = Path.Combine(_sandbox, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(_sandbox, relative));
}
