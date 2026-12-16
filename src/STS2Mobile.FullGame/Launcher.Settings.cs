using System;
using System.IO;
using Godot;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Reads and writes launcher Appearance (<see cref="LauncherAppearance"/>) and shared graphics/orientation
/// settings (<see cref="PhoneGraphicsSettings"/> in <c>phone-graphics.json</c>) from the launcher's Settings screen.
/// </summary>
public partial class Launcher
{
    private static string GraphicsSettingsPath => ProjectSettings.GlobalizePath("user://" + PhoneGraphicsSettings.FileName);

    private void WireSettings()
    {
        _view.SettingsRequested += () => ShowSettings();
        _view.AppearanceSelected += SetAppearance;
        _view.StartInPortraitSelected += startInPortrait => UpdateGraphics(s => SettingsScreen.WithStartInPortrait(s, startInPortrait));
        _view.ScreenFitSelected += fit => UpdateGraphics(s => s with { ScreenFit = fit });
        _view.HapticsToggled += () => UpdateGraphics(s => s with { HapticsEnabled = !s.HapticsEnabled });
        _view.BatteryPresetSelected += index => UpdateGraphics(s => SettingsScreen.WithBatteryPresetIndex(s, index));
        _view.RenderResolutionSelected += index => UpdateGraphics(s => SettingsScreen.WithResolutionIndex(s, index));
        _view.LowerIdleFrameRateToggled += () => UpdateGraphics(s => s with { LowerIdleFrameRate = !s.LowerIdleFrameRate });
        _view.CoolDownWhenHotToggled += () => UpdateGraphics(s => s with { CoolDownWhenHot = !s.CoolDownWhenHot });
    }

    private void ShowSettings(int? preserveScroll = null)
    {
        LeaveSubScreens();
        LauncherAppearanceMode appearance = LauncherTheme.SavedMode;
        PhoneGraphicsSettings graphics = PhoneGraphicsSettings.Load(GraphicsSettingsPath);
        double appliedFactor = DevicePower.RenderScale();
        _view.ShowSettings(appearance, graphics, appliedFactor, preserveScroll);
    }

    private void SetAppearance(LauncherAppearanceMode mode)
    {
        if (mode == LauncherTheme.SavedMode) return;
        int scroll = _view.ScrollPosition;
        try
        {
            LauncherAppearance.Write(LauncherFolder, mode);
            bool themeChanged = LauncherTheme.ApplySavedAppearance(mode);
            _view.SetNotice(null);
            GD.Print($"Appearance saved: {LauncherAppearance.Label(mode)} ({(LauncherTheme.IsDark ? "dark" : "light")}).");
            if (themeChanged) _view.RefreshTheme(rebuildCurrentScreen: false);
            ShowSettings(preserveScroll: scroll);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushError("Appearance was not saved: " + error.Message);
            _view.SetNotice(Notice.Failure("Settings unchanged", "The appearance choice could not be saved. Try again."));
            ShowSettings(preserveScroll: scroll);
        }
    }

    private void UpdateGraphics(Func<PhoneGraphicsSettings, PhoneGraphicsSettings> change)
    {
        int scroll = _view.ScrollPosition;
        PhoneGraphicsSettings current = PhoneGraphicsSettings.Load(GraphicsSettingsPath);
        PhoneGraphicsSettings next = change(current);
        if (next == current) return;
        try
        {
            next.Save(GraphicsSettingsPath);
            SafeAreaCanvas.SetScreenFit(next.ScreenFit);
            _view.SetNotice(null);
            GD.Print("Launcher settings saved: ", next.Describe(DevicePower.RenderScale()));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushError("Launcher settings were not saved: " + error.Message);
            _view.SetNotice(Notice.Failure("Settings unchanged", "The setting could not be saved. Try again."));
        }
        ShowSettings(preserveScroll: scroll);
    }
}
