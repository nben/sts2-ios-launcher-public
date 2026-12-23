using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

public enum BackupsOrigin
{
    CloudSaves,
    Tools,
}

/// <summary>
/// In-app Save Backups list and detail/restore screen, reachable from both Cloud saves and Tools.
/// </summary>
public sealed partial class LauncherView
{
    public const string BackupsButtonLabel = "Save backups";
    public const string BackupNowLabel = "Back up saves now";
    public const string ExportSavesLabel = "Export saves";
    public const string ImportSavesLabel = "Import saves";
    public const string RestoreBackupLabel = "Restore this backup";
    public const string DeleteBackupLabel = "Delete backup";

    private VBoxContainer _backupsSection = null!;
    private Button _backupRestore = null!;
    private Button _backupDelete = null!;

    public event Action<BackupsOrigin>? BackupsRequested;
    public event Action? BackupNowRequested;
    public event Action? SaveExportRequested;
    public event Action? SaveImportRequested;
    public event Action<string>? BackupSelected;
    public event Action? BackupRestoreRequested;
    public event Action? BackupDeleteRequested;

    private Control[] CreateBackupControls(VBoxContainer page, VBoxContainer actions)
    {
        _backupsSection = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _backupsSection.AddThemeConstantOverride("separation", 28);
        page.AddChild(_backupsSection);

        _backupRestore = MakePrimaryAction(RestoreBackupLabel, () => BackupRestoreRequested?.Invoke());
        _backupDelete = MakeDangerAction(DeleteBackupLabel, () => BackupDeleteRequested?.Invoke());
        foreach (Button button in new[] { _backupRestore, _backupDelete })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            actions.AddChild(button);
        }
        return [_backupsSection, _backupRestore, _backupDelete];
    }

    public void ShowBackups(IReadOnlyList<SaveBackupEntry>? backups, bool canShare = true, bool canImport = true)
    {
        _dynamicButtons.Clear();
        ClearChildren(_backupsSection);

        var actionsGroup = LauncherControls.Section("Actions", out var actionRows);
        var manualRow = LauncherControls.MakeGroupedRow(
            BackupNowLabel,
            BackupNowLabel,
            "Save a local snapshot of your current saves",
            null, null,
            LauncherIconKind.Backup, LauncherTheme.Accent, LauncherTheme.OnAccent,
            disclosure: false, destructive: false,
            () => BackupNowRequested?.Invoke(), out var manualBtn);
        actionRows.AddChild(manualRow);
        _dynamicButtons.Add(manualBtn);

        if (canShare)
        {
            actionRows.AddChild(LauncherControls.InsetDivider(134));
            var exportRow = LauncherControls.MakeGroupedRow(
                ExportSavesLabel,
                ExportSavesLabel,
                "Zip your local saves and share or save to Files",
                null, null,
                LauncherIconKind.CloudUpload, LauncherTheme.Success, LauncherTheme.OnAccent,
                disclosure: false, destructive: false,
                () => SaveExportRequested?.Invoke(), out var exportBtn);
            actionRows.AddChild(exportRow);
            _dynamicButtons.Add(exportBtn);
        }

        if (canImport)
        {
            actionRows.AddChild(LauncherControls.InsetDivider(134));
            var importRow = LauncherControls.MakeGroupedRow(
                ImportSavesLabel,
                ImportSavesLabel,
                "Import a saves .zip from Files (backs up current saves first)",
                null, null,
                LauncherIconKind.CloudDownload, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
                disclosure: true, destructive: false,
                () => SaveImportRequested?.Invoke(), out var importBtn);
            actionRows.AddChild(importRow);
            _dynamicButtons.Add(importBtn);
        }
        _backupsSection.AddChild(actionsGroup);

        if (backups == null)
        {
            _backupsSection.AddChild(LauncherControls.FooterNote("Reopen Save backups to check for backups again."));
        }
        else if (backups.Count == 0)
        {
            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
            card.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 36, padY: 36));
            var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 14);
            col.AddChild(LauncherIcons.Badge(LauncherIconKind.Backup, LauncherTheme.NeutralWell, LauncherTheme.OnAccent, 88, 46));
            col.AddChild(LauncherTheme.Text("No backups yet", LauncherTheme.BodyStrong, LauncherTheme.RowTitleSize, LauncherTheme.Ink));
            var desc = LauncherTheme.Text(
                "Use Back up saves now above, or let automatic backups run before Cloud Get, Cloud Send, branch switches, Unlock all, Restore, and Import.",
                LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
            desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(desc);
            card.AddChild(col);
            _backupsSection.AddChild(card);
        }
        else
        {
            var section = LauncherControls.Section($"Available backups ({backups.Count})", out var rows,
                "Restoring any backup automatically saves a copy of your current saves first, so you can always go back.");
            for (int i = 0; i < backups.Count; i++)
            {
                var entry = backups[i];
                if (i > 0) rows.AddChild(LauncherControls.InsetDivider(134));
                string id = entry.Id;
                string title = SaveBackupStore.DescribeKind(entry.Kind);
                string subtitle = $"{entry.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm} - {entry.Profiles} {(entry.Profiles == 1 ? "profile" : "profiles")}, {entry.FinishedRuns} runs";
                string size = AppStorage.FormatBytes(entry.TotalBytes);
                var (well, glyph) = BackupIconStyle(entry.Kind);
                var row = LauncherControls.MakeGroupedRow(
                    id, title, subtitle, size, LauncherTheme.InkSecondary,
                    LauncherIconKind.Backup, well, glyph, disclosure: true, destructive: false,
                    () => BackupSelected?.Invoke(id), out var rowBtn);
                rows.AddChild(row);
                _dynamicButtons.Add(rowBtn);
            }
            _backupsSection.AddChild(section);
        }

        Show(null, "", form: false, navTitle: "Save backups", visible: [_backupsSection, _back]);
        _lastDynamicRebuild = () => ShowBackups(backups, canShare, canImport);
    }

    public void ShowBackupDetail(SaveBackupEntry entry)
    {
        _dynamicButtons.Clear();
        ClearChildren(_backupsSection);

        var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        card.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 34, padY: 30));
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 18);

        var title = LauncherTheme.Text(SaveBackupStore.DescribeKind(entry.Kind), LauncherTheme.BodyStrong, LauncherTheme.CardTitleSize, LauncherTheme.Ink);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(title);
        box.AddChild(LauncherTheme.Text(entry.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            LauncherTheme.Figures, LauncherTheme.BodySize, LauncherTheme.Ink));

        var stats = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        stats.AddThemeConstantOverride("separation", 16);
        stats.AddChild(StatCell("Files", entry.Files.ToString()));
        stats.AddChild(StatCell("Profiles", entry.Profiles.ToString()));
        stats.AddChild(StatCell("Size", AppStorage.FormatBytes(entry.TotalBytes)));
        box.AddChild(stats);

        string note = RestoreNote(entry);
        if (entry.HasModded && entry.Kind != SaveBackupKind.BeforeModdedSync)
            note = "The totals above cover Standard saves only.\n" + note;
        var body = LauncherTheme.Text(note, LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddThemeConstantOverride("line_spacing", 8);
        box.AddChild(body);

        card.AddChild(box);
        _backupsSection.AddChild(card);

        Show(null, "", form: false, navTitle: "Backup details", visible: [_backupsSection, _backupRestore, _backupDelete, _back]);
        _lastDynamicRebuild = () => ShowBackupDetail(entry);
    }

    internal static string RestoreNote(SaveBackupEntry entry)
    {
        string effect = entry.Kind switch
        {
            SaveBackupKind.BeforeCloudSend =>
                "Restoring puts these files back in Standard saves. If you have Modded saves, they also get the restored profiles. Steam Cloud stays unchanged.",
            SaveBackupKind.BeforeModdedSync =>
                "Restoring replaces only Modded saves. Standard saves stay unchanged.",
            _ when entry.HasModded =>
                "Restoring replaces both Standard and Modded saves.",
            _ =>
                "This backup has no Modded saves. Restoring replaces Standard saves and removes any current Modded saves.",
        };
        return effect + $"\nAny existing saves are backed up first under \"{SaveBackupStore.DescribeKind(SaveBackupKind.BeforeRestore)}\". Current device settings are kept.";
    }

    private static (Color Well, Color Glyph) BackupIconStyle(SaveBackupKind kind) => kind switch
    {
        SaveBackupKind.Manual or SaveBackupKind.BeforeCloudGet or SaveBackupKind.BeforeCloudSend => (LauncherTheme.Accent, LauncherTheme.OnAccent),
        SaveBackupKind.BeforeUnlockAll => (LauncherTheme.Destructive, LauncherTheme.OnAccent),
        SaveBackupKind.BeforeRestore or SaveBackupKind.BeforeImport => (LauncherTheme.Success, LauncherTheme.OnAccent),
        _ => (LauncherTheme.NeutralWell, LauncherTheme.OnAccent),
    };
}
