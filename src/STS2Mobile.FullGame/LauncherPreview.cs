using System;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.GamePatcher;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;
using STS2Mobile.Steam.Depot;

namespace STS2Mobile.FullGame;

/// <summary>
/// <c>STS2_SCREEN=&lt;name&gt;</c> opens one launcher screen with made-up content and does nothing else, for a screenshot of it with nobody
/// there. Nothing goes to Steam and no file is touched. Names: start, home, home-mods, mods-empty, mods, workshop, workshop-item,
/// mods-pending, mods-callouts, mods-refused, mods-code, mods-relay, mods-delete, failed, version, version-update, version-stable,
/// version-offline, switch, notprepared, cloud, cloud-modded, cloud-error, backups, backups-empty, backup-restore, account,
/// account-signout, settings, settings-custom, scroll-check, tools, tools-confirm, tools-queued, tools-unavailable, about, download, progress,
/// prepare, choice, delete, credentials, guard, qr, reopen, downloaded, notdownloaded, cloudgot, deleted, and for the cloud screen
/// cloudget, cloudsend, cloudsenddry, cloudsent, cloudnotsent, cloudnothing.
/// </summary>
public static class LauncherPreview
{
    private static readonly LauncherFacts Facts = new(SignedIn: true, AccountName: "player_one", NoGameReason: null, DownloadUnderWay: false, InstalledVersion: "0.115.0",
        InstalledBranch: "Beta", AppVersion: "1.0.0");
    private static readonly BranchBuild BetaNow = new(GameInstaller.BetaBranch, 27301894, GameProfile.Current.Steam!.Manifest);
    private static readonly BranchBuild StableNow = new(GameInstaller.NormalBranch, 23811903, 8653035385353091849);
    private static readonly InstalledBuild Beta = new(GameInstaller.BetaBranch, BetaNow.ManifestId, BetaNow.BuildId, "0.115.0", Tested: true);
    private static readonly InstalledBuild Stable = new(GameInstaller.NormalBranch, StableNow.ManifestId, StableNow.BuildId, "0.103.2", Tested: false,
        [new PatchOutcome("No mouse cursor", false, false, "MegaCrit.Sts2.Core.Nodes.CommonUi.NCursorManager.UpdateCursor is not in this game version."),
         new PatchOutcome("No LAN play", true, true)]);

    // A run finished on this iPhone after the last play on a computer: newer progress here, a newer setting there, and the computer's
    // unfinished run that the finished one replaces.
    private static readonly CloudSaveComparison PreviewComparison = CloudSaveComparison.Compare(
        [
            Save("profile.save", "a", 2026, 10, 30), Save("profile1/saves/progress.save", "phone", 2026, 11, 1), Save("profile1/saves/prefs.save", "phone", 2026, 10, 20),
            Save("profile1/saves/history/1793500000.run", "run", 2026, 11, 1), Save("profile1/saves/history/1793400000.run", "run2", 2026, 10, 31),
        ],
        [
            Save("profile.save", "a", 2026, 10, 30), Save("profile1/saves/progress.save", "cloud", 2026, 10, 30), Save("profile1/saves/prefs.save", "cloud", 2026, 10, 30),
            Save("profile1/saves/current_run.save", "run", 2026, 10, 30), Save("profile2/saves/progress.save", "p2", 2026, 9, 1),
        ]);

    private static SaveFileState Save(string name, string sha1, int year, int month, int day) =>
        new(name, sha1, 100, new System.DateTimeOffset(year, month, day, 21, 30, 0, System.TimeSpan.Zero));

    private static readonly SaveBackupEntry[] PreviewBackups =
    [
        new("20261129T180000Z-manual", new System.DateTime(2026, 11, 29, 18, 0, 0, System.DateTimeKind.Utc), SaveBackupKind.Manual, 42, 2, 155, 520_000, HasModded: true),
        new("20261124T133000Z", new System.DateTime(2026, 11, 24, 13, 30, 0, System.DateTimeKind.Utc), SaveBackupKind.BeforeCloudGet, 42, 2, 153, 512_000, HasModded: true),
        new("20261123T211000Z-steam-cloud", new System.DateTime(2026, 11, 23, 21, 10, 0, System.DateTimeKind.Utc), SaveBackupKind.BeforeCloudSend, 4, 1, 0, 94_200, HasModded: false),
        new("20261120T090000Z-before-beta", new System.DateTime(2026, 11, 20, 9, 0, 0, System.DateTimeKind.Utc), SaveBackupKind.BeforeSwitchToBeta, 39, 2, 148, 488_000, HasModded: false),
        new("20261118T184500Z-before-unlock-all", new System.DateTime(2026, 11, 18, 18, 45, 0, System.DateTimeKind.Utc), SaveBackupKind.BeforeUnlockAll, 36, 2, 142, 460_000, HasModded: false),
    ];

