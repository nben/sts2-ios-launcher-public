namespace STS2Mobile.Platform.Tests;

public sealed class ShaderWarmupCacheTests : IDisposable
{
    private const string Stamp = "build-and-inventory";
    private const string Particles = "ParticlesShaderRD";
    private const string Canvas = "CanvasShaderRD";
    private readonly string _root = Directory.CreateTempSubdirectory("sts2-shader-cache-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void StampFromAnOlderLauncherRequiresWarmup()
    {
        WriteShader(Particles, 'a');
        WriteShader(Particles, 'b');
        WriteShader(Canvas, 'b');
        File.WriteAllText(Path.Combine(_root, AppStorage.ShaderWarmupMarkerFile), Stamp);

        Assert.False(ShaderWarmupCache.IsCurrent(_root, Stamp));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void MissingEffectShadersPreventRecording(int particles, int canvas)
    {
        Directory.CreateDirectory(GroupPath(Particles));
        Directory.CreateDirectory(GroupPath(Canvas));
        for (int i = 0; i < particles; i++) WriteShader(Particles, (char)('a' + i));
        if (canvas > 0) WriteShader(Canvas, 'a');

        Assert.Throws<IOException>(() => ShaderWarmupCache.Record(_root, Stamp));
        Assert.False(ShaderWarmupCache.IsCurrent(_root, Stamp));
    }

    [Fact]
    public void RecordedShadersRemainCurrentWhenTheGameAddsEffectsAndShaderVariants()
    {
        WriteShader(Particles, 'a');
        WriteShader(Particles, 'b');
        string canvas = WriteShader(Canvas, 'b');

        Assert.Equal(3, ShaderWarmupCache.Record(_root, Stamp));
        WriteShader(Particles, 'c');
        File.WriteAllBytes(canvas, [1, 2, 3, 4, 5]);

        Assert.True(ShaderWarmupCache.IsCurrent(_root, Stamp));
        Assert.False(ShaderWarmupCache.IsCurrent(_root, "different-build-and-inventory"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LostOrTruncatedShaderRequiresWarmupEvenWithAnotherEffectPresent(bool delete)
    {
        string shader = WriteShader(Particles, 'a');
        WriteShader(Particles, 'b');
        WriteShader(Canvas, 'b');
        ShaderWarmupCache.Record(_root, Stamp);
        WriteShader(Particles, 'c');

        if (delete) File.Delete(shader);
        else File.WriteAllBytes(shader, [1]);

        Assert.False(ShaderWarmupCache.IsCurrent(_root, Stamp));
    }

    private string GroupPath(string group) =>
        Path.Combine(_root, AppStorage.ShaderCacheFolder, group, new string('d', 64));

    private string WriteShader(string group, char id)
    {
        string directory = GroupPath(group);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, new string(id, 40) + ".metal.cache");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }
}
