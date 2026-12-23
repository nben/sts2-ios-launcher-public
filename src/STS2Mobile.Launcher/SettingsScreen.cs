using STS2Mobile.Platform;

namespace STS2Mobile.Launcher;

/// <summary>
/// Presentation logic, labels and state transitions for the launcher's Settings screen,
/// which shares <c>phone-graphics.json</c> with in-game Settings &gt; Graphics and <c>appearance</c>
/// with <see cref="LauncherAppearance"/>.
/// </summary>
public static class SettingsScreen
{
    public const string Heading = "Settings";
    public const string AppearanceSection = "Appearance";
    public const string DisplaySection = "Display & orientation";
    public const string PerformanceSection = "Performance & battery";

    public const string AppearanceFooter = "Follows iOS Appearance when set to System. Changes apply right away.";

    public static readonly string[] AppearanceOptions = ["System", "Light", "Dark"];
    public static readonly string[] OrientationOptions = ["Start in Landscape", "Start in Portrait"];
    public static readonly string[] ScreenFitOptions = ["Safe area", "Full screen"];
    public static readonly string[] PresetOptions = ["Off", "Balanced", "Maximum"];
    public static readonly string[] PresetOptionsWithCustom = ["Off", "Balanced", "Maximum", "Custom"];
    public static readonly string[] ResolutionOptions = ["100%", "83%", "67%"];

    public const string HapticsButton = "In-game haptics";
    public const string HapticsSubtitle = "Taptic feedback for cards, choices, purchases, and the map";
    public const string LowerIdleButton = "Lower FPS when idle";
    public const string CoolDownButton = "Cool down when hot";
    public const string LowerIdleSubtitle = "Drops to 30 fps while you are not touching the screen";
    public const string ResolutionPendingNote = "Reopen to apply";
    public const string PerformanceFooter =
        "Battery saver presets set render resolution, idle frame rate and cool down together. Render resolution is read when the app opens, so a change takes effect after reopening the app.";

    public static string CoolDownSubtitle(string device = "iPhone") =>
        $"Lowers frame rate when this {device} gets warm";

    public const string DisplayFooter =
        "You can also switch Portrait Mode, Screen Fit, and Haptics live in-game under Settings > Graphics.";

    public static string ScreenFitHelp(PhoneGraphicsSettings settings) =>
        settings.StartInPortrait
            ? "Applies when playing in landscape. Safe area adds black side bars beside the notch or Dynamic Island; Full screen stretches edge-to-edge."
            : settings.ScreenFit == ScreenFit.FullScreen
                ? "Full screen stretches landscape edge-to-edge across the entire display; HUD edges may sit near the notch or rounded corners."
                : "Safe area adds black side bars beside the notch or Dynamic Island so nothing at the edges sits near them.";

    public static string[] BatteryPresetOptions(PhoneGraphicsSettings settings) =>
        settings.Preset == BatteryPreset.Custom ? PresetOptionsWithCustom : PresetOptions;

    public static int BatteryPresetIndex(PhoneGraphicsSettings settings) => (int)settings.Preset;

    public static bool IsResolutionPending(PhoneGraphicsSettings settings, double appliedFactor) =>
        Math.Abs(settings.ResolutionFactor - appliedFactor) >= 0.001;

    /// <summary>Updates launch orientation in <see cref="PhoneGraphicsSettings"/> without altering other choices.</summary>
    public static PhoneGraphicsSettings WithStartInPortrait(PhoneGraphicsSettings settings, bool startInPortrait) =>
        startInPortrait
            ? settings.WithPortraitMode(true).WithPortraitDefault(true)
            : settings.WithPortraitMode(false);

    /// <summary>Applies a segment index from <see cref="AppearanceOptions"/>.</summary>
    public static LauncherAppearanceMode AppearanceForIndex(int index) => index switch
    {
        1 => LauncherAppearanceMode.Light,
        2 => LauncherAppearanceMode.Dark,
        _ => LauncherAppearanceMode.System,
    };

    /// <summary>Applies a segment index from <see cref="ScreenFitOptions"/>.</summary>
    public static ScreenFit ScreenFitForIndex(int index) =>
        index == 1 ? ScreenFit.FullScreen : ScreenFit.SafeArea;

    /// <summary>Applies a segment index from <see cref="PresetOptions"/> (Custom leaves settings unchanged).</summary>
    public static PhoneGraphicsSettings WithBatteryPresetIndex(PhoneGraphicsSettings settings, int index) => index switch
    {
        0 => settings.WithPreset(BatteryPreset.Off),
        1 => settings.WithPreset(BatteryPreset.Balanced),
        2 => settings.WithPreset(BatteryPreset.Maximum),
        _ => settings,
    };

    /// <summary>Applies a segment index from <see cref="ResolutionOptions"/>.</summary>
    public static PhoneGraphicsSettings WithResolutionIndex(PhoneGraphicsSettings settings, int index) => index switch
    {
        0 => settings with { Resolution = RenderResolution.Full },
        1 => settings with { Resolution = RenderResolution.Reduced },
        2 => settings with { Resolution = RenderResolution.Low },
        _ => settings,
    };

    public static string Summary(LauncherAppearanceMode appearance, PhoneGraphicsSettings settings) =>
        $"Appearance {LauncherAppearance.Label(appearance)}, {(settings.StartInPortrait ? "Start in Portrait" : "Start in Landscape")}, "
        + $"Screen fit {(settings.ScreenFit == ScreenFit.FullScreen ? "Full screen" : "Safe area")}, "
        + $"Haptics {(settings.HapticsEnabled ? "On" : "Off")}, "
        + $"Battery saver {settings.Preset}.";
}
