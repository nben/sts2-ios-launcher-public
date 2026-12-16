using STS2Mobile.GamePatcher;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;
using STS2Mobile.Steam.Auth;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Depot;

namespace STS2Mobile.Steam.Tests;

public sealed class LauncherUiTests
{
    [Theory]
    [InlineData("Delete mod", LauncherChoiceTone.Destructive)]
    [InlineData("Delete the game", LauncherChoiceTone.Destructive)]
    [InlineData("Delete backup", LauncherChoiceTone.Destructive)]
    [InlineData("Sign out of Steam", LauncherChoiceTone.Destructive)]
    [InlineData("Add code mod", LauncherChoiceTone.Caution)]
    [InlineData("Add code mods", LauncherChoiceTone.Caution)]
    [InlineData("Allow relay", LauncherChoiceTone.Caution)]
    [InlineData(ToolsScreen.ConfirmLabel, LauncherChoiceTone.Caution)]
    [InlineData("Download", LauncherChoiceTone.Primary)]
    [InlineData("Restore backup", LauncherChoiceTone.Primary)]
    [InlineData("Play without mods", LauncherChoiceTone.Primary)]
    [InlineData("Turn on the lock and play", LauncherChoiceTone.Primary)]
    public void ChoiceButtonToneSeparatesSecurityConsentsAndDestructiveActions(string label, LauncherChoiceTone expected) =>
        Assert.Equal(expected, LauncherChoiceStyle.Classify(label));

    [Fact]
    public void EdgeSwipeDetectorTriggersOnlyForLeftEdgeHorizontalSwipes()
    {
        var swipe = new EdgeSwipeDetector();

        // Valid left-edge rightward swipe triggers back.
        swipe.OnTouchDown(0, 24, 500);
        swipe.OnDrag(0, 140, 520);
        Assert.True(swipe.OnTouchUp(0, 240, 530));

        // Mid-screen horizontal drag does not trigger back.
        swipe.OnTouchDown(0, 300, 500);
        swipe.OnDrag(0, 560, 505);
        Assert.False(swipe.OnTouchUp(0, 620, 510));

        // Short swipe below horizontal threshold does not trigger back.
        swipe.OnTouchDown(0, 20, 500);
        swipe.OnDrag(0, 100, 500);
        Assert.False(swipe.OnTouchUp(0, 120, 500));

        // Vertical scroll starting near the left edge cancels tracking.
        swipe.OnTouchDown(0, 30, 500);
        swipe.OnDrag(0, 80, 700);
        Assert.False(swipe.OnTouchUp(0, 260, 720));

        // Multi-touch cancels tracking.
        swipe.OnTouchDown(0, 20, 500);
        swipe.OnTouchDown(1, 400, 500);
        Assert.False(swipe.OnTouchUp(0, 260, 500));

        // Safe-area left inset widens the edge zone in landscape.
        swipe.OnTouchDown(0, 150, 400, leftSafeInset: 100);
        Assert.True(swipe.OnTouchUp(0, 360, 420));
    }

    [Fact]
    public void LauncherCopyUsesProvidedDeviceNounConsistentlyForIPad()
    {
        const string device = "iPad";
        var facts = new LauncherFacts(SignedIn: false, AccountName: "player", NoGameReason: EntryScreen.NoGameText(device),
            DownloadUnderWay: false, InstalledVersion: null, Device: device);

        var signIn = EntryScreen.For(facts);
        Assert.Contains("iPad sandbox", signIn.Status);
        Assert.DoesNotContain("iPhone", signIn.Status);

        var home = EntryScreen.For(facts with { SignedIn = true, NoGameReason = null });
        Assert.Contains("on this iPad", home.Status);
        Assert.Equal("On this iPad", home.Rows[0].Value);
        Assert.Equal("", home.Rows.Single(row => row.Label == EntryScreen.CloudSavesRow).Value);
        Assert.DoesNotContain("iPhone", home.Status);

        var installed = new InstalledBuild(GameInstaller.BetaBranch, GameProfile.Current.Steam!.Manifest, 27301894, "0.115.0", Tested: true);
        var build = new BranchBuild(GameInstaller.BetaBranch, 27301894, GameProfile.Current.Steam!.Manifest);
        var version = VersionScreen.For(new VersionFacts(installed, new BuildsOnSteam(build, build), Device: device));
        Assert.Equal("On this iPad", version.Facts[0].Label);
        Assert.Contains("on this iPad", version.Facts.Single(f => f.Label == "Steam's Beta now").Value);
        Assert.All(version.Facts, f => Assert.DoesNotContain("iPhone", f.Label + " " + f.Value));

        var check = new GameVersionCheck(GameVersionProblem.NotEnoughSpace, build, GameProfile.Current, 5_000_000_000, 1_000_000_000);
        Assert.Contains("this iPad has 1.0 GB", GameInstallMessages.Problem(check, "Beta", device));
        Assert.Contains("from this iPad?", GameInstallMessages.ConfirmDelete(2_000_000_000, device));
        Assert.Contains("on this iPad", GameInstallMessages.DeletedNoticeFor(device).Text);
        Assert.Contains("for this iPad", GameInstallMessages.Downloaded(check with { Problem = GameVersionProblem.None }, "0.115.0", 1_000_000_000, device: device).Text);
        Assert.Contains("This iPad ran out of space", GameInstallMessages.Failure(new IOException("full", 28), device));

        Assert.Contains("this iPad", SignOut.QuestionFor(device));
        Assert.Contains("this iPad", SignOut.Result(new(Revoked: true, Forgotten: true), device).Text);
        Assert.Contains("This iPad", SteamAccount.NoPasscodeFor(device));
        Assert.Contains("this iPad", SteamAccount.Describe(lockToken: true, tokenLocked: false, device));
        Assert.Contains("this iPad", ToolsScreen.QuestionFor(device));
        Assert.Contains("this iPad", ToolsScreen.ClearShaderCacheQuestionFor(device));
        Assert.Contains("this iPad", ToolsScreen.Status(UnlockAllState.Offered, device));
        Assert.Contains("This iPad", ModSignIn.NoPasscodeFor(device));
        Assert.Contains("this iPad", AboutScreen.Status(("1.4.0", "1"), device));
        Assert.Contains("this iPad", SignInFailure.Describe(new SteamTokenUnavailableException(new InvalidOperationException("denied")), device));
        Assert.Contains("this iPad", CloudDiagnostics.Describe(new SteamTokenUnavailableException(), "download", device));
        Assert.Contains("This iPad ran out of storage space", CloudDiagnostics.Describe(new IOException("full", 28), "download", device));
        Assert.Contains("this iPad", SettingsScreen.CoolDownSubtitle(device));
        Assert.DoesNotContain("iPhone", SettingsScreen.CoolDownSubtitle(device));
    }

