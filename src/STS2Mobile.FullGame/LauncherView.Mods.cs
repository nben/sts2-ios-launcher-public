using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Mods screen: the mods switch, the pending-changes notice, a card per mod with its switch, type and dependency fix,
/// the Workshop actions as rows in "Get mods", and Apply changes and Import from Files in the dock.
/// </summary>
public sealed partial class LauncherView
{
    private VBoxContainer _modsSection = null!;
    private Button _modImport = null!;
    private Button _modApply = null!;

    public event Action? ModsRequested;
    public event Action? ModImportRequested;
    public event Action? ModChangesApplyRequested;
    public event Action<string>? ModDeleteRequested;
    public event Action<string>? ModSwitchRequested;
    public event Action<string>? ModDependenciesRequested;
    public event Action? GameLogShareRequested;

    private Control[] CreateModControls(VBoxContainer page, VBoxContainer actions)
    {
        _modsSection = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _modsSection.AddThemeConstantOverride("separation", 28);
        page.AddChild(_modsSection);

        _modApply = MakePrimaryAction("Apply changes", () => ModChangesApplyRequested?.Invoke());
        _modImport = MakePrimaryAction("Import from Files", () => ModImportRequested?.Invoke());
        actions.AddChild(_modApply);
        actions.AddChild(_modImport);
        return [_modsSection, _modApply, _modImport];
    }

