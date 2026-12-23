using System;
using System.Collections.Generic;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Cloud saves screen: local save summary, standard/modded save selector, Get and Send actions,
/// Save backups link, and side-by-side comparison card.
/// </summary>
public sealed partial class LauncherView
{
    public const string CloudSendLabel = "Send to Steam Cloud";
    private VBoxContainer _cloudSection = null!;
    private PanelContainer _cloudTable = null!;
    private VBoxContainer _cloudTableRows = null!;
    private Label _cloudSame = null!;

    public event Action? CloudSendRequested;
    public event Action<SaveSetKind>? CloudSaveSetChanged;

    private Control[] CreateCloudControls(VBoxContainer page)
    {
        _cloudSection = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cloudSection.AddThemeConstantOverride("separation", 28);
        page.AddChild(_cloudSection);

        _cloudTable = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _cloudTable.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 32, padY: 28));
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 18);
        _cloudTableRows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _cloudTableRows.AddThemeConstantOverride("separation", 0);
        box.AddChild(_cloudTableRows);
        _cloudSame = LauncherTheme.Text("", LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        _cloudSame.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_cloudSame);
        _cloudTable.AddChild(box);
        page.AddChild(_cloudTable);
        return [_cloudSection, _cloudTable];
    }

    public void ShowCloudSaves() => ShowCloudSaves(null, modsEnabled: false, SaveSetKind.Standard, backupCount: null);

    public void ShowCloudSaves(LocalSaveSummary? summary, bool modsEnabled, SaveSetKind selectedSet, int? backupCount)
    {
        _dynamicButtons.Clear();
        ClearChildren(_cloudSection);

        string device = LauncherTheme.DeviceNoun();
        bool showModdedPicker = modsEnabled || summary?.Modded.Files > 0;
        var active = selectedSet == SaveSetKind.Modded ? summary?.Modded : summary?.Standard;

        var localCard = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        localCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 32, padY: 28));
        var localBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        localBox.AddThemeConstantOverride("separation", 20);

        var headerRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        headerRow.AddThemeConstantOverride("separation", 14);
        var onDevice = LauncherTheme.Text($"Send from this {device}", LauncherTheme.BodyStrong, LauncherTheme.RowTitleSize, LauncherTheme.Ink);
        onDevice.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        headerRow.AddChild(onDevice);
        if (!showModdedPicker)
        {
            headerRow.AddChild(LauncherControls.Pill("Standard saves", LauncherTheme.SurfaceElevated, LauncherTheme.InkSecondary));
        }
        localBox.AddChild(headerRow);

        if (showModdedPicker)
        {
            void SelectSet(bool isModded)
            {
                SaveSetKind set = isModded ? SaveSetKind.Modded : SaveSetKind.Standard;
                if (set == selectedSet) return;
                CloudSaveSetChanged?.Invoke(set);
                SetNotice(null);
                ShowCloudSaves(summary, modsEnabled, set, backupCount);
            }

            var picker = LauncherControls.MakeSegmented("Standard saves", "Modded saves", selectedSet == SaveSetKind.Modded,
                SelectSet, out var stdBtn, out var modBtn);
            localBox.AddChild(picker);
            _dynamicButtons.Add(stdBtn);
            _dynamicButtons.Add(modBtn);
        }

        if (summary is { ModdedIsNewer: true } && selectedSet == SaveSetKind.Standard)
        {
            var latest = LauncherTheme.Text($"Modded saves are newer ({When(summary.Modded.LastChanged)}). Choose Modded saves to send that progress.",
                LauncherTheme.BodyStrong, LauncherTheme.SmallSize, LauncherTheme.Ink);
            latest.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            localBox.AddChild(latest);
        }

        if (active == null || active.Files == 0)
        {
            var message = LauncherTheme.Text(
                active == null
                    ? "Couldn't check local saves. Reopen Cloud saves to try again."
                    : $"No {selectedSet} saves on this {device} yet.",
                LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
            message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            localBox.AddChild(message);
        }
        else
        {
            var stats = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            stats.AddThemeConstantOverride("separation", 20);
            stats.AddChild(StatCell("Profiles", active.Profiles.ToString()));
            stats.AddChild(StatCell("Finished runs", active.FinishedRuns.ToString()));
            stats.AddChild(StatCell("Files", active.Files.ToString()));
            localBox.AddChild(stats);

            var changed = LauncherTheme.Text("Last played: " + When(active.LastChanged), LauncherTheme.Figures, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
            localBox.AddChild(changed);
        }
        localCard.AddChild(localBox);
        _cloudSection.AddChild(localCard);

        if (selectedSet == SaveSetKind.Modded)
        {
            _cloudSection.AddChild(LauncherControls.FooterNote(
                "Send uses your Modded profiles and leaves out mod settings."));
        }

        string footer = "Nothing syncs on its own. Replaced saves are backed up first."
            + (CloudSaveSendFlow.DryRun ? "\n" + CloudSaveSendFlow.DryRunLine : "");
        var syncGroup = LauncherControls.Section("Steam Cloud sync", out var syncRows, footer);
        var getRow = LauncherControls.MakeGroupedRow(
            "Get from Steam Cloud",
            "Get from Steam Cloud",
            "Updates both Standard and Modded profiles, even if Standard already matches",
            null, null,
            LauncherIconKind.CloudDownload, LauncherTheme.Accent, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => CloudGetRequested?.Invoke(), out var getBtn);
        var sendRow = LauncherControls.MakeGroupedRow(
            CloudSendLabel,
            CloudSendLabel,
            selectedSet == SaveSetKind.Modded ? "Uploads Modded profiles to the main save slots" : "Uploads Standard saves",
            null, null,
            LauncherIconKind.CloudUpload, LauncherTheme.Success, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => CloudSendRequested?.Invoke(), out var sendBtn);
        syncRows.AddChild(getRow);
        syncRows.AddChild(LauncherControls.InsetDivider(134));
        syncRows.AddChild(sendRow);
        _dynamicButtons.Add(getBtn);
        _dynamicButtons.Add(sendBtn);
        _cloudSection.AddChild(syncGroup);

        var recoveryGroup = LauncherControls.Section("Recovery", out var recRows);
        var backupsRow = LauncherControls.MakeGroupedRow(
            BackupsButtonLabel,
            "Save backups",
            "Back up, export, import, and restore local saves",
            backupCount switch { null => "Unavailable", 0 => "None", _ => $"{backupCount} saved" },
            backupCount > 0 ? LauncherTheme.InkSecondary : LauncherTheme.InkTertiary,
            LauncherIconKind.Backup, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
            disclosure: true, destructive: false,
            () => BackupsRequested?.Invoke(BackupsOrigin.CloudSaves), out var backupsBtn);
        recRows.AddChild(backupsRow);
        _dynamicButtons.Add(backupsBtn);
        _cloudSection.AddChild(recoveryGroup);

        Show(null, "", form: false, navTitle: "Cloud saves", visible: [_cloudSection, _back]);
        _lastDynamicRebuild = () => ShowCloudSaves(summary, modsEnabled, selectedSet, backupCount);
    }

    public void ShowCloudChoice(CloudSaveComparison comparison, string question, string first, string second,
        SaveSetKind? sendFrom = null)
    {
        _dynamicButtons.Clear();
        FillCloudTable(comparison, sendFrom ?? SaveSetKind.Standard);
        _choiceFirst.Text = first;
        _choiceFirst.ThemeTypeVariation = LauncherTheme.PrimaryButton;
        _choiceSecond.Text = second;
        string title = sendFrom.HasValue ? "Send to Steam Cloud" : $"Download to {LauncherTheme.DeviceNoun()}";
        Show(null, question, form: false, navTitle: title, visible: [_cloudTable, _choiceFirst, _choiceSecond, _back]);
        _lastDynamicRebuild = () => ShowCloudChoice(comparison, question, first, second, sendFrom);
    }

    private void FillCloudTable(CloudSaveComparison comparison, SaveSetKind localSet)
    {
        ClearChildren(_cloudTableRows);
        string deviceTitle = $"{localSet}\nThis {LauncherTheme.DeviceNoun()}";

        _cloudTableRows.AddChild(ComparisonRow("", deviceTitle, "Steam Cloud", isHeader: true, LauncherTheme.Ink, LauncherTheme.Ink));
        _cloudTableRows.AddChild(LauncherControls.InsetDivider(0));

        (string Label, string Here, string Cloud, Color HereColor, Color CloudColor)[] rows =
        [
            ("Save files", comparison.LocalFiles.ToString(), comparison.CloudFiles.ToString(), LauncherTheme.Ink, LauncherTheme.Ink),
            ("Last change", ShortWhen(comparison.LocalNewest), ShortWhen(comparison.CloudNewest), LauncherTheme.InkSecondary, LauncherTheme.InkSecondary),
            ("Newer copy", comparison.NewerHere.ToString(), comparison.NewerInCloud.ToString(),
                comparison.NewerHere > 0 ? LauncherTheme.SuccessText : LauncherTheme.InkTertiary,
                comparison.NewerInCloud > 0 ? LauncherTheme.Accent : LauncherTheme.InkTertiary),
            ("Only on side", comparison.OnlyHere.ToString(), comparison.OnlyInCloud.ToString(),
                comparison.OnlyHere > 0 ? LauncherTheme.SuccessText : LauncherTheme.InkTertiary,
                comparison.OnlyInCloud > 0 ? LauncherTheme.Accent : LauncherTheme.InkTertiary),
        ];

        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) _cloudTableRows.AddChild(LauncherControls.InsetDivider(0));
            var r = rows[i];
            _cloudTableRows.AddChild(ComparisonRow(r.Label, r.Here, r.Cloud, isHeader: false, r.HereColor, r.CloudColor));
        }

        _cloudSame.Text = comparison.InSync
            ? "Both sides hold identical saves."
            : $"Identical on both sides: {comparison.Same} {(comparison.Same == 1 ? "file" : "files")}.";
        if (!_refreshingTheme)
        {
            GD.Print($"Cloud saves compared: here {comparison.LocalFiles} files, newest {When(comparison.LocalNewest)}; Steam Cloud {comparison.CloudFiles} files, newest {When(comparison.CloudNewest)}; "
                + $"same {comparison.Same}, newer here {comparison.NewerHere}, newer in the cloud {comparison.NewerInCloud}, only here {comparison.OnlyHere}, only in the cloud {comparison.OnlyInCloud}.");
        }
    }

    private static Control ComparisonRow(string label, string here, string cloud, bool isHeader, Color hereColor, Color cloudColor)
    {
        var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pad.AddThemeConstantOverride("margin_top", isHeader ? 4 : 16);
        pad.AddThemeConstantOverride("margin_bottom", 16);

        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 16);

        var lbl = LauncherTheme.Text(label, isHeader ? LauncherTheme.BodyStrong : LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        lbl.SizeFlagsStretchRatio = 1.25f;
        lbl.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(lbl);

        var colA = LauncherTheme.Text(here, isHeader ? LauncherTheme.BodyStrong : LauncherTheme.Figures, isHeader ? LauncherTheme.SmallSize : LauncherTheme.BodySize, hereColor);
        colA.HorizontalAlignment = HorizontalAlignment.Right;
        colA.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        colA.SizeFlagsStretchRatio = 1.0f;
        colA.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(colA);

        var colB = LauncherTheme.Text(cloud, isHeader ? LauncherTheme.BodyStrong : LauncherTheme.Figures, isHeader ? LauncherTheme.SmallSize : LauncherTheme.BodySize, cloudColor);
        colB.HorizontalAlignment = HorizontalAlignment.Right;
        colB.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        colB.SizeFlagsStretchRatio = 1.0f;
        colB.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(colB);

        pad.AddChild(row);
        return pad;
    }

    private static Control StatCell(string label, string value)
    {
        var box = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", LauncherTheme.Box(LauncherTheme.SubSurface, Colors.Transparent, 0, 20, 20, 16));
        var col = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", 4);
        col.AddChild(LauncherTheme.Text(value, LauncherTheme.Figures, LauncherTheme.RowTitleSize, LauncherTheme.Ink));
        col.AddChild(LauncherTheme.Text(label, LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.InkSecondary));
        box.AddChild(col);
        return box;
    }

    private static string When(DateTimeOffset? time) => time is { } at ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "-";

    private static string ShortWhen(DateTimeOffset? time) => time is { } at ? at.ToLocalTime().ToString("MM-dd\nHH:mm") : "-";
}