    [Fact]
    public void SettingsScreenMapsAppearanceOrientationScreenFitAndBatteryChoices()
    {
        Assert.Equal(LauncherAppearanceMode.System, SettingsScreen.AppearanceForIndex(0));
        Assert.Equal(LauncherAppearanceMode.Light, SettingsScreen.AppearanceForIndex(1));
        Assert.Equal(LauncherAppearanceMode.Dark, SettingsScreen.AppearanceForIndex(2));
        Assert.Equal(LauncherAppearanceMode.System, SettingsScreen.AppearanceForIndex(99));

        Assert.Equal(ScreenFit.SafeArea, SettingsScreen.ScreenFitForIndex(0));
        Assert.Equal(ScreenFit.FullScreen, SettingsScreen.ScreenFitForIndex(1));

        var startPortrait = SettingsScreen.WithStartInPortrait(PhoneGraphicsSettings.Default, true);
        Assert.True(startPortrait.StartInPortrait);
        Assert.True(startPortrait.PortraitMode);
        Assert.True(startPortrait.PortraitDefault);
        Assert.Contains("landscape", SettingsScreen.ScreenFitHelp(startPortrait));

        var startLandscape = SettingsScreen.WithStartInPortrait(startPortrait, false);
        Assert.False(startLandscape.StartInPortrait);
        Assert.False(startLandscape.PortraitMode);
        Assert.False(startLandscape.PortraitDefault);
        Assert.Contains("black side bars", SettingsScreen.ScreenFitHelp(startLandscape));
        Assert.Contains("edge-to-edge", SettingsScreen.ScreenFitHelp(startLandscape with { ScreenFit = ScreenFit.FullScreen }));

        var off = SettingsScreen.WithBatteryPresetIndex(PhoneGraphicsSettings.Default, 0);
        Assert.Equal(BatteryPreset.Off, off.Preset);
        Assert.Equal(SettingsScreen.PresetOptions, SettingsScreen.BatteryPresetOptions(off));
        Assert.Equal(0, SettingsScreen.BatteryPresetIndex(off));

        var custom = SettingsScreen.WithResolutionIndex(off, 1);
        Assert.Equal(RenderResolution.Reduced, custom.Resolution);
        Assert.Equal(BatteryPreset.Custom, custom.Preset);
        Assert.Equal(SettingsScreen.PresetOptionsWithCustom, SettingsScreen.BatteryPresetOptions(custom));
        Assert.Equal(3, SettingsScreen.BatteryPresetIndex(custom));
        Assert.Equal(custom, SettingsScreen.WithBatteryPresetIndex(custom, 3));

        Assert.False(SettingsScreen.IsResolutionPending(PhoneGraphicsSettings.Default, 2.0 / 3.0));
        Assert.True(SettingsScreen.IsResolutionPending(off, 2.0 / 3.0));
        Assert.Contains("Safe area", SettingsScreen.Summary(LauncherAppearanceMode.System, PhoneGraphicsSettings.Default));
        Assert.Contains("Haptics On", SettingsScreen.Summary(LauncherAppearanceMode.System, PhoneGraphicsSettings.Default));
        Assert.Contains("Full screen", SettingsScreen.Summary(LauncherAppearanceMode.Dark, startPortrait with { ScreenFit = ScreenFit.FullScreen }));
        Assert.Contains("Haptics Off", SettingsScreen.Summary(LauncherAppearanceMode.Dark, startPortrait with { HapticsEnabled = false }));
    }
}
