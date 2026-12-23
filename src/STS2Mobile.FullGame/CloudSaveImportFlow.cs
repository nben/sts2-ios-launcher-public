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
/// Offers the signed-in player's Steam Cloud saves before the game starts when this device has none of its own,
/// and downloads them incrementally when requested on the Cloud saves screen. Unchanged local files are reused
/// by SHA-1 so large run histories do not re-download from scratch. Any failure leaves local saves untouched.
/// </summary>
public sealed class CloudSaveImportFlow
{
    private readonly LauncherView _view;
    private readonly SteamLoginSession _login;

    public CloudSaveImportFlow(LauncherView view, SteamLoginSession login)
    {
        _view = view;
        _login = login;
    }

    public async Task OfferAsync(CancellationToken attempt)
    {
        string userRoot = ProjectSettings.GlobalizePath("user://");
        var imports = new SaveImportStore(userRoot);
        string account = _login.SteamId.ToString();
        string device = LauncherTheme.DeviceNoun();
        PendingSaveImport? pending;
        try { pending = await Task.Run(() => imports.FindPending(account), attempt); }
        catch (Exception error) when (error is InvalidDataException or IOException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            GD.PushError("Staged save import rejected: " + error.Message);
            await AskAsync($"Saves were copied to this {device} but could not be verified, so they will not be used.\nThe saves already on this {device} are unchanged.",
                "Continue", null, attempt);
            return;
        }
        if (pending == null)
        {
            bool hasSaves;
            try { hasSaves = await Task.Run(() => imports.HasSaves(account), attempt); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                GD.PushError("Could not tell whether this device has saves, so Steam Cloud's are not offered: " + error.Message);
                _view.SetNotice(Notice.Failure("Couldn't check local saves", "Starting with local saves. To check again, open Cloud saves in the launcher."));
                return;
            }
            if (hasSaves) GD.Print("Steam Cloud saves not offered: this device has saves. Get and Send are on the Cloud saves screen.");
            else
            {
                _view.ShowProgress("Checking Steam Cloud for saves...", -1, canGoBack: true);
                await DownloadAsync(imports, onRequest: false, attempt);
            }
            return;
        }
        string found = $"Steam Cloud saves are ready on this {device}: {pending.Profiles} profiles, {pending.FinishedRuns} finished runs"
            + (pending.LastChangedUtc is { } changed ? $", last played {changed:yyyy-MM-dd}." : ".")
            + "\n" + GetEffect(device);
        if (await AskAsync(found, "Use my Steam Cloud saves", $"Keep the saves on this {device}", attempt))
        {
            string backup = await Task.Run(() => imports.Apply(pending, DateTime.UtcNow), attempt);
            GD.Print("Save import applied: ", pending.Files, " files; previous saves moved to ", Path.GetFileName(backup));
        }
        else
        {
            await Task.Run(() => imports.Decline(pending), attempt);
            GD.Print("Save import declined; the saves on this device are unchanged.");
        }
    }

    public async Task<(Notice? Result, string? Status)> GetAsync(CancellationToken attempt)
    {
        _view.ShowProgress("Checking Steam Cloud for saves...", -1, canGoBack: true);
        var imports = new SaveImportStore(ProjectSettings.GlobalizePath("user://"));
        return await DownloadAsync(imports, onRequest: true, attempt);
    }

    private const string Downloaded = "Saves downloaded";
    private const string NotDownloaded = "Saves not downloaded";
    private const string Unchanged = "Your local saves were not changed.";

    private static string GetEffect(string device) =>
        $"This replaces both Standard and Modded profiles on this {device}. Your current saves are backed up first.";

    internal static string Question(CloudSaveComparison? comparison, int profiles, int finishedRuns, DateTimeOffset latest, int toFetch, int reused)
    {
        string device = LauncherTheme.DeviceNoun();
        string question = GetEffect(device) + "\n"
            + $"Steam Cloud holds {profiles} {(profiles == 1 ? "profile" : "profiles")} and {finishedRuns} finished {(finishedRuns == 1 ? "run" : "runs")} (last played {latest.ToLocalTime():yyyy-MM-dd HH:mm}).\n"
            + (toFetch == 0 ? "Use the matching files already on this device?"
                : reused > 0 ? $"Download {toFetch} changed {(toFetch == 1 ? "file" : "files")} ({reused} unchanged kept locally)?"
                : $"Download {toFetch} {(toFetch == 1 ? "file" : "files")} to this {device}?");
        if (comparison is { NewerHere: > 0 } or { OnlyHere: > 0 })
        {
            int count = comparison.NewerHere + comparison.OnlyHere;
            question += $"\n{count} Standard {(count == 1 ? "file is" : "files are")} newer here or missing from Steam Cloud. Send Standard saves first to keep that progress on Steam Cloud.";
        }
        return question;
    }

