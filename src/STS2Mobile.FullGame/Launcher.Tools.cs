using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.GamePatcher;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// The Tools screen: Unlock all, Storage breakdown and shader cache reset, Save backups shortcut,
/// and Share game log, plus the About screen.
/// </summary>
public partial class Launcher
{
    private void WireTools()
    {
        _view.ToolsRequested += () => OpenToolsAsync().FireAndForget("Tools");
        _view.UnlockAllRequested += () => RunAsync(null, "", _ => Task.CompletedTask, QueueUnlockAllAsync).FireAndForget("Unlock all");
        _view.UnlockAllCancelRequested += CancelUnlockAll;
        _view.ClearShaderCacheRequested += () => RunAsync(null, "", _ => Task.CompletedTask, ClearShaderCacheAsync).FireAndForget("Clear shader cache");
        _view.AboutRequested += () =>
        {
            LeaveSubScreens();
            _view.ShowAbout(AppAbout.Version());
        };
        _view.StorePageRequested += () =>
        {
            if (!AppAbout.RequestStorePage()) GD.Print("The Steam Store page could not be offered.");
        };
        _view.ReleasesPageRequested += () =>
        {
            if (!AppAbout.RequestReleasesPage()) GD.Print("The releases page could not be offered.");
        };
    }

    /// <summary>A game prepared without the patch that applies Unlock all would never apply it, so it is not offered.</summary>
    private static UnlockAllState UnlockAllNow =>
        UnlockAllRequest.IsQueued(LauncherFolder) ? UnlockAllState.Queued
        : Installed?.Skipped.Any(patch => patch.Name == UnlockAllPatch.Name) == true ? UnlockAllState.Unavailable
        : UnlockAllState.Offered;

    private async Task OpenToolsAsync(bool preserveNotice = false)
    {
        int generation = ++_screenGeneration;

        string userRoot = ProjectSettings.GlobalizePath("user://");
        string? cachesRoot = DeviceStorage.CachesDirectory();
        string? bundleId = DeviceStorage.BundleId();
        string? account = TryAccountId();

        var (storage, backupCount, hasLog) = await Task.Run(() =>
        {
            var measured = AppStorage.Measure(userRoot, cachesRoot, bundleId);
            int backups = 0;
            if (account != null)
            {
                try { backups = new SaveBackupStore(userRoot).List(account).Count; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            bool logReady = GameLog.HasLastLaunch(userRoot);
            return (measured, backups, logReady);
        });

        if (generation != _screenGeneration || _gameStarted) return;
        EnterSubScreen(SubScreen.Tools);
        if (!preserveNotice) _view.SetNotice(null);
        GD.Print($"Tools storage: game={AppStorage.FormatBytes(storage.GameBytes)}, mods={AppStorage.FormatBytes(storage.ModsBytes)}, "
            + $"backups={AppStorage.FormatBytes(storage.SaveBackupsBytes)}, shaders={AppStorage.FormatBytes(storage.ShaderCacheBytes)}.");
        _view.ShowTools(UnlockAllNow, backupCount, storage, canShareLog: ShareSheet.Available && hasLog);
    }

    /// <summary>Asks first, then clears the engine and Metal shader caches so the next launch re-warms effects without redownloading the game.</summary>
    private async Task ClearShaderCacheAsync(CancellationToken attempt)
    {
        if (!await _view.AskAsync(ToolsScreen.ClearShaderCacheQuestionFor(LauncherTheme.DeviceNoun()),
                ToolsScreen.ClearShaderCacheLabel, ToolsScreen.KeepLabel, canGoBack: true, heading: ToolsScreen.Heading, cancel: attempt))
        {
            await OpenToolsAsync();
            return;
        }

        _view.ShowWorking(ToolsScreen.ClearShaderCacheWorking);
        string userRoot = ProjectSettings.GlobalizePath("user://");
        string? cachesRoot = DeviceStorage.CachesDirectory();
        string? bundleId = DeviceStorage.BundleId();
        try
        {
            var result = await Task.Run(() => AppStorage.ClearShaderCache(userRoot, cachesRoot, bundleId), attempt);
            GD.Print($"Shader cache cleared: freed {result.FreedBytes} bytes ({result.RemovedItems} items, marker cleared: {result.WarmupMarkerCleared}).");
            ShowReopen(ToolsScreen.ShaderCacheCleared(AppStorage.FormatBytes(result.FreedBytes)));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GD.PushError("Shader cache clear failed: " + error);
            ShowReopen("The shader cache could not be cleared. Close and reopen the app before trying again.");
        }
    }

    /// <summary>Asks first, then backs up the saves and queues Unlock all, ending on the Tools screen with how it went. Cancel changes nothing.</summary>
    private async Task QueueUnlockAllAsync(CancellationToken attempt)
    {
        if (!await _view.AskAsync(ToolsScreen.QuestionFor(LauncherTheme.DeviceNoun()), ToolsScreen.ConfirmLabel, ToolsScreen.KeepLabel,
                canGoBack: true, heading: ToolsScreen.Heading, cancel: attempt))
        {
            await OpenToolsAsync();
            return;
        }
        _view.ShowWorking(ToolsScreen.Working);
        try
        {
            string? backup = await Task.Run(() => SaveBackup.Copy(ProjectSettings.GlobalizePath("user://"), SaveBackup.BeforeUnlockAll, DateTime.UtcNow), attempt);
            UnlockAllRequest.Queue(LauncherFolder);
            GD.Print($"Unlock all queued; saves backed up to {(backup == null ? "nothing (no saves)" : Path.GetFileName(backup))}.");
            _view.SetNotice(ToolsScreen.Queued(backup));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushError("Unlock all was not queued: " + error);
            _view.SetNotice(ToolsScreen.NotQueued(error));
        }
        await OpenToolsAsync(preserveNotice: true);
    }

    private void CancelUnlockAll()
    {
        try
        {
            UnlockAllRequest.Cancel(LauncherFolder);
            GD.Print("Unlock all cancelled.");
            _view.SetNotice(ToolsScreen.Cancelled);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushError("Unlock all could not be cancelled: " + error);
            _view.SetNotice(ToolsScreen.NotCancelled);
        }
        OpenToolsAsync(preserveNotice: true).FireAndForget("Tools");
    }
}
