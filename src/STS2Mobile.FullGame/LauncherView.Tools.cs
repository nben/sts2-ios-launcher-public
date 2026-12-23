using System;
using System.Collections.Generic;
using Godot;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Tools screen (Unlock all, storage breakdown and shader cache reset, Save backups shortcut, and
/// Share game log) and About screen (app identity, privacy summary, links to the Steam Store and to the app's releases on
/// GitHub, each opened after the player confirms, and third-party license table).
/// </summary>
public sealed partial class LauncherView
{
    private VBoxContainer _toolsSection = null!;
    private VBoxContainer _aboutSection = null!;
    private Button _unlockAll = null!;
    private Button _cancelUnlockAll = null!;

    public event Action? ToolsRequested;
    public event Action? UnlockAllRequested;
    public event Action? UnlockAllCancelRequested;
    public event Action? ClearShaderCacheRequested;
    public event Action? AboutRequested;
    public event Action? StorePageRequested;
    public event Action? ReleasesPageRequested;

    private Control[] CreateToolsControls(VBoxContainer page, VBoxContainer actions)
    {
        _toolsSection = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _toolsSection.AddThemeConstantOverride("separation", 28);
        page.AddChild(_toolsSection);

        _aboutSection = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _aboutSection.AddThemeConstantOverride("separation", 28);
        page.AddChild(_aboutSection);

        _unlockAll = MakePrimaryAction(ToolsScreen.UnlockLabel, () => UnlockAllRequested?.Invoke());
        _cancelUnlockAll = MakeSecondaryAction(ToolsScreen.CancelQueuedLabel, () => UnlockAllCancelRequested?.Invoke());
        foreach (Button button in new[] { _unlockAll, _cancelUnlockAll })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            actions.AddChild(button);
            actions.MoveChild(button, _deleteGame.GetIndex());
        }
        return [_toolsSection, _aboutSection, _unlockAll, _cancelUnlockAll];
    }

    public void ShowTools(UnlockAllState state, int backupCount = 0, StorageBreakdown? storage = null, bool canShareLog = false)
    {
        _dynamicButtons.Clear();
        ClearChildren(_toolsSection);

        var unlockAllCard = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        unlockAllCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 34, padY: 30));
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 16);

        var header = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        header.AddThemeConstantOverride("separation", 12);
        var title = LauncherTheme.Text("Unlock all", LauncherTheme.BodyStrong, LauncherTheme.CardTitleSize, LauncherTheme.Ink);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        var (pillText, pillFill, pillFg) = state switch
        {
            UnlockAllState.Queued => ("Queued", LauncherTheme.AccentFill, LauncherTheme.Accent),
            UnlockAllState.Unavailable => ("Unavailable", LauncherTheme.SurfaceElevated, LauncherTheme.InkTertiary),
            _ => ("Ready", LauncherTheme.SuccessFill, LauncherTheme.SuccessText),
        };
        header.AddChild(LauncherControls.Pill(pillText, pillFill, pillFg));
        box.AddChild(header);

        string device = LauncherTheme.DeviceNoun();
        string statusText = ToolsScreen.Status(state, device);
        var body = LauncherTheme.Text(statusText, LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddThemeConstantOverride("line_spacing", 8);
        box.AddChild(body);
        unlockAllCard.AddChild(box);
        _toolsSection.AddChild(unlockAllCard);

        var used = storage ?? new StorageBreakdown(0, 0, 0, 0);
        var storageGroup = LauncherControls.Section("Storage", out var storageRows,
            "After the shader cache is cleared, the app prepares effects again when it is reopened. The game is not downloaded again.");
        (string Label, long Bytes)[] breakdown =
        [
            ("Game files", used.GameBytes),
            ("Mods", used.ModsBytes),
            ("Save backups", used.SaveBackupsBytes),
            ("Shader cache", used.ShaderCacheBytes),
        ];
        for (int i = 0; i < breakdown.Length; i++)
        {
            if (i > 0) storageRows.AddChild(LauncherControls.InsetDivider(32));
            storageRows.AddChild(StorageMetricRow(breakdown[i].Label, AppStorage.FormatBytes(breakdown[i].Bytes)));
        }
        storageRows.AddChild(LauncherControls.InsetDivider(32));
        var clearCacheRow = LauncherControls.MakeGroupedRow(
            ToolsScreen.ClearShaderCacheLabel,
            ToolsScreen.ClearShaderCacheLabel,
            "Prepares effects again at the next start, with no new download",
            used.ShaderCacheBytes > 0 ? AppStorage.FormatBytes(used.ShaderCacheBytes) : "Empty",
            used.ShaderCacheBytes > 0 ? LauncherTheme.InkSecondary : LauncherTheme.InkTertiary,
            LauncherIconKind.Refresh, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
            disclosure: false, destructive: false,
            () => ClearShaderCacheRequested?.Invoke(), out var clearCacheBtn);
        storageRows.AddChild(clearCacheRow);
        _dynamicButtons.Add(clearCacheBtn);
        _toolsSection.AddChild(storageGroup);

        var recovery = LauncherControls.Section("Recovery", out var recRows);
        var backupsRow = LauncherControls.MakeGroupedRow(
            BackupsButtonLabel,
            "Save backups",
            "Back up, export, import, and restore local saves",
            backupCount == 0 ? "None" : $"{backupCount} saved",
            backupCount > 0 ? LauncherTheme.InkSecondary : LauncherTheme.InkTertiary,
            LauncherIconKind.Backup, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => BackupsRequested?.Invoke(BackupsOrigin.Tools), out var backupsBtn);
        recRows.AddChild(backupsRow);
        _dynamicButtons.Add(backupsBtn);
        _toolsSection.AddChild(recovery);

        var diagnostics = LauncherControls.Section("Diagnostics", out var diagRows);
        if (canShareLog)
        {
            var logRow = LauncherControls.MakeGroupedRow(
                ToolsScreen.ShareGameLogLabel,
                ToolsScreen.ShareGameLogLabel,
                "Last game launch's log (with watch.log if present). Includes your Steam account number.",
                null, null,
                LauncherIconKind.Tools, LauncherTheme.Accent, LauncherTheme.OnAccent,
                disclosure: false, destructive: false,
                () => GameLogShareRequested?.Invoke(), out var logBtn);
            diagRows.AddChild(logRow);
            _dynamicButtons.Add(logBtn);
        }
        else
        {
            diagRows.AddChild(StorageMetricRow(ToolsScreen.ShareGameLogLabel, "No log yet"));
        }
        _toolsSection.AddChild(diagnostics);

        var visible = new List<Control> { _toolsSection };
        if (state == UnlockAllState.Offered) visible.Add(_unlockAll);
        if (state == UnlockAllState.Queued) visible.Add(_cancelUnlockAll);
        visible.Add(_back);
        Show(null, "", form: false, navTitle: ToolsScreen.Heading, visible: visible.ToArray(), logOverride: statusText);
        _lastDynamicRebuild = () => ShowTools(state, backupCount, storage, canShareLog);
    }

    private static Control StorageMetricRow(string label, string value)
    {
        var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pad.AddThemeConstantOverride("margin_left", 32);
        pad.AddThemeConstantOverride("margin_right", 32);
        pad.AddThemeConstantOverride("margin_top", 20);
        pad.AddThemeConstantOverride("margin_bottom", 20);
        var line = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 20);
        var nameLbl = LauncherTheme.Text(label, LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.Ink);
        nameLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        line.AddChild(nameLbl);
        var valLbl = LauncherTheme.Text(value, LauncherTheme.Figures, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        valLbl.HorizontalAlignment = HorizontalAlignment.Right;
        valLbl.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        line.AddChild(valLbl);
        pad.AddChild(line);
        return pad;
    }

    public void ShowAbout((string Version, string Build)? version)
    {
        _dynamicButtons.Clear();
        ClearChildren(_aboutSection);

        var appCard = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        appCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 34, padY: 30));
        var idBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        idBox.AddThemeConstantOverride("separation", 14);
        var top = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        top.AddThemeConstantOverride("separation", 14);
        var appTitle = LauncherTheme.Text(AppName, LauncherTheme.Heading, 64, LauncherTheme.Ink);
        appTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        top.AddChild(appTitle);
        if (version is { } known)
            top.AddChild(LauncherControls.Pill(known.Build == known.Version ? $"v{known.Version}" : $"v{known.Version} ({known.Build})",
                LauncherTheme.SurfaceElevated, LauncherTheme.InkSecondary));
        idBox.AddChild(top);
        var fanNote = LauncherTheme.Text(
            "An unofficial fan project, not made or endorsed by Mega Crit. This app holds none of the game: it downloads Slay the Spire 2 from Steam after you sign in with an account that owns it.",
            LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        fanNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        fanNote.AddThemeConstantOverride("line_spacing", 8);
        idBox.AddChild(fanNote);
        appCard.AddChild(idBox);
        _aboutSection.AddChild(appCard);

        var privacy = LauncherControls.Section("Privacy & network", out var privRows);
        var privPad = new MarginContainer();
        privPad.AddThemeConstantOverride("margin_left", 32);
        privPad.AddThemeConstantOverride("margin_right", 32);
        privPad.AddThemeConstantOverride("margin_top", 24);
        privPad.AddThemeConstantOverride("margin_bottom", 24);
        var privText = LauncherTheme.Text(
            AboutScreen.Privacy(LauncherTheme.DeviceNoun()),
            LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        privText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        privText.AddThemeConstantOverride("line_spacing", 8);
        privPad.AddChild(privText);
        privRows.AddChild(privPad);
        _aboutSection.AddChild(privacy);

        var links = LauncherControls.Section("Links", out var linkRows);
        var storeRow = LauncherControls.MakeGroupedRow(
            AboutScreen.StoreLabel,
            AboutScreen.StoreLabel,
            "Opens store.steampowered.com in your browser after you confirm",
            null, null,
            LauncherIconKind.ExternalLink, LauncherTheme.Accent, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => StorePageRequested?.Invoke(), out var storeBtn);
        linkRows.AddChild(storeRow);
        _dynamicButtons.Add(storeBtn);
        linkRows.AddChild(LauncherControls.InsetDivider(134));
        var releasesRow = LauncherControls.MakeGroupedRow(
            AboutScreen.ReleasesLabel,
            AboutScreen.ReleasesLabel,
            "Newer versions and what changed. Opens github.com in your browser after you confirm",
            null, null,
            LauncherIconKind.ExternalLink, LauncherTheme.Accent, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => ReleasesPageRequested?.Invoke(), out var releasesBtn);
        linkRows.AddChild(releasesRow);
        _dynamicButtons.Add(releasesBtn);
        _aboutSection.AddChild(links);

        var licenses = LauncherControls.Section(AboutScreen.NoticesHeading, out var licRows, AboutScreen.NoticesFooter);
        for (int i = 0; i < AboutScreen.Notices.Count; i++)
        {
            if (i > 0) licRows.AddChild(LauncherControls.InsetDivider(32));
            var (component, license) = AboutScreen.Notices[i];
            var pad = new MarginContainer();
            pad.AddThemeConstantOverride("margin_left", 32);
            pad.AddThemeConstantOverride("margin_right", 32);
            pad.AddThemeConstantOverride("margin_top", 18);
            pad.AddThemeConstantOverride("margin_bottom", 18);
            var line = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            line.AddThemeConstantOverride("separation", 20);
            var compLbl = LauncherTheme.Text(component, LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.Ink);
            compLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            compLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            line.AddChild(compLbl);
            var termLbl = LauncherTheme.Text(license, LauncherTheme.Figures, LauncherTheme.CaptionSize, LauncherTheme.InkSecondary);
            termLbl.HorizontalAlignment = HorizontalAlignment.Right;
            termLbl.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(termLbl);
            pad.AddChild(line);
            licRows.AddChild(pad);
        }
        _aboutSection.AddChild(licenses);

        Show(null, "", form: false, navTitle: AboutScreen.Heading, visible: [_aboutSection, _back], logOverride: AboutScreen.Status(version, LauncherTheme.DeviceNoun()));
        _lastDynamicRebuild = () => ShowAbout(version);
    }
}
