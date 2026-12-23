namespace STS2Mobile.Platform.Tests;

public class OffThePhoneTests
{
    [Fact]
    public void PowerReadingsAreUnknown()
    {
        Assert.Equal(DevicePower.UnknownThermalState, DevicePower.ThermalState());
        Assert.Equal(1, DevicePower.RenderScale());
        Assert.Equal(DevicePower.UnknownBatteryPercent, DevicePower.BatteryPercent());
        Assert.Equal("unknown", DevicePower.BatteryState());
        Assert.Equal((-1d, -1d), DevicePower.TaskUsage());
    }

    [Fact]
    public void FilesPickerIsUnavailableAndReportsNoFile()
    {
        Assert.False(FilesPicker.Available);
        Assert.False(FilesPicker.Open());
        Assert.Equal(FilesPickerResult.Failed, FilesPicker.Poll(out string? path));
        Assert.Null(path);
    }

    [Fact]
    public void TheAboutScreenHasNoVersionAndNoLinkPrompts()
    {
        Assert.Null(AppAbout.Version());
        Assert.False(AppAbout.RequestStorePage());
        Assert.False(AppAbout.RequestReleasesPage());
    }

    [Fact]
    public void HapticsAndAppearanceDoNothing()
    {
        DeviceHaptics.Selection();
        DeviceHaptics.PrimaryTap();
        DeviceHaptics.LightTap();
        DeviceHaptics.Success();
        DeviceHaptics.Warning();
        DeviceHaptics.Error();
        Assert.Equal(DeviceAppearance.Unknown, DeviceAppearance.SystemStyle());
        Assert.False(DeviceAppearance.IsSystemDark());
        DeviceAppearance.SetOverride(LauncherAppearanceMode.Dark);
    }

    [Fact]
    public void ModImportRequestReachesTheBoundHostOnly()
    {
        ModImportRequests.Request();
        int presses = 0;
        ModImportRequests.Bind(() => presses++);
        ModImportRequests.Request();
        Assert.Equal(1, presses);
    }

    [Theory]
    [InlineData(-25293, true)]  // errSecAuthFailed
    [InlineData(-25291, true)]  // errSecNotAvailable
    [InlineData(-50, true)]     // errSecParam
    [InlineData(-26275, true)]  // errSecDecode
    [InlineData(0, false)]      // errSecSuccess
    [InlineData(-25308, false)] // errSecInteractionNotAllowed
    [InlineData(-128, false)]   // errSecUserCanceled
    [InlineData(-34018, false)] // errSecMissingEntitlement
    [InlineData(-25299, false)] // errSecDuplicateItem
    public void KeychainUnlockedFallbackOnlyAllowsNoPasscodeStatuses(int status, bool expected) =>
        Assert.Equal(expected, AppleKeychain.IsPasscodeUnavailable(status));

    [Fact]
    public void KeychainTryReplaceDoesNotDeleteExistingItemOnAddErrorOrLockOnlyPasscodeUnavailable()
    {
        var calls = new List<string>();
        Assert.Throws<InvalidOperationException>(() => AppleKeychain.TryReplaceCore(
            "slot-0",
            askOwner: true,
            allowUnlockedFallback: true,
            add: (account, askOwner) =>
            {
                calls.Add($"add:{account}:{askOwner}");
                return -34018;
            },
            delete: account => calls.Add($"delete:{account}"),
            out _));
        Assert.Equal(["add:slot-0:True"], calls);

        calls.Clear();
        bool stored = AppleKeychain.TryReplaceCore(
            "slot-1",
            askOwner: true,
            allowUnlockedFallback: false,
            add: (account, askOwner) =>
            {
                calls.Add($"add:{account}:{askOwner}");
                return -25291;
            },
            delete: account => calls.Add($"delete:{account}"),
            out bool locked);
        Assert.False(stored);
        Assert.False(locked);
        Assert.Equal(["add:slot-1:True"], calls);
    }

    [Fact]
    public void KeychainTryReplaceDeletesOnlyOnDuplicateAndFallsBackWhenAllowed()
    {
        var calls = new List<string>();
        bool exists = true;
        bool stored = AppleKeychain.TryReplaceCore(
            "slot-0",
            askOwner: true,
            allowUnlockedFallback: true,
            add: (account, askOwner) =>
            {
                calls.Add($"add:{account}:{askOwner}");
                if (askOwner) return -25291;
                if (exists) return -25299;
                exists = true;
                return 0;
            },
            delete: account =>
            {
                calls.Add($"delete:{account}");
                exists = false;
            },
            out bool locked);
        Assert.True(stored);
        Assert.False(locked);
        Assert.Equal(["add:slot-0:True", "add:slot-0:False", "delete:slot-0", "add:slot-0:False"], calls);
    }
}