    private static Notice InSyncResult(SaveImportStore imports, string account)
    {
        const string Same = "Your Standard saves already match Steam Cloud.";
        try
        {
            if (imports.ModdedMatchesSynced(account)) return Notice.Success("Already up to date", "Both Standard and Modded profiles match Steam Cloud.");
            string? backup = imports.CopySyncedToModded(account, DateTime.UtcNow);
            GD.Print("Steam Cloud saves already here; copied to modded saves", backup != null ? "; previous ones kept in " + Path.GetFileName(backup) : "", ".");
            return Notice.Success("Modded saves updated", Same + " Modded profiles now match them."
                + (backup != null ? " Your previous Modded saves were backed up." : ""));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushError("The saves could not be copied to modded saves: " + error.Message);
            return Notice.Failure("Modded saves not updated", Same + " The modded saves folder could not be updated (" + error.GetType().Name + ").");
        }
    }

    private async Task<(Notice? Result, string? Status)> DownloadAsync(SaveImportStore imports, bool onRequest, CancellationToken attempt)
    {
        string account = _login.SteamId.ToString();
        var connection = _login.Connection;
        connection.SuspendIdleTimeout();
        try
        {
            using var cloud = new CloudClient(connection, GodotSteamLogger.Instance);
            var downloader = new CloudSaveDownloader(cloud);
            List<CloudFileInfo> saves;
            try
            {
                var all = await Task.Run(() => downloader.ListAsync(attempt, retry: onRequest), attempt).WaitAsync(attempt);
                saves = all.Where(file => SaveImportStore.IsImportable(file.Name)).ToList();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                GD.PushError("Steam Cloud saves could not be listed: " + error.GetType().Name + ": " + error.Message);
                if (onRequest)
                    return (Notice.Failure(NotDownloaded, CloudDiagnostics.Describe(error, "listing", LauncherTheme.DeviceNoun()) + " " + Unchanged), null);
                _view.SetNotice(Notice.Failure("Couldn't check Steam Cloud", "Starting with local saves. To try again, open Cloud saves in the launcher and tap Get from Steam Cloud."));
                return default;
            }
            if (saves.Count == 0)
                return onRequest
                    ? (Notice.Success("No cloud saves found", "Steam Cloud has no saves for this account yet. " + Unchanged), null)
                    : default;

            string fingerprint = SaveImportStore.Fingerprint(saves.Select(file => (file.Name, file.Sha1Hex)));
            if (!onRequest && imports.WasOffered(account, fingerprint)) return default;

            IReadOnlyList<SaveFileState> local = [];
            CloudSaveComparison? comparison = null;
            if (onRequest)
            {
                try
                {
                    local = await Task.Run(() => imports.ListSaves(account), attempt);
                    comparison = CloudSaveComparison.Compare(local, saves.Select(file => new SaveFileState(file.Name, file.Sha1Hex, file.Size, file.Timestamp)));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    GD.PushError("The saves could not be compared, asking without the table: " + error.Message);
                }
                if (comparison is { InSync: true })
                    return (await Task.Run(() => InSyncResult(imports, account), attempt), null);
            }

            var (profiles, finishedRuns) = SaveImportStore.Describe(saves.Select(file => file.Name));
            var localByName = local.ToDictionary(file => file.Name, StringComparer.Ordinal);
            int toFetchCount = saves.Count(file => !MatchesLocal(file, localByName));
            int reusedCount = saves.Count - toFetchCount;

            string device = LauncherTheme.DeviceNoun();
            string question = Question(comparison, profiles, finishedRuns, saves.Max(file => file.Timestamp), toFetchCount, reusedCount);
            if (onRequest && comparison == null)
                question = "Couldn't compare the saves on this device with Steam Cloud.\n" + question;

            if (!await AskAsync(question, "Download my Steam Cloud saves", $"Keep the saves on this {device}", attempt, onRequest ? "Cloud saves" : null, comparison))
            {
                await Task.Run(() => imports.RememberOffer(account, fingerprint), attempt);
                GD.Print("Steam Cloud saves declined; local saves unchanged.");
                return (null, Unchanged);
            }

            var toDownload = saves.Where(file => !MatchesLocal(file, localByName)).ToList();
            var reused = saves.Where(file => MatchesLocal(file, localByName)).ToList();

            string? staged = null;
            bool applied = false;
            try
            {
                IReadOnlyList<DownloadedCloudFile> downloaded = [];
                if (toDownload.Count > 0)
                {
                    int total = toDownload.Count;
                    _view.ShowProgress($"Downloading saves from Steam Cloud: 0 of {total}...", 0.0, canGoBack: true);
                    var progress = new Progress<int>(done =>
                        Callable.From(() =>
                        {
                            if (!attempt.IsCancellationRequested)
                                _view.ShowProgress($"Downloading saves from Steam Cloud: {done} of {total}...", done / (double)total, canGoBack: true);
                        }).CallDeferred());
                    downloaded = await downloader.DownloadAsync(toDownload, progress, attempt);
                }

                _view.ShowProgress($"Verifying and saving to this {device}...", -1, canGoBack: false);
                var stagedFiles = new List<StagedSave>(saves.Count);
                foreach (var file in downloaded)
                    stagedFiles.Add(new StagedSave(file.Name, file.Content, file.Sha1Hex, file.Timestamp.ToUnixTimeSeconds()));
                if (reused.Count > 0)
                {
                    await Task.Run(() =>
                    {
                        foreach (var file in reused)
                        {
                            byte[] bytes = imports.ReadSave(account, file.Name);
                            string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(bytes));
                            if (bytes.LongLength != file.Size || !sha.Equals(file.Sha1Hex, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException($"Local file '{file.Name}' changed during download.");
                            stagedFiles.Add(new StagedSave(file.Name, bytes, sha, file.Timestamp.ToUnixTimeSeconds()));
                        }
                    }, attempt);
                }

                PendingSaveImport pending = await Task.Run(() =>
                {
                    staged = imports.Stage(account, stagedFiles, "Steam Cloud download", DateTime.UtcNow);
                    return imports.FindPending(account) is { } found && found.Directory == staged
                        ? found
                        : throw new InvalidDataException("The downloaded saves could not be verified after staging.");
                }, attempt);

                string backup = await Task.Run(() => imports.Apply(pending, DateTime.UtcNow), attempt);
                applied = true;
                GD.Print($"Steam Cloud saves applied: {pending.Files} files ({toDownload.Count} downloaded, {reused.Count} reused); previous saves moved to {Path.GetFileName(backup)}");
                await Task.Run(() => imports.RememberOffer(account, fingerprint), attempt);
                string summary = reused.Count > 0
                    ? $"Downloaded {toDownload.Count} changed {(toDownload.Count == 1 ? "file" : "files")} ({reused.Count} unchanged kept locally). Previous saves were backed up."
                    : $"Downloaded {pending.Files} {(pending.Files == 1 ? "file" : "files")} from Steam Cloud. Previous saves were backed up.";
                return (Notice.Success(Downloaded, summary), null);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                if (applied)
                {
                    GD.PushError("Steam Cloud saves applied, but the answer could not be remembered: " + error.Message);
                    return (Notice.Success(Downloaded, $"Your Steam Cloud saves are now on this {device}. Previous saves were backed up."), null);
                }
                GD.PushError("Steam Cloud saves could not be downloaded: " + error.GetType().Name + ": " + error.Message);
                try { if (staged != null && Directory.Exists(staged)) Directory.Delete(staged, recursive: true); }
                catch (IOException cleanup) { GD.PushError("The unused download could not be removed: " + cleanup.Message); }
                if (onRequest)
                    return (Notice.Failure(NotDownloaded, CloudDiagnostics.Describe(error, "download", device) + " " + Unchanged), null);
                await AskAsync(CloudDiagnostics.Describe(error, "download", device) + "\nThe game will start with your local saves and offer Steam Cloud again next time.",
                    "Continue", null, attempt);
                return default;
            }
        }
        finally
        {
            connection.ResumeIdleTimeout();
        }
    }

    private static bool MatchesLocal(CloudFileInfo cloudFile, Dictionary<string, SaveFileState> localByName) =>
        localByName.TryGetValue(cloudFile.Name, out var mine) &&
        mine.Size == cloudFile.Size &&
        !string.IsNullOrEmpty(cloudFile.Sha1Hex) &&
        mine.Sha1Hex.Equals(cloudFile.Sha1Hex, StringComparison.OrdinalIgnoreCase);

    private Task<bool> AskAsync(string question, string first, string? second, CancellationToken attempt, string? heading = null,
        CloudSaveComparison? comparison = null) =>
        comparison != null && second != null
            ? _view.AskCloudAsync(comparison, question, first, second, attempt)
            : _view.AskAsync(question, first, second, heading: heading, cancel: attempt);
}
