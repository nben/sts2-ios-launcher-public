using STS2Mobile.Platform;

namespace STS2Mobile.Platform.Tests;

public sealed class LauncherAppearanceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "launcher-appearance-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void MissingOrInvalidFileDefaultsToSystem()
    {
        Assert.Equal(LauncherAppearanceMode.System, LauncherAppearance.Read(_folder));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, LauncherAppearance.FileName), "sepia");
        Assert.Equal(LauncherAppearanceMode.System, LauncherAppearance.Read(_folder));
    }

    [Theory]
    [InlineData(LauncherAppearanceMode.System)]
    [InlineData(LauncherAppearanceMode.Light)]
    [InlineData(LauncherAppearanceMode.Dark)]
    public void ChoiceRoundTripsAtomically(LauncherAppearanceMode mode)
    {
        LauncherAppearance.Write(_folder, mode);
        Assert.Equal(mode, LauncherAppearance.Read(_folder));
        Assert.False(File.Exists(Path.Combine(_folder, LauncherAppearance.FileName + ".partial")));
    }

    [Fact]
    public void EnvironmentOverrideTakesPrecedenceWhenValid()
    {
        Assert.Equal(LauncherAppearanceMode.Dark, LauncherAppearance.Effective(LauncherAppearanceMode.Light, "dark"));
        Assert.Equal(LauncherAppearanceMode.Light, LauncherAppearance.Effective(LauncherAppearanceMode.Dark, " LIGHT "));
        Assert.Equal(LauncherAppearanceMode.System, LauncherAppearance.Effective(LauncherAppearanceMode.Dark, "system"));
        Assert.Equal(LauncherAppearanceMode.Dark, LauncherAppearance.Effective(LauncherAppearanceMode.Dark, null));
        Assert.Equal(LauncherAppearanceMode.Light, LauncherAppearance.Effective(LauncherAppearanceMode.Light, "invalid"));
    }

    [Theory]
    [InlineData(LauncherAppearanceMode.System, false, false)]
    [InlineData(LauncherAppearanceMode.System, true, true)]
    [InlineData(LauncherAppearanceMode.Light, false, false)]
    [InlineData(LauncherAppearanceMode.Light, true, false)]
    [InlineData(LauncherAppearanceMode.Dark, false, true)]
    [InlineData(LauncherAppearanceMode.Dark, true, true)]
    public void EffectiveModeResolvesDarkFlag(LauncherAppearanceMode mode, bool systemIsDark, bool expectedDark) =>
        Assert.Equal(expectedDark, LauncherAppearance.ResolveIsDark(mode, systemIsDark));

    [Fact]
    public void AppearanceStateCachesSavedModeAndPollsSystemOnlyWhenFollowingSystem()
    {
        LauncherAppearance.Write(_folder, LauncherAppearanceMode.Dark);
        var state = new LauncherAppearanceState();
        bool systemDark = false;
        int systemQueries = 0;
        var overrides = new List<LauncherAppearanceMode>();

        bool readSystem() { systemQueries++; return systemDark; }

        Assert.True(state.SyncFromDisk(_folder, envOverride: null, readSystem, overrides.Add));
        Assert.Equal(LauncherAppearanceMode.Dark, state.SavedMode);
        Assert.Equal(LauncherAppearanceMode.Dark, state.ActiveMode);
        Assert.True(state.IsDark);
        Assert.Equal([LauncherAppearanceMode.Dark], overrides);
        Assert.Equal(0, systemQueries);

        // Changing disk does not affect polling, and polling skips OS queries when mode is Dark.
        LauncherAppearance.Write(_folder, LauncherAppearanceMode.Light);
        Assert.False(state.PollSystem(readSystem));
        Assert.Equal(LauncherAppearanceMode.Dark, state.SavedMode);
        Assert.Equal(0, systemQueries);

        // Switching to System queries OS once and follows subsequent live flips.
        Assert.True(state.ApplySaved(LauncherAppearanceMode.System, envOverride: null, readSystem, overrides.Add));
        Assert.Equal(LauncherAppearanceMode.System, state.SavedMode);
        Assert.Equal(LauncherAppearanceMode.System, state.ActiveMode);
        Assert.False(state.IsDark);
        Assert.Equal(1, systemQueries);
        Assert.Equal([LauncherAppearanceMode.Dark, LauncherAppearanceMode.System], overrides);

        Assert.False(state.PollSystem(readSystem));
        Assert.Equal(2, systemQueries);

        systemDark = true;
        Assert.True(state.PollSystem(readSystem));
        Assert.True(state.IsDark);
        Assert.Equal(3, systemQueries);

        // Switching to Light stops OS queries again.
        Assert.True(state.ApplySaved(LauncherAppearanceMode.Light, envOverride: null, readSystem, overrides.Add));
        Assert.False(state.IsDark);
        Assert.Equal(3, systemQueries);
        Assert.False(state.PollSystem(readSystem));
        Assert.Equal(3, systemQueries);

        // Explicit resume sync reloads disk preference.
        LauncherAppearance.Write(_folder, LauncherAppearanceMode.Dark);
        Assert.True(state.SyncFromDisk(_folder, envOverride: null, readSystem, overrides.Add));
        Assert.Equal(LauncherAppearanceMode.Dark, state.SavedMode);
        Assert.True(state.IsDark);
    }

    [Fact]
    public void AppearanceStateSkipsSystemPollingWhenEnvOverrideForcesMode()
    {
        var state = new LauncherAppearanceState();
        int systemQueries = 0;
        var overrides = new List<LauncherAppearanceMode>();

        Assert.True(state.SyncFromDisk(_folder, envOverride: "dark", () => { systemQueries++; return false; }, overrides.Add));
        Assert.Equal(LauncherAppearanceMode.System, state.SavedMode);
        Assert.Equal(LauncherAppearanceMode.Dark, state.ActiveMode);
        Assert.True(state.IsDark);
        Assert.Equal(0, systemQueries);
        Assert.False(state.PollSystem(() => { systemQueries++; return false; }));
        Assert.Equal(0, systemQueries);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