    private static readonly StorageBreakdown PreviewStorage = new(
        GameBytes: 1_310_000_000,
        ModsBytes: 24_500_000,
        SaveBackupsBytes: 2_100_000,
        ShaderCacheBytes: 38_400_000);

    public static void Show(LauncherView view, string name)
    {
        string device = LauncherTheme.DeviceNoun();
        var facts = Facts with { Device = device };
        string noGame = EntryScreen.NoGameText(device);
        GD.Print("Screen preview: ", name);
        switch (name)
        {
            case "start":
                view.Step = SetupStep.SignIn;
                view.ShowEntry(EntryScreen.For(facts with { SignedIn = false, NoGameReason = noGame }));
                break;
            case "home":
                view.ShowEntry(EntryScreen.For(facts));
                break;
            case "home-mods":
                view.ShowEntry(EntryScreen.For(facts with { ModsEnabled = true }));
                break;
            case "mods-empty":
                view.ShowMods([], false, pending: false);
                break;
            case "mods":
                view.ShowMods([new("QuickRestart", "Quick Restart", "Prepared for this launch", HasCode: true),
                    new("ExamplePack", "Example resource pack", "Prepared for this launch")], true, pending: false, fromWorkshop: true);
                break;
            case "workshop":
                view.ShowWorkshop("The most subscribed Slay the Spire 2 mods. Search, or open one to see what it needs.",
                    [new(1, "Quick Restart", $"On this {device}. Restart the current fight from the pause menu.", false),
                     new(2, "Example relic pack", "Adds twelve relics with their own art.", false),
                     new(3, "Old example mod", "Old example mod is stored where this app does not download from.", true)]);
                break;
            case "workshop-item":
                view.ShowWorkshopItem("Example relic pack", "Adds twelve relics with their own art.\n\n2.4 MB, updated 20 November 2026.\n\n"
                    + $"Needs Example library, Quick Restart (on this {device}).", "Download with 1 required mod");
                break;
            case "mods-pending":
                view.ShowMods([new("QuickRestart", "Quick Restart", "Prepared for this launch", HasCode: true, Issues:
                        [new("QuickRestart", ModIssueKind.DisabledDependency, "Needs Example library, which is turned off.")]),
                    new("ExampleLib", "Example library", "Off when the game next starts", On: false, HasCode: true)], true, pending: true, fromWorkshop: true);
                break;
            case "mods-callouts":
                view.ShowMods([new("QuickRestart", "Quick Restart", "Prepared for this launch", HasCode: true)], true, pending: false, fromWorkshop: true,
                    lastStartStopped: "The last start with mods stopped before the main menu while loading Quick Restart.",
                    lastStartRefused: "Refused connections outside Steam and Mega Crit: telemetry.example.",
                    signInNote: ModSignIn.NoPasscodeFor(device));
                break;
            case "mods-refused":
                view.ShowMods([new("QuickRestart", "Quick Restart", "The manifest could not be read. Import its zip again.", true)], true, pending: false,
                    refusal: "Quick Restart's manifest could not be read.", canGoBack: false);
                break;
            case "mods-code":
                view.ShowChoice(ModPackageImport.CodeWarning([("STS2-RitsuLib", ModCodeReach.Network | ModCodeReach.Listens | ModCodeReach.NativeCode
                    | ModCodeReach.OtherApps)]), "Add code mod", "Cancel", canGoBack: true, heading: "Mods");
                break;
            case "mods-relay":
                view.ShowChoice("QuickMatch wants to connect to relay.example for multiplayer matchmaking and voice chat. Only allow relays you trust.",
                    "Allow relay", "Keep relay off", canGoBack: true, heading: "Mods");
                break;
            case "mods-delete":
                view.ShowChoice($"Delete Quick Restart from this {device}? Its imported files will be removed. Your game and saves are kept.",
                    "Delete mod", "Cancel", canGoBack: true, heading: "Mods");
                break;
            case "failed":
                view.ShowEntry(EntryScreen.For(facts, "Steam did not answer in time. Check the connection and press Play again.", failed: true));
                break;
            case "version":
                view.ShowVersion(VersionScreen.For(new VersionFacts(Beta, new BuildsOnSteam(StableNow, BetaNow), Device: device)));
                break;
            case "version-update":
                view.ShowVersion(VersionScreen.For(new VersionFacts(Beta, new BuildsOnSteam(StableNow, BetaNow with { BuildId = 25100000, ManifestId = 1 }), Device: device)));
                break;
            case "version-stable":
                view.ShowVersion(VersionScreen.For(new VersionFacts(Stable, new BuildsOnSteam(StableNow, BetaNow), Device: device)));
                break;
            case "version-offline":
                view.ShowVersion(VersionScreen.For(new VersionFacts(Beta, null, "TimeoutException", device)));
                break;
            case "switch":
                view.Step = SetupStep.Download;
                view.ShowChoice(GameInstallMessages.Confirm(new GameVersionCheck(GameVersionProblem.None, StableNow, null, 4_760_000_000), 1_150_000_000, replacesGame: true, Beta, device: device),
                    "Download", null, canGoBack: true);
                break;
            case "notprepared":
                view.Step = SetupStep.Download;
                view.SetNotice(Notice.Failure("Not prepared", $"Game version 0.103.2 has not been tested with this app, and it cannot be prepared for this {device}: the change "
                    + "\"No LAN play\" does not fit it (Godot.ENetConnection is not in this game version.), and the game cannot run without that change. Nothing was changed.\n"
                    + GameAssemblyPreparation.RefusalNext));
                view.ShowEntry(EntryScreen.For(facts with { NoGameReason = noGame }));
                break;
            case "cloud":
                view.ShowCloudSaves(
                    new LocalSaveSummary(
                        new SaveSetSummary(37, 2, 148, new System.DateTimeOffset(2026, 11, 24, 13, 15, 0, System.TimeSpan.Zero)),
                        new SaveSetSummary(0, 0, 0, null),
                        ModdedMatchesStandard: true, ModdedIsNewer: false),
                    modsEnabled: false, SaveSetKind.Standard, backupCount: 4);
                break;
            case "cloud-modded":
                view.ShowCloudSaves(
                    new LocalSaveSummary(
                        new SaveSetSummary(37, 2, 148, new System.DateTimeOffset(2026, 11, 20, 10, 0, 0, System.TimeSpan.Zero)),
                        new SaveSetSummary(42, 2, 153, new System.DateTimeOffset(2026, 11, 24, 13, 40, 0, System.TimeSpan.Zero)),
                        ModdedMatchesStandard: false, ModdedIsNewer: true),
                    modsEnabled: true, SaveSetKind.Standard, backupCount: 6);
                break;
            case "cloud-error":
                view.SetNotice(Notice.Failure("Saves not downloaded",
                    CloudDiagnostics.Describe(new Steam.Network.NetworkPolicyException(Steam.Network.NetworkPolicyFailure.InvalidDestination,
                        "scheme=https host=steamcloud-eu-new.example.net port=443"), "download", device) + " Your local saves were not changed."));
                view.ShowCloudSaves(
                    new LocalSaveSummary(
                        new SaveSetSummary(37, 2, 148, new System.DateTimeOffset(2026, 11, 24, 13, 15, 0, System.TimeSpan.Zero)),
                        new SaveSetSummary(0, 0, 0, null),
                        ModdedMatchesStandard: true, ModdedIsNewer: false),
                    modsEnabled: false, SaveSetKind.Standard, backupCount: 4);
                break;
            case "backups":
                view.ShowBackups(PreviewBackups);
                break;
            case "backups-empty":
                view.ShowBackups([]);
                break;
            case "backup-restore":
                view.ShowBackupDetail(PreviewBackups[0]);
                break;
            case "account":
                view.ShowAccount("player_one", lockToken: true, tokenLocked: true);
                break;
            case "settings":
                view.ShowSettings(LauncherAppearanceMode.System, PhoneGraphicsSettings.Default, appliedFactor: PhoneGraphicsSettings.Default.ResolutionFactor);
                break;
            case "scroll-check":
                view.ShowSettings(LauncherAppearanceMode.System, PhoneGraphicsSettings.Default, appliedFactor: PhoneGraphicsSettings.Default.ResolutionFactor);
                RunScrollCheckAsync(view).FireAndForget("Launcher scroll check");
                break;
            case "settings-custom":
                view.ShowSettings(
                    LauncherAppearanceMode.Dark,
                    PhoneGraphicsSettings.Default with { Resolution = RenderResolution.Full, LowerIdleFrameRate = true, CoolDownWhenHot = false, PortraitMode = true, PortraitDefault = true, ScreenFit = ScreenFit.FullScreen },
                    appliedFactor: PhoneGraphicsSettings.Default.ResolutionFactor);
                break;
            case "tools":
                view.ShowTools(UnlockAllState.Offered, backupCount: 5, storage: PreviewStorage, canShareLog: true);
                break;
            case "tools-confirm":
                view.ShowChoice(ToolsScreen.QuestionFor(device), ToolsScreen.ConfirmLabel, ToolsScreen.KeepLabel, canGoBack: true, heading: ToolsScreen.Heading);
                break;
            case "tools-queued":
                view.SetNotice(ToolsScreen.Queued("save-backups/20261124T050000Z-before-unlock-all"));
                view.ShowTools(UnlockAllState.Queued, backupCount: 5, storage: PreviewStorage, canShareLog: true);
                break;
            case "tools-unavailable":
                view.ShowTools(UnlockAllState.Unavailable, backupCount: 5, storage: PreviewStorage, canShareLog: true);
                break;
            case "about":
                view.ShowAbout(("1.0.0", "1.0.0"));
                break;
            case "account-signout":
                view.ShowChoice(SignOut.QuestionFor(device), SignOut.ConfirmLabel, SignOut.CancelLabel, canGoBack: true, heading: SignOut.Heading);
                break;
            case "download":
                view.Step = SetupStep.Download;
                view.ShowEntry(EntryScreen.For(facts with { NoGameReason = noGame }));
                break;
            case "progress":
                view.Step = SetupStep.Download;
                view.ShowProgress(GameInstallMessages.Progress(42, 504_000_000, 1_200_000_000), 0.42, canGoBack: true);
                break;
            case "prepare":
                view.Step = SetupStep.Prepare;
                view.ShowProgress($"Converting the game's textures for this {device}: 512 of 1565.\nThis happens once. If you leave this app, it carries on from here when you come back.", 512 / 1565.0);
                break;
            case "choice":
                view.Step = SetupStep.Download;
                view.ShowChoice(GameInstallMessages.ChooseVersion, "Normal version", "Beta version", canGoBack: true);
                break;
            case "delete":
                view.ShowChoice(GameInstallMessages.ConfirmDelete(2_000_000_000, device), "Delete the game", null, canGoBack: true);
                break;
            case "credentials":
                view.Step = SetupStep.SignIn;
                view.ShowCredentials();
                break;
            case "guard":
                view.Step = SetupStep.SignIn;
                view.ShowGuardCode("Enter the Steam Guard code shown in the Steam app.");
                break;
            case "qr":
                view.Step = SetupStep.SignIn;
                using (Image code = LauncherView.RenderChallenge("https://s.team/q/1/0000000000000000000"))
                    view.ShowQr(code, "Scan this code with the Steam app on another device and approve the sign-in.");
                break;
            case "reopen":
                view.Step = SetupStep.Reopen;
                view.ShowReopen("The game is ready.\nClose the app and open it again from the Home Screen, and the game starts.");
                break;
            case "downloaded":
                view.Step = SetupStep.Prepare;
                view.SetNotice(GameInstallMessages.Downloaded(new GameVersionCheck(GameVersionProblem.None, StableNow, null), "0.103.2", 1_150_000_000, backup: "save-backups", device: device));
                view.ShowProgress($"Patching the game's code for this {device}.", -1);
                break;
            case "notdownloaded":
                view.Step = SetupStep.Download;
                view.SetNotice(GameInstallMessages.NotDownloaded(GameInstallMessages.Failure(new System.Net.Http.HttpRequestException("preview"), device)));
                view.ShowEntry(EntryScreen.For(facts with { NoGameReason = noGame, DownloadUnderWay = true }));
                break;
            case "cloudgot":
                view.SetNotice(Notice.Success("Saves downloaded", "Downloaded 37 files from Steam Cloud. Previous saves were backed up."));
                view.ShowEntry(EntryScreen.For(facts));
                break;
            case "cloudget":
                view.ShowCloudChoice(PreviewComparison, "Steam Cloud holds 3 profiles and 251 finished runs (last played 2026-10-30 21:14).\n"
                    + $"Download 37 files to this {device}? Your current saves are copied to a backup first.",
                    "Download my Steam Cloud saves", $"Keep the saves on this {device}");
                break;
            case "cloudsend":
                view.ShowCloudChoice(PreviewComparison, CloudSaveSendFlow.Question(PreviewComparison, dryRun: false), CloudSaveSendFlow.ConfirmLabel, CloudSaveSendFlow.DeclineLabel);
                break;
            case "cloudsenddry":
                view.ShowCloudChoice(PreviewComparison, CloudSaveSendFlow.Question(PreviewComparison, dryRun: true), CloudSaveSendFlow.ConfirmLabel, CloudSaveSendFlow.DeclineLabel);
                break;
            case "cloudsent":
                view.SetNotice(CloudSaveSendFlow.SentNotice(new Steam.Cloud.CloudSendResult(4, 0, 1), backedUp: 3));
                view.ShowEntry(EntryScreen.For(facts));
                break;
            case "cloudnotsent":
                view.SetNotice(CloudSaveSendFlow.StoppedNotice(new Steam.Cloud.CloudSendResult(2, 0, 0), 4, 1, new System.Net.Http.HttpRequestException("preview"), backedUp: 3));
                view.ShowEntry(EntryScreen.For(facts));
                break;
            case "cloudnothing":
                view.SetNotice(CloudSaveSendFlow.NothingToSendNotice(PreviewComparison with { ToSend = [], ToRemove = [] }));
                view.ShowEntry(EntryScreen.For(facts));
                break;
            case "deleted":
                view.Step = SetupStep.Download;
                view.SetNotice(GameInstallMessages.DeletedNoticeFor(device));
                view.ShowEntry(EntryScreen.For(facts with { NoGameReason = noGame }));
                break;
            default:
                view.ShowFatal("No preview called " + name + ".");
                break;
        }
    }

