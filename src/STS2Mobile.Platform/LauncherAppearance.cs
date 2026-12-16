namespace STS2Mobile.Platform;

/// <summary>The launcher appearance preference: follow iOS System Appearance, or force Light or Dark.</summary>
public enum LauncherAppearanceMode
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>
/// Persisted launcher appearance preference in <c>Documents/launcher/appearance</c>, plus resolution
/// against iOS System Appearance and the optional <c>STS2_APPEARANCE</c> simulator preview override.
/// </summary>
public static class LauncherAppearance
{
    public const string FileName = "appearance";
    public const string EnvOverride = "STS2_APPEARANCE";

    /// <summary>Missing, unreadable or unknown values default to <see cref="LauncherAppearanceMode.System"/>.</summary>
    public static LauncherAppearanceMode Read(string launcherFolder)
    {
        try
        {
            string text = File.ReadAllText(Path.Combine(launcherFolder, FileName)).Trim();
            return Parse(text) ?? LauncherAppearanceMode.System;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return LauncherAppearanceMode.System;
        }
    }

    /// <summary>Atomically writes the player's appearance choice into <paramref name="launcherFolder"/>.</summary>
    public static void Write(string launcherFolder, LauncherAppearanceMode mode)
    {
        Directory.CreateDirectory(launcherFolder);
        string path = Path.Combine(launcherFolder, FileName);
        string temporary = path + ".partial";
        File.WriteAllText(temporary, Format(mode) + "\n");
        File.Move(temporary, path, overwrite: true);
    }

    public static LauncherAppearanceMode? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Trim().ToLowerInvariant() switch
        {
            "system" => LauncherAppearanceMode.System,
            "light" => LauncherAppearanceMode.Light,
            "dark" => LauncherAppearanceMode.Dark,
            _ => null,
        };
    }

    public static string Format(LauncherAppearanceMode mode) => mode switch
    {
        LauncherAppearanceMode.Light => "light",
        LauncherAppearanceMode.Dark => "dark",
        _ => "system",
    };

    public static string Label(LauncherAppearanceMode mode) => mode switch
    {
        LauncherAppearanceMode.Light => "Light",
        LauncherAppearanceMode.Dark => "Dark",
        _ => "System",
    };

    /// <summary>Applies <paramref name="envOverride"/> (<c>STS2_APPEARANCE=light|dark|system</c>) over the saved mode when valid.</summary>
    public static LauncherAppearanceMode Effective(LauncherAppearanceMode saved, string? envOverride) =>
        Parse(envOverride) ?? saved;

    /// <summary>Resolves whether the launcher should render its Dark palette for the given mode and iOS system style.</summary>
    public static bool ResolveIsDark(LauncherAppearanceMode effectiveMode, bool systemIsDark) => effectiveMode switch
    {
        LauncherAppearanceMode.Light => false,
        LauncherAppearanceMode.Dark => true,
        _ => systemIsDark,
    };
}

/// <summary>
/// In-memory cache of the saved launcher appearance preference, active override mode, and resolved palette state.
/// Disk reads happen only when explicitly synced (startup and resume); periodic polling queries the OS only while
/// following <see cref="LauncherAppearanceMode.System"/>.
/// </summary>
public sealed class LauncherAppearanceState
{
    private bool _synced;

    public LauncherAppearanceMode SavedMode { get; private set; } = LauncherAppearanceMode.System;
    public LauncherAppearanceMode ActiveMode { get; private set; } = LauncherAppearanceMode.System;
    public bool IsDark { get; private set; }

    public bool SyncFromDisk(
        string launcherFolder,
        string? envOverride,
        Func<bool> readSystemDark,
        Action<LauncherAppearanceMode> setOverride) =>
        ApplySaved(LauncherAppearance.Read(launcherFolder), envOverride, readSystemDark, setOverride);

    public bool ApplySaved(
        LauncherAppearanceMode saved,
        string? envOverride,
        Func<bool> readSystemDark,
        Action<LauncherAppearanceMode> setOverride)
    {
        SavedMode = saved;
        LauncherAppearanceMode effective = LauncherAppearance.Effective(saved, envOverride);
        if (!_synced || effective != ActiveMode)
        {
            ActiveMode = effective;
            setOverride(effective);
        }
        bool dark = effective == LauncherAppearanceMode.System
            ? readSystemDark()
            : LauncherAppearance.ResolveIsDark(effective, systemIsDark: false);
        bool changed = !_synced || dark != IsDark;
        IsDark = dark;
        _synced = true;
        return changed;
    }

    public bool PollSystem(Func<bool> readSystemDark)
    {
        if (!_synced || ActiveMode != LauncherAppearanceMode.System) return false;
        bool dark = readSystemDark();
        if (dark == IsDark) return false;
        IsDark = dark;
        return true;
    }
}
