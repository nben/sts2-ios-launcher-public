using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;
using STS2Mobile.Steam.Cloud;

namespace STS2Mobile.FullGame;

/// <summary>
/// Sends local saves (Standard or explicitly chosen Modded profiles) to Steam Cloud when confirmed by the player.
/// Backs up every Steam Cloud file it replaces or removes before writing, never removes run history,
/// reports progress as a fraction and can be cancelled, and says what failed and what the player can do about it.
/// </summary>
public sealed class CloudSaveSendFlow
{
    public const string ConfirmLabel = "Send my saves to Steam Cloud";
    public const string DeclineLabel = "Keep Steam Cloud as it is";
    public const string DryRunLine = "Test mode: Send shows and logs what it would send, and sends nothing.";
    private const string Sent = "Saves sent";
    private const string NotSent = "Saves not sent";
    private const string Unchanged = "Nothing changed: Steam Cloud is as it was.";
    private readonly LauncherView _view;
    private readonly SteamLoginSession _login;

    public CloudSaveSendFlow(LauncherView view, SteamLoginSession login)
    {
        _view = view;
        _login = login;
    }

    /// <summary><c>STS2_CLOUD_SEND_DRY_RUN=1</c>: everything but the upload calls.</summary>
    public static bool DryRun => OS.GetEnvironment("STS2_CLOUD_SEND_DRY_RUN") == "1";

    public Task<(Notice? Result, string? Status)> SendAsync(CancellationToken attempt) => SendAsync(SaveSetKind.Standard, attempt);

