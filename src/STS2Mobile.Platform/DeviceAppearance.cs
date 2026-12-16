namespace STS2Mobile.Platform;

/// <summary>
/// Native iOS System Appearance bridge (<c>native/appearance.mm</c>). Reads <c>UITraitCollection.userInterfaceStyle</c>
/// and applies an optional Light/Dark override to UIKit windows and the setup overlay. Off iOS this reports unknown
/// (defaulting to Light) and no-ops overrides.
/// </summary>
public static unsafe class DeviceAppearance
{
    public const int Unknown = -1;

    private static readonly delegate* unmanaged<int> SystemIsDarkFunction =
        (delegate* unmanaged<int>)NativeExports.Find("sts2_appearance_system_is_dark");
    private static readonly delegate* unmanaged<int, void> SetOverrideFunction =
        (delegate* unmanaged<int, void>)NativeExports.Find("sts2_appearance_set_override");

    /// <summary>1 when iOS is in Dark Mode, 0 when Light, or <see cref="Unknown"/> off iOS.</summary>
    public static int SystemStyle() => SystemIsDarkFunction != null ? SystemIsDarkFunction() : Unknown;

    /// <summary>True when iOS System Appearance is Dark; false in Light Mode or off iOS.</summary>
    public static bool IsSystemDark() => SystemStyle() == 1;

    /// <summary>Applies the chosen appearance mode to UIKit windows and the setup overlay.</summary>
    public static void SetOverride(LauncherAppearanceMode mode)
    {
        if (SetOverrideFunction != null) SetOverrideFunction((int)mode);
    }
}