    /// <param name="reopenToApply">Play cannot prepare the pending changes, so Apply changes closes the app for them.</param>
    /// <param name="lastStartStopped">Why the last start with mods did not reach the main menu, when it did not.</param>
    /// <param name="lastStartRefused">Connections the app refused at the last start that no mod is named for.</param>
    /// <param name="canShareLog">The game's log from the launch before can be shared.</param>
    /// <param name="signInNote">What a code mod can do with the Steam sign-in on this device, when that needs saying.</param>
    /// <param name="preserveScroll">Scroll offset to keep across in-place toggle or dependency rebuilds.</param>
    public void ShowMods(IReadOnlyList<ModLibraryItem> mods, bool enabled, bool pending, bool reopenToApply = false, string? refusal = null, bool canGoBack = true, bool fromWorkshop = false,
        string? lastStartStopped = null, string? lastStartRefused = null, bool canShareLog = false, string? signInNote = null, int? preserveScroll = null)
    {
        _dynamicButtons.Clear();
        ClearChildren(_modsSection);

        var modLoaderGroup = LauncherControls.Section("Mod loader", out var modLoaderRows,
            enabled
                ? "Mods are enabled. With mods on, the game plays from a separate modded saves folder."
                : "Mods are disabled. Your imported mods stay saved here for later.");
        var modLoaderToggle = LauncherControls.MakeToggleRow(
            enabled ? "Turn mods off" : "Turn mods on",
            "Enable mods",
            enabled ? "Active on launch" : "Start unmodded",
            enabled,
            LauncherIconKind.Mods,
            enabled ? LauncherTheme.Success : LauncherTheme.NeutralWell,
            LauncherTheme.OnAccent,
            () => ModsToggleRequested?.Invoke(), out var masterBtn);
        modLoaderRows.AddChild(modLoaderToggle);
        _dynamicButtons.Add(masterBtn);
        _modsSection.AddChild(modLoaderGroup);

        if (refusal != null)
        {
            _modsSection.AddChild(LauncherControls.MakeCalloutCard(
                "Mods could not be prepared",
                refusal + "\nTurn off or delete the affected mod, or disable mods above to play.",
                LauncherIconKind.Error, LauncherTheme.DestructiveFill, LauncherTheme.DestructiveText));
        }
        else if (pending)
        {
            _modsSection.AddChild(LauncherControls.MakeCalloutCard(
                "Changes pending",
                reopenToApply
                    ? "Changes are saved. Apply changes below asks you to close the app; they take effect when you open it again."
                    : "Changes are saved. They take effect when you press Play.",
                LauncherIconKind.Refresh, LauncherTheme.AccentFill, LauncherTheme.Accent));
        }

        if (lastStartStopped != null)
        {
            _modsSection.AddChild(LauncherControls.MakeCalloutCard(
                "Last start stopped early", lastStartStopped,
                LauncherIconKind.Error, LauncherTheme.DestructiveFill, LauncherTheme.DestructiveText));
        }

        if (lastStartRefused != null)
        {
            _modsSection.AddChild(LauncherControls.MakeCalloutCard(
                "Blocked network connections", lastStartRefused,
                LauncherIconKind.Warning, LauncherTheme.AccentFill, LauncherTheme.Accent));
        }

        if (signInNote != null)
        {
            _modsSection.AddChild(LauncherControls.MakeCalloutCard(
                "Steam sign-in unlocked", signInNote,
                LauncherIconKind.Warning, LauncherTheme.DestructiveFill, LauncherTheme.DestructiveText));
        }

        // Keep Get mods above the installed list so Browse Steam Workshop and Check Workshop updates stay reachable without scrolling past every mod.
        var sourcesGroup = LauncherControls.Section("Get mods", out var sourceRows);
        var workshopRow = LauncherControls.MakeGroupedRow(
            "Browse Steam Workshop",
            "Browse Steam Workshop",
            "Search, subscriptions, and direct installs",
            null, null,
            LauncherIconKind.Workshop, LauncherTheme.Accent, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => WorkshopRequested?.Invoke(), out var workshopBtn);
        sourceRows.AddChild(workshopRow);
        _dynamicButtons.Add(workshopBtn);

        if (fromWorkshop)
        {
            sourceRows.AddChild(LauncherControls.InsetDivider(134));
            var updatesRow = LauncherControls.MakeGroupedRow(
                "Check Workshop updates",
                "Check Workshop updates",
                "Check installed Workshop mods for updates",
                null, null,
                LauncherIconKind.Refresh, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
                disclosure: true, destructive: false,
                () => WorkshopUpdatesRequested?.Invoke(), out var updatesBtn);
            sourceRows.AddChild(updatesRow);
            _dynamicButtons.Add(updatesBtn);
        }
        _modsSection.AddChild(sourcesGroup);

        if (mods.Count == 0)
        {
            var emptyCard = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
            emptyCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 34, padY: 32));
            var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 10);
            col.AddChild(LauncherTheme.Text("No mods installed", LauncherTheme.BodyStrong, LauncherTheme.RowTitleSize, LauncherTheme.Ink));
            var hint = LauncherTheme.Text("Import a mod .zip from Files below, or browse the Steam Workshop above.", LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(hint);
            emptyCard.AddChild(col);
            _modsSection.AddChild(emptyCard);
        }
        else
        {
            var listGroup = LauncherControls.Section($"Installed mods ({mods.Count})", out var listRows);
            for (int i = 0; i < mods.Count; i++)
            {
                if (i > 0) listRows.AddChild(LauncherControls.InsetDivider(32));
                listRows.AddChild(ModCardRow(mods[i]));
            }
            _modsSection.AddChild(listGroup);
        }

        if (canShareLog)
        {
            var problemsGroup = LauncherControls.Section("Mod problems", out var problemRows);
            var logRow = LauncherControls.MakeGroupedRow(
                ToolsScreen.ShareGameLogLabel,
                ToolsScreen.ShareGameLogLabel,
                "The log from the last game launch (plus watch.log if present), which a mod's author asks for first. It shows your Steam account number.",
                null, null,
                LauncherIconKind.Tools, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
                disclosure: false, destructive: false,
                () => GameLogShareRequested?.Invoke(), out var logBtn);
            problemRows.AddChild(logRow);
            _dynamicButtons.Add(logBtn);
            _modsSection.AddChild(problemsGroup);
        }

        _modImport.ThemeTypeVariation = pending && reopenToApply ? "Button" : LauncherTheme.PrimaryButton;
        var visible = new List<Control> { _modsSection, _modImport };
        if (pending && reopenToApply) visible.Insert(1, _modApply);
        if (canGoBack) visible.Add(_back);

        string status = refusal != null ? "Mods could not be prepared."
            : pending ? (reopenToApply ? "Mod changes pending reopen." : "Mod changes apply at Play.")
            : mods.Count == 0 ? "No mods imported."
            : enabled ? "Mods are on." : "Mods are off.";
        if (!_refreshingTheme)
        {
            GD.Print("Mods list: ", string.Join("; ", mods.Select(mod => mod.Id + " = " + mod.Status + string.Concat(mod.Issues.Select(issue => " [" + issue.Text + "]"))
                + (mod.OffInGame ? " [" + OffInGameText + "]" : "") + (mod.LastStart is { } last ? " {" + last.Text + "}" : ""))));
            if (lastStartStopped != null) GD.Print("Mods last start: ", lastStartStopped);
            if (lastStartRefused != null) GD.Print("Mods last start: ", lastStartRefused);
            if (signInNote != null) GD.Print("Mods sign-in: ", signInNote);
        }
        Show(null, "", form: false, navTitle: "Mods", visible: visible.ToArray(), logOverride: status, preserveScroll: preserveScroll);
        _lastDynamicRebuild = () => ShowMods(mods, enabled, pending, reopenToApply, refusal, canGoBack, fromWorkshop, lastStartStopped, lastStartRefused, canShareLog, signInNote);
    }

    private const string OffInGameText = "Off in the game's Settings > Mods, so the game skips it. Turn it on there to load it.";

    private Control ModCardRow(ModLibraryItem mod)
    {
        var wrap = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        wrap.AddThemeConstantOverride("margin_left", 32);
        wrap.AddThemeConstantOverride("margin_right", 32);
        wrap.AddThemeConstantOverride("margin_top", 24);
        wrap.AddThemeConstantOverride("margin_bottom", 24);

        var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 16);

        string id = mod.Id;
        var topRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        topRow.AddThemeConstantOverride("separation", 18);

        var titleCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        titleCol.AddThemeConstantOverride("separation", 6);

        var nameRow = new HFlowContainer();
        nameRow.AddThemeConstantOverride("h_separation", 12);
        nameRow.AddThemeConstantOverride("v_separation", 8);
        var name = LauncherTheme.Text(mod.Name, LauncherTheme.BodyStrong, LauncherTheme.RowTitleSize, LauncherTheme.Ink);
        nameRow.AddChild(name);
        nameRow.AddChild(LauncherControls.Pill(mod.HasCode ? "Code" : "Pack",
            mod.HasCode ? LauncherTheme.AccentFill : LauncherTheme.SurfaceElevated,
            mod.HasCode ? LauncherTheme.Accent : LauncherTheme.InkSecondary));
        titleCol.AddChild(nameRow);

        var st = LauncherTheme.Text(mod.Status, LauncherTheme.Body, LauncherTheme.CaptionSize, mod.Refused ? LauncherTheme.DestructiveText : LauncherTheme.InkSecondary);
        st.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        titleCol.AddChild(st);
        topRow.AddChild(titleCol);

        if (!mod.Refused)
        {
            var toggleBtn = new Button
            {
                Text = (mod.On ? "Turn off " : "Turn on ") + id,
                ThemeTypeVariation = LauncherTheme.RowButton,
                CustomMinimumSize = new Vector2(144, LauncherTheme.MinTouchTarget),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Pass,
                FocusMode = Control.FocusModeEnum.None,
            };
            toggleBtn.Pressed += () =>
            {
                DeviceHaptics.Selection();
                ModSwitchRequested?.Invoke(id);
            };
            var sw = LauncherControls.MakeSwitchVisual(mod.On);
            sw.AnchorLeft = 0.5f; sw.AnchorRight = 0.5f; sw.AnchorTop = 0.5f; sw.AnchorBottom = 0.5f;
            sw.OffsetLeft = -64; sw.OffsetRight = 64; sw.OffsetTop = -38; sw.OffsetBottom = 38;
            toggleBtn.AddChild(sw);
            topRow.AddChild(toggleBtn);
            _dynamicButtons.Add(toggleBtn);
        }
        col.AddChild(topRow);

        if (mod.OffInGame)
        {
            var offLbl = LauncherTheme.Text(OffInGameText, LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.DestructiveText);
            offLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(offLbl);
        }

        if (mod.LastStart is { } lastStart)
        {
            var lastLbl = LauncherTheme.Text(lastStart.Text, LauncherTheme.Body, LauncherTheme.CaptionSize, lastStart.Problem ? LauncherTheme.DestructiveText : LauncherTheme.InkSecondary);
            lastLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(lastLbl);
        }

        foreach (var issue in mod.Issues)
        {
            var issueLbl = LauncherTheme.Text(issue.Text, LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.DestructiveText);
            issueLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(issueLbl);
        }

        // The button shows the mod's display name, while its Text stays the id that STS2_AUTO_TAP presses.
        bool hasDependencyFix = mod.Issues.Any(issue => issue.Kind == ModIssueKind.DisabledDependency);
        if (hasDependencyFix)
        {
            var fixControl = LauncherControls.MakeActionPillButton(
                "Turn on what " + id + " needs",
                "Turn on what " + mod.Name + " needs",
                LauncherTheme.AccentFill,
                LauncherTheme.Accent,
                LauncherIconKind.Check,
                expandFill: true,
                warningHaptic: false,
                () => ModDependenciesRequested?.Invoke(id),
                out var fixBtn);
            col.AddChild(fixControl);
            _dynamicButtons.Add(fixBtn);
            col.AddChild(LauncherControls.InsetDivider(0));
        }

        var deleteRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.End };
        var delControl = LauncherControls.MakeActionPillButton(
            "Delete " + id,
            "Delete " + mod.Name,
            LauncherTheme.DestructiveFill,
            LauncherTheme.DestructiveText,
            LauncherIconKind.Trash,
            expandFill: false,
            warningHaptic: true,
            () => ModDeleteRequested?.Invoke(id),
            out var delBtn);
        deleteRow.AddChild(delControl);
        _dynamicButtons.Add(delBtn);
        col.AddChild(deleteRow);

        wrap.AddChild(col);
        return wrap;
    }
}