    public async Task<(Notice? Result, string? Status)> SendAsync(SaveSetKind sourceSet, CancellationToken attempt)
    {
        bool dryRun = DryRun;
        string account = _login.SteamId.ToString();
        var imports = new SaveImportStore(ProjectSettings.GlobalizePath("user://"));
        _view.ShowProgress("Comparing local saves with Steam Cloud...", -1, canGoBack: true);

        IReadOnlyList<SaveFileState> local;
        try { local = await Task.Run(() => imports.ListSaves(account, sourceSet), attempt); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushError("Local saves could not be read: " + error.Message);
            return (Notice.Failure(NotSent, $"Local saves could not be read ({error.GetType().Name}). Nothing was sent."), null);
        }
        if (local.Count == 0)
        {
            string setLabel = sourceSet == SaveSetKind.Modded ? "modded saves" : "saves";
            return (Notice.Failure(NotSent, $"This {LauncherTheme.DeviceNoun()} has no {setLabel} for this account yet, so there is nothing to send. Steam Cloud is as it was."), null);
        }

        var connection = _login.Connection;
        connection.SuspendIdleTimeout();
        try
        {
            using var cloud = new CloudClient(connection, GodotSteamLogger.Instance);
            var downloader = new CloudSaveDownloader(cloud);
            List<CloudFileInfo> listed;
            try
            {
                var all = await Task.Run(() => downloader.ListAsync(attempt), attempt).WaitAsync(attempt);
                listed = all.Where(file => SaveImportStore.IsImportable(file.Name)).ToList();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                GD.PushError("Steam Cloud saves could not be listed: " + error.GetType().Name + ": " + error.Message);
                return (Notice.Failure(NotSent, CloudDiagnostics.Describe(error, "listing", LauncherTheme.DeviceNoun()) + " Nothing was sent."), null);
            }

            var comparison = CloudSaveComparison.Compare(local, listed.Select(ToState));
            if (comparison.NothingToSend)
            {
                GD.Print("Cloud send: nothing to send.");
                return (NothingToSendNotice(comparison), null);
            }

            if (!await AskAsync(comparison, Question(comparison, dryRun, sourceSet), attempt))
            {
                GD.Print("Cloud send declined; Steam Cloud is unchanged.");
                return (null, Unchanged);
            }

            // Keep Steam Cloud's copies of every file this Send replaces or removes before writing anything.
            var replaced = new HashSet<string>(comparison.ToSend.Concat(comparison.ToRemove), StringComparer.Ordinal);
            var backedUp = listed.Where(file => replaced.Contains(file.Name)).ToList();
            if (backedUp.Count > 0)
            {
                int backupTotal = backedUp.Count;
                _view.ShowProgress($"Backing up {backupTotal} Steam Cloud {Files(backupTotal)} first: 0 of {backupTotal}...", 0.0, canGoBack: true);
                var progress = new Progress<int>(done =>
                    Callable.From(() =>
                    {
                        if (!attempt.IsCancellationRequested)
                            _view.ShowProgress($"Backing up {backupTotal} Steam Cloud {Files(backupTotal)} first: {done} of {backupTotal}...", done / (double)backupTotal, canGoBack: true);
                    }).CallDeferred());
                try
                {
                    var copies = await downloader.DownloadAsync(backedUp, progress, attempt);
                    string backup = await Task.Run(() => imports.BackUpCloud(account,
                        copies.Select(file => new StagedSave(file.Name, file.Content, file.Sha1Hex, file.Timestamp.ToUnixTimeSeconds())).ToList(),
                        DateTime.UtcNow), attempt);
                    GD.Print("Cloud send: Steam Cloud's copies of ", copies.Count, " files kept in ", Path.GetFileName(backup));
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    GD.PushError("Steam Cloud's copies could not be backed up before Send: " + error.GetType().Name + ": " + error.Message);
                    return (Notice.Failure(NotSent, "Could not back up Steam Cloud's existing files first: " + CloudDiagnostics.Describe(error, "backup download", LauncherTheme.DeviceNoun()) + " Nothing was sent."), null);
                }
            }

            var states = local.ToDictionary(file => file.Name, StringComparer.Ordinal);
            List<CloudUpload> uploads;
            try
            {
                uploads = await Task.Run(() =>
                {
                    var list = new List<CloudUpload>(comparison.ToSend.Count);
                    foreach (string name in comparison.ToSend)
                    {
                        byte[] content = imports.ReadSave(account, name, sourceSet);
                        if (!Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(content)).Equals(states[name].Sha1Hex, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("A save changed after it was compared: " + name);
                        list.Add(new CloudUpload(name, content, states[name].Time));
                    }
                    return list;
                }, attempt);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                GD.PushError("Cloud send stopped before writing: " + error.Message);
                return (Notice.Failure(NotSent, "Local saves changed or could not be read while preparing the upload, so nothing was sent. Try again."), null);
            }

            if (dryRun)
            {
                foreach (var file in uploads) GD.Print($"Cloud send (dry run): would write {file.Name} ({file.Content.Length} bytes, changed {file.Timestamp:yyyy-MM-dd HH:mm:ss}Z)");
                foreach (string name in comparison.ToRemove) GD.Print($"Cloud send (dry run): would remove {name}");
                return (Notice.Success("Dry run: nothing sent",
                    $"A Send would write {uploads.Count} {Files(uploads.Count)} to Steam Cloud and remove {comparison.ToRemove.Count}. Nothing was sent."
                    + (backedUp.Count > 0 ? $" Steam Cloud's copies of {backedUp.Count} {Files(backedUp.Count)} were backed up on this {LauncherTheme.DeviceNoun()}." : "")), null);
            }
            if (ConfirmedByAutoTap && OS.GetEnvironment("STS2_CLOUD_SEND_REAL") != "1")
            {
                GD.PushError("Cloud send refused: the confirmation is pressed by STS2_AUTO_TAP and STS2_CLOUD_SEND_REAL is not set.");
                return (Notice.Failure(NotSent, "A test run pressed the confirmation, and a real Send needs a person or STS2_CLOUD_SEND_REAL=1. Nothing was sent."), null);
            }

            int total = uploads.Count + comparison.ToRemove.Count;
            _view.ShowProgress($"Uploading saves to Steam Cloud: 0 of {total}...", 0.0, canGoBack: true);
            var sending = new Progress<int>(done =>
                Callable.From(() =>
                {
                    if (!attempt.IsCancellationRequested)
                        _view.ShowProgress($"Uploading saves to Steam Cloud: {done} of {total}...", done / (double)Math.Max(total, 1), canGoBack: true);
                }).CallDeferred());
            try
            {
                var result = await new CloudSaveUploader(cloud).SendAsync(uploads, comparison.ToRemove, sending, attempt);
                GD.Print($"Cloud send finished: {result.Written} written, {result.AlreadyThere} already there, {result.Removed} removed.");
                return (SentNotice(result, backedUp.Count, sourceSet), null);
            }
            catch (CloudSendException error)
            {
                Exception cause = error.InnerException ?? error;
                GD.PushError("Cloud send stopped: " + cause.GetType().Name + ": " + cause.Message);
                return (StoppedNotice(error.Done, uploads.Count, comparison.ToRemove.Count, cause, backedUp.Count), null);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                GD.PushError("Cloud send failed before writing: " + error.GetType().Name + ": " + error.Message);
                return (Notice.Failure(NotSent, CloudDiagnostics.Describe(error, "upload", LauncherTheme.DeviceNoun()) + " Nothing was sent."), null);
            }
        }
        finally
        {
            connection.ResumeIdleTimeout();
        }
    }

    public static string Question(CloudSaveComparison comparison, bool dryRun, SaveSetKind sourceSet = SaveSetKind.Standard)
    {
        string device = LauncherTheme.DeviceNoun();
        var lines = new List<string>();
        string fromLabel = sourceSet == SaveSetKind.Modded ? "your Modded saves" : $"this {device}";
        string write = $"This writes {comparison.ToSend.Count} {Files(comparison.ToSend.Count)} from {fromLabel} to Steam Cloud";
        if (comparison.ToRemove.Count > 0)
            write += $", and removes {comparison.ToRemove.Count} no longer present here ({Names(comparison.ToRemove)})";
        lines.Add(write + ".");
        if (sourceSet == SaveSetKind.Modded)
            lines.Add("Caution: you are uploading Modded save profiles to Steam Cloud's main save slots. If you used content mods, those saves may not open in an unmodded PC game.");
        if (comparison.NewerInCloud > 0)
            lines.Add($"Steam Cloud has a newer copy of {comparison.NewerInCloud} {(comparison.NewerInCloud == 1 ? "file" : "files")} (for example from playing on a computer). Sending replaces {(comparison.NewerInCloud == 1 ? "it" : "them")}.");
        lines.Add($"Steam Cloud's existing copies of changed files are backed up on this {device} first. Run history is never removed.");
        if (dryRun) lines.Add(DryRunLine);
        return string.Join("\n", lines);
    }

    public static Notice NothingToSendNotice(CloudSaveComparison comparison) => Notice.Success("Nothing to send",
        "Steam Cloud already matches these local saves, so nothing was sent."
        + (comparison.KeptInCloud > 0 ? $" Steam Cloud also holds {comparison.KeptInCloud} extra {Files(comparison.KeptInCloud)} that stay untouched." : ""));

    public static Notice SentNotice(CloudSendResult result, int backedUp, SaveSetKind sourceSet = SaveSetKind.Standard) => Notice.Success(Sent,
        $"Uploaded {(sourceSet == SaveSetKind.Modded ? "Modded saves " : "")}to Steam Cloud: {result.Written} {Files(result.Written)} written"
        + (result.AlreadyThere > 0 ? $", {result.AlreadyThere} already up to date" : "")
        + (result.Removed > 0 ? $", {result.Removed} removed" : "") + "."
        + (backedUp > 0 ? $" Previous Steam Cloud copies were backed up on this {LauncherTheme.DeviceNoun()}." : ""));

    public static Notice StoppedNotice(CloudSendResult done, int uploads, int removals, Exception cause, int backedUp)
    {
        int written = done.Written + done.AlreadyThere;
        string progress = written == 0 && done.Removed == 0
            ? "No files were written before the upload stopped."
            : $"Uploaded {written} of {uploads} {Files(uploads)}" + (removals > 0 ? $" and removed {done.Removed} of {removals}" : "") + " before stopping.";
        return Notice.Failure(NotSent, progress + " " + CloudDiagnostics.Describe(cause, "upload", LauncherTheme.DeviceNoun())
            + (backedUp > 0 ? " Previous Steam Cloud copies are safe in Save backups." : ""));
    }

    private static SaveFileState ToState(CloudFileInfo file) => new(file.Name, file.Sha1Hex, file.Size, file.Timestamp);

    private static string Files(int count) => count == 1 ? "file" : "files";

    private static string Names(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");

    private static bool ConfirmedByAutoTap =>
        (OS.GetEnvironment("STS2_AUTO_TAP") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Contains(ConfirmLabel);

    private Task<bool> AskAsync(CloudSaveComparison comparison, string question, CancellationToken attempt) =>
        _view.AskCloudAsync(comparison, question, ConfirmLabel, DeclineLabel, attempt);
}