    private static async Task RunScrollCheckAsync(LauncherView view)
    {
        SceneTree? tree = view.PageContent.GetTree();
        if (tree == null) return;
        int presses = 0;
        view.HapticsToggled += () => presses++;
        view.AppearanceSelected += _ => presses++;
        view.StartInPortraitSelected += _ => presses++;
        view.ScreenFitSelected += _ => presses++;
        view.BatteryPresetSelected += _ => presses++;
        view.RenderResolutionSelected += _ => presses++;
        view.LowerIdleFrameRateToggled += () => presses++;
        view.CoolDownWhenHotToggled += () => presses++;

        for (int i = 0; i < 6; i++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

        int stopControls = CountStopControls(view.PageContent);
        Button? target = FindButtonByText(view.PageContent, SettingsScreen.HapticsButton);
        int before = view.ScrollPosition;
        if (target == null)
        {
            GD.Print($"Launcher scroll check: stopControls={stopControls} before={before} after={before} presses={presses} status=FAIL (button not found)");
            return;
        }

        Transform2D toWindow = tree.Root.GetFinalTransform();
        Rect2 rect = target.GetGlobalRect();
        Vector2 startCanvas = rect.Position + rect.Size * 0.5f;
        Vector2 endCanvas = startCanvas + new Vector2(0f, -320f);

        Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = toWindow * startCanvas });
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        Vector2 prev = startCanvas;
        const int steps = 12;
        for (int s = 1; s <= steps; s++)
        {
            Vector2 next = startCanvas.Lerp(endCanvas, (float)s / steps);
            Vector2 winNext = toWindow * next;
            Vector2 winPrev = toWindow * prev;
            Input.ParseInputEvent(new InputEventScreenDrag { Index = 0, Position = winNext, Relative = winNext - winPrev });
            prev = next;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = toWindow * endCanvas });
        for (int i = 0; i < 6; i++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

        int after = view.ScrollPosition;
        string status = stopControls == 0 && after > before + 80 && presses == 0 ? "PASS" : "FAIL";
        GD.Print($"Launcher scroll check: stopControls={stopControls} before={before} after={after} presses={presses} status={status}");
    }

    private static int CountStopControls(Node root)
    {
        int count = 0;
        foreach (Node child in root.GetChildren())
        {
            if (child is Control ctrl && ctrl.Visible && ctrl.MouseFilter == Control.MouseFilterEnum.Stop)
                count++;
            count += CountStopControls(child);
        }
        return count;
    }

    private static Button? FindButtonByText(Node root, string text)
    {
        if (root is Button b && b.Visible && b.Text == text) return b;
        foreach (Node child in root.GetChildren())
            if (FindButtonByText(child, text) is { } found) return found;
        return null;
    }
}
