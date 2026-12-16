namespace STS2Mobile.Platform.Tests;

public sealed class AppStorageTests : IDisposable
{
    private const string BundleId = "com.example.sts2test";
    private readonly string _container = Directory.CreateTempSubdirectory("sts2-app-storage-").FullName;

    private string Docs => Path.Combine(_container, "Documents");
    private string Caches => Path.Combine(_container, "Library", "Caches");

    public void Dispose() => Directory.Delete(_container, recursive: true);

    [Fact]
    public void MeasuresAllStorageCategoriesIncludingMetalCaches()
    {
        WriteBytes("Documents/game/FullGame.pck", 5000);
        WriteBytes("Documents/game.download.json", 120);
        WriteBytes("Documents/mod-inputs/ModA/ModA.dll", 700);
        WriteBytes("Documents/mods/ModA/ModA.dll", 700);
        WriteBytes("Documents/save-backups/20261129T100000Z-manual/steam/123/profile.save", 300);
        WriteBytes("Documents/shader_cache/entry.bin", 900);
        WriteBytes("Documents/shader-warmup-done.txt", 40);
        WriteBytes($"Library/Caches/{BundleId}/com.apple.metal/functions.data", 1500);
        WriteBytes("Library/Caches/com.apple.metalfe/cache.bin", 600);
        WriteBytes($"Library/Caches/{BundleId}/Cache.db", 9999);

        var measured = AppStorage.Measure(Docs, Caches, BundleId);
        Assert.Equal(5120, measured.GameBytes);
        Assert.Equal(1400, measured.ModsBytes);
        Assert.Equal(300, measured.SaveBackupsBytes);
        Assert.Equal(3040, measured.ShaderCacheBytes);
        Assert.Equal(9860, measured.TotalBytes);
    }

    [Fact]
    public void ClearShaderCacheDeletesEngineAndMetalCachesWithoutTouchingGameSavesModsOrHttpCache()
    {
        WriteBytes("Documents/game/FullGame.pck", 4096);
        WriteBytes("Documents/steam/76561198000000001/profile.save", 256);
        WriteBytes("Documents/mod-inputs/ModA/ModA.json", 128);
        WriteBytes("Documents/save-backups/20261129T100000Z-manual/steam/76561198000000001/profile.save", 256);
        WriteBytes("Documents/shader_cache/nested/pipeline.cache", 2048);
        WriteBytes("Documents/shader-warmup-done.txt", 32);
        WriteBytes($"Library/Caches/{BundleId}/com.apple.metal/libraries.data", 1024);
        WriteBytes($"Library/Caches/{BundleId}/functions.data", 512);
        WriteBytes("Library/Caches/com.apple.metal/global.data", 256);
        WriteBytes($"Library/Caches/{BundleId}/Cache.db", 1000);

        var cleared = AppStorage.ClearShaderCache(Docs, Caches, BundleId);
        Assert.True(cleared.WarmupMarkerCleared);
        Assert.Equal(3872, cleared.FreedBytes);
        Assert.True(cleared.RemovedItems >= 5);

        Assert.False(File.Exists(Path.Combine(Docs, "shader-warmup-done.txt")));
        Assert.False(Directory.Exists(Path.Combine(Docs, "shader_cache")));
        Assert.False(Directory.Exists(Path.Combine(Caches, BundleId, "com.apple.metal")));
        Assert.False(File.Exists(Path.Combine(Caches, BundleId, "functions.data")));
        Assert.False(Directory.Exists(Path.Combine(Caches, "com.apple.metal")));

        Assert.True(File.Exists(Path.Combine(Docs, "game", "FullGame.pck")));
        Assert.True(File.Exists(Path.Combine(Docs, "steam", "76561198000000001", "profile.save")));
        Assert.True(File.Exists(Path.Combine(Docs, "mod-inputs", "ModA", "ModA.json")));
        Assert.True(File.Exists(Path.Combine(Docs, "save-backups", "20261129T100000Z-manual", "steam", "76561198000000001", "profile.save")));
        Assert.True(File.Exists(Path.Combine(Caches, BundleId, "Cache.db")));

        var after = AppStorage.Measure(Docs, Caches, BundleId);
        Assert.Equal(0, after.ShaderCacheBytes);
        Assert.Equal(4096, after.GameBytes);
    }

    [Fact]
    public void DerivesCachesDirectoryFromDocumentsContainerWhenNotPassedExplicitly()
    {
        WriteBytes("Documents/shader_cache/a.bin", 400);
        WriteBytes("Library/Caches/com.apple.metal/b.bin", 600);

        var measured = AppStorage.Measure(Docs);
        Assert.Equal(1000, measured.ShaderCacheBytes);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData(1_610_612_736, "1.50 GB")]
    public void FormatsBytesConsistently(long bytes, string expected) =>
        Assert.Equal(expected, AppStorage.FormatBytes(bytes));

    private void WriteBytes(string relative, int length)
    {
        string path = Path.Combine(_container, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
    }
}
