using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Cloud saves controller: loads local Standard/Modded save summaries and backup counts asynchronously,
/// tracks which local save set the player selected for Send, and runs Get/Send, with a notice of each result.
/// </summary>
public partial class Launcher
{
    private CloudSaveSendFlow _send = null!;
    private SaveSetKind _cloudSaveSet = SaveSetKind.Standard;

    private void WireCloudSaves()
    {
        _send = new CloudSaveSendFlow(_view, _login);
        _view.CloudSavesRequested += () => OpenCloudSavesAsync().FireAndForget("Cloud saves");
        _view.CloudSaveSetChanged += set =>
        {
            _cloudSaveSet = set;
            OpenCloudSavesAsync(preserveNotice: false).FireAndForget("Cloud saves");
        };
        _view.CloudGetRequested += () => RunAsync(null, "Connecting to Steam...", _login.ConnectAndVerifyAsync, GetCloudSavesAsync).FireAndForget("Cloud saves");
        _view.CloudSendRequested += () => RunAsync(null, "Connecting to Steam...", _login.ConnectAndVerifyAsync, SendCloudSavesAsync).FireAndForget("Cloud send");
    }

    private async Task OpenCloudSavesAsync(bool preserveNotice = false)
    {
        int generation = ++_screenGeneration;
        string userRoot = ProjectSettings.GlobalizePath("user://");
        bool modsEnabled = ModLaunchSettings.Read(LauncherFolder);
        LocalSaveSummary summary;
        int backupCount;
        try
        {
            string? account = _login.HasStoredCredentials ? TryAccountId() : null;
            if (account != null)
            {
                (summary, backupCount) = await Task.Run(() =>
                    (new SaveImportStore(userRoot).SummarizeLocal(account), new SaveBackupStore(userRoot).List(account).Count));
            }
            else
            {
                summary = EmptyLocalSummary();
                backupCount = 0;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            GD.PushError("Could not inspect local saves: " + error.Message);
            summary = EmptyLocalSummary();
            backupCount = 0;
        }

        if (generation != _screenGeneration || _gameStarted) return;
        EnterSubScreen(SubScreen.CloudSaves);
        if (!preserveNotice) _view.SetNotice(null);
        if (!modsEnabled && summary.Modded.Files == 0) _cloudSaveSet = SaveSetKind.Standard;
        _view.ShowCloudSaves(summary, modsEnabled, _cloudSaveSet, backupCount);
    }

    private async Task GetCloudSavesAsync(CancellationToken attempt)
    {
        var (result, status) = await _saves.GetAsync(attempt);
        if (result != null) _view.SetNotice(result);
        else if (status != null) _view.SetNotice(STS2Mobile.Launcher.Notice.Success("Cloud saves", status));
        await OpenCloudSavesAsync(preserveNotice: true);
    }

    private async Task SendCloudSavesAsync(CancellationToken attempt)
    {
        var (result, status) = await _send.SendAsync(_cloudSaveSet, attempt);
        if (result != null) _view.SetNotice(result);
        else if (status != null) _view.SetNotice(STS2Mobile.Launcher.Notice.Success("Cloud saves", status));
        await OpenCloudSavesAsync(preserveNotice: true);
    }

    private string? TryAccountId()
    {
        try { return _login.SteamId.ToString(); }
        catch (InvalidOperationException) { return null; }
    }

    private static LocalSaveSummary EmptyLocalSummary() =>
        new(new SaveSetSummary(0, 0, 0, null), new SaveSetSummary(0, 0, 0, null), true, false);
}
