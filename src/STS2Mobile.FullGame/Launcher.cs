using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.GamePatcher;
using STS2Mobile.Launcher;
using STS2Mobile.Steam.Auth;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Network;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Composition root of the full-game host: one flow from signing in to the main menu. Presentation lives in
/// <see cref="LauncherView"/>, the save offer in <see cref="CloudSaveImportFlow"/>, the download in <see cref="GameInstallFlow"/>,
/// game start behind <see cref="GameLoader"/>, Steam in STS2Mobile.Launcher.
/// </summary>
public partial class Launcher : Control
{
    private const string Reopen = "The game is ready.\nClose the app and open it again from the Home Screen, and the game starts.";
    private const string ReopenAfterFailure = "Close the app, then open it again.";
    private static string NoGame => EntryScreen.NoGameText(LauncherTheme.DeviceNoun());
    private static string Damaged => $"The game's pack on this {LauncherTheme.DeviceNoun()} could not be opened. Download the game again.";
    private const string Unsupported = "This game version does not run with this app.\nOpen the app again and choose another version under Game version.";
    private const string OpenGameNext = "user://launcher/open-game-next-launch";
    private const string PlayWithoutWarmup = "play-without-warmup";
    private readonly CancellationTokenSource _stop = new();
    private readonly ShaderWarmup _warmup = new();
    private LauncherView _view = null!;
    private SteamLoginSession _login = null!;
    private SteamLobbies? _lobbies;
    private CloudSaveImportFlow _saves = null!;
    private GameInstaller _installer = null!;
    private GameInstallFlow _install = null!;
    private IGameEntry? _entry;
    // Why there is no game to start, shown on the first screen until the player gets one.
    private string? _noGameReason;
    // A screen the player can act on is showing: startup is over, and the app is not waiting to be reopened.
    private bool _settled;
    private CancellationTokenSource? _attempt;
    private SteamGuardDialog? _guard;
    private bool _gameStarted;
    // The last attempt got past signing in and failed starting the game, so the sign-in is not what to blame.
    private bool _gameStartFailed;
    // This launch's game loads mods with code, so it holds the Steam sign-in only if the player chose Steam multiplayer before Play.
    private bool _codeMods;
    private bool _steamMultiplayer;
    private double _appearancePoll;
    // Raised by each screen change and attempt, so a screen that finished loading after the player moved on is not shown.
    private int _screenGeneration;
    private SubScreen _subScreen;

    /// <summary>The screens Back and a cancelled attempt return within, rather than to the first screen.</summary>
    private enum SubScreen { None, Workshop, CloudSaves, Backups, Tools }

    private void LeaveSubScreens()
    {
        _screenGeneration++;
        _subScreen = SubScreen.None;
        _selectedBackup = null;
    }

    private void EnterSubScreen(SubScreen screen)
    {
        _subScreen = screen;
        if (screen != SubScreen.Backups) _selectedBackup = null;
    }

    public override void _Ready()
    {
        SessionStats.Mark("launcher-ready");
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SessionStats());
        LauncherOrientation.UsePortrait(GetWindow());
        LauncherTheme.SyncAppearance(LauncherFolder);
        GD.Print($"Appearance: {LauncherAppearance.Label(LauncherTheme.ActiveMode)} ({(LauncherTheme.IsDark ? "dark" : "light")}).");
        _view = new LauncherView(this);
        GD.Print($"Screen kept on: {DisplayServer.ScreenIsKeptOn()}.");
        if (OS.GetEnvironment("STS2_SCREEN") is { Length: > 0 } preview)
        {
            LauncherPreview.Show(_view, preview);
            return;
        }
        if (GameMount.NeedsRelaunch)
        {
            ShowReopen(ReopenAfterFailure);
            return;
        }
        _view.ShowWorking("Preparing the game...");
        StartupAsync().FireAndForget("Launcher startup");
    }

    private void PollAppearance(double delta)
    {
        if (_gameStarted) return;
        _appearancePoll += delta;
        if (_appearancePoll < 0.25) return;
        _appearancePoll = 0;
        if (LauncherTheme.PollSystemAppearance()) _view?.RefreshTheme();
        _view?.RefreshSafeArea();
    }

    public override void _Input(InputEvent @event)
    {
        if (!_gameStarted) _view?.HandleEdgeSwipe(@event);
    }

    /// <summary>Nothing may load the game's assembly until preparation has made it, so the game comes after it.</summary>
    private async Task StartupAsync()
    {
        if (OS.GetEnvironment("STS2_CHECK_VOICE") == "1") await VoiceRuntimeCheck.RunAsync();
        ModLaunchSettings.Capture(LauncherFolder, await ModsForThisStartAsync());
        OS.SetEnvironment("STS2_MODS", ModLaunchSettings.Enabled ? "1" : "0");
        GD.Print($"Mods: {(ModLaunchSettings.Enabled ? "on" : "off")}; game assembly: {ModLaunchSettings.AssemblyFile}.");
        string game = GamePreparation.GameFolderOnDisk;
        _login = new SteamLoginSession(ProjectSettings.GlobalizePath("user://launcher"), new KeychainSecureStorage(), new KeychainTokenVault(), GodotSteamLogger.Instance);
        _saves = new CloudSaveImportFlow(_view, _login);
        _installer = new GameInstaller(game, GameProfile.Known, () => DeviceStorage.FreeBytes(Path.GetDirectoryName(game)!), folder => DeviceStorage.ExcludeFromBackup(folder));
        _install = new GameInstallFlow(_view, _login, _installer, game);
        WireScreens();
        WireCloudSaves();

        string? nextLaunch = TakeOpenGameNext();
        if (!await PrepareForThisLaunchAsync(skipWarmup: nextLaunch == PlayWithoutWarmup)) return;
        if (nextLaunch != null && _login.HasStoredCredentials)
        {
            _view.Step = SetupStep.Play;
            Play();
        }
        else ShowEntry();
    }

    /// <summary>
    /// Makes the game's assembly for this launch's mods, and the pack. The assembly loads only at Play, so until then a mod change
    /// is prepared again here rather than after a reopen. False, with a screen that says why, when the game is not to load:
    /// a mod was refused, there is no game, or the pack is new and setup goes on to the reopen.
    /// </summary>
    private async Task<bool> PrepareForThisLaunchAsync(bool skipWarmup = false)
    {
        var prepared = await PrepareGameAsync();
        _modsPrepared = prepared.Status is PreparationStatus.Prepared or PreparationStatus.Cached;
        _codeMods = CodeModsOn(ModLaunchSettings.Enabled);
        _modRefusal = null;
        if (prepared.Notice != null && ModLaunchSettings.Enabled) _view.SetNotice(Notice.Failure("Mod unavailable", prepared.Notice));
        if (prepared.ModRefused && ModLaunchSettings.Enabled)
        {
            _modRefusal = prepared.Message;
            GD.Print("Mods refused: ", prepared.Message);
            ShowMods();
            return false;
        }
        if (prepared.Status == PreparationStatus.Prepared)
        {
            await FinishSetupAsync();
            return false;
        }
        _noGameReason = prepared.Status switch
        {
            PreparationStatus.Refused => prepared.Message,
            PreparationStatus.NoGame => NoGame,
            _ => GameLoader.GameIsPresent ? null : Damaged,
        };
        if (_noGameReason != null)
        {
            ShowEntry();
            return false;
        }
        // A warmup that a kill cut short, or a game whose shaders changed: it ends in a reopen like the first one, so the game loads after that.
        if (!skipWarmup && ShaderWarmup.IsNeeded)
        {
            await FinishSetupAsync();
            return false;
        }
        return true;
    }

    private void WireScreens()
    {
        _login.VerifyingOwnership += () => Callable.From(ShowVerifying).CallDeferred();
        _view.PasswordSignInRequested += (account, password) => RunAsync(SetupStep.SignIn, "Connecting to Steam...", attempt =>
        {
            _guard = new SteamGuardDialog(_view, attempt);
            return _login.SignInWithPasswordAsync(account, password, _guard, attempt);
        }, AfterSignInAsync).FireAndForget("Password sign-in");
        _view.QrSignInRequested += () => RunAsync(SetupStep.SignIn, "Connecting to Steam...", attempt =>
            _login.SignInQrAsync(challenge => Callable.From(() => ShowChallenge(challenge, attempt)).CallDeferred(), attempt), AfterSignInAsync)
            .FireAndForget("QR sign-in");
        _view.GuardCodeSubmitted += code => _guard?.Submit(code);
        _view.BackRequested += GoBack;
        _view.PlayRequested += Play;
        _view.ManageRequested += ShowManage;
        _view.ModsToggleRequested += ToggleMods;
        WireMods();
        WireSettings();
        WireTools();
        WireBackups();
        _view.VersionActionRequested += OnVersionAction;
        _view.SignInAgainRequested += () =>
        {
            string device = LauncherTheme.DeviceNoun();
            _view.ShowStart(_noGameReason == null ? EntryScreen.WelcomeText(device) : EntryScreen.WelcomeNoGameText(device), canGoBack: true);
        };
        _view.SignOutRequested += () => RunAsync(null, "", _ => Task.CompletedTask, SignOutAsync).FireAndForget("Sign out");
        _view.AccountRequested += ShowAccount;
        _view.TokenLockRequested += () => RunAsync(null, "", _ => Task.CompletedTask, SwitchTokenLockAsync).FireAndForget("Token lock");
        _view.SteamMultiplayerToggled += () =>
        {
            _steamMultiplayer = !_steamMultiplayer;
            GD.Print($"Steam multiplayer this launch: {(_steamMultiplayer ? "on" : "off")}.");
            ShowEntry();
        };
        _view.DownloadRequested += carryOn => RunAsync(SetupStep.Ownership, "Verifying Steam ownership...", _login.ConnectAndVerifyAsync, carryOn ? AfterSignInAsync : ChooseVersionAsync).FireAndForget("Download");
        _view.DeleteRequested += () => RunAsync(null, "", _ => Task.CompletedTask, DeleteGameAsync).FireAndForget("Delete");
    }

    /// <summary>Signing in has finished, or was not needed: Steam is being asked about the game.</summary>
    private void ShowVerifying()
    {
        if (_attempt == null) return;
        // Leaves a launch past setup, and the last step of one going straight to the game, as they are.
        if (_view.Step != SetupStep.Play && (_noGameReason != null || _view.Step != null)) _view.Step = SetupStep.Ownership;
        _view.ShowProgress("Verifying Steam ownership...", -1, canGoBack: true);
    }

    /// <summary>
    /// A sign-in that has passed Steam's ownership check starts the game here with no connection, so Play works offline. A sign-in with
    /// no Steam ID kept verifies once, which keeps it.
    /// </summary>
    private void Play()
    {
        // The game's assembly was loaded before the changes, or hot reload is off in this process, so this launch would play without them.
        if (ModChangesPending && ModChangesNeedReopen)
        {
            ShowReopen(ModChangesReopen, openGameNext: true);
            return;
        }
        RunAsync(_view.Step == null ? null : SetupStep.Play, ModChangesPending ? PreparingModChanges : Starting, _ => Task.CompletedTask, PlayAsync).FireAndForget("Play");
    }

    private string Starting => _codeMods ? ModSignIn.Starting(_steamMultiplayer) : "Starting the game...";

    private async Task PlayAsync(CancellationToken attempt)
    {
        if (!await ApplyModChangesAsync()) return;
        if (_codeMods && _login.HasStoredCredentials)
        {
            if (!_login.LockToken)
            {
                if (!await LockForCodeModsAsync(attempt)) return;
            }
            else if (!_login.TokenLocked)
            {
                bool locked = await _login.TryRelockTokenAsync(attempt);
                GD.Print($"Steam sign-in silent lock attempt before code mods (in use: {locked}).");
            }
        }
        await _login.PrepareToPlayAsync(attempt);
        await StartGameAsync(attempt);
    }

    /// <summary>
    /// Code mods are on and the player had turned off the lock on the Steam sign-in, which playing with them needs: asks to turn it back
    /// on. A phone with no passcode cannot lock it, so it plays and is told why. False, back on the first screen, when it stays off.
    /// </summary>
    private async Task<bool> LockForCodeModsAsync(CancellationToken attempt)
    {
        if (!await _view.AskAsync(ModSignIn.LockQuestion, ModSignIn.LockConfirm, ModSignIn.LockCancel, canGoBack: true, heading: ModSignIn.Heading, cancel: attempt))
        {
            ShowEntry();
            return false;
        }
        _view.ShowWorking(SteamAccount.Working);
        bool done;
        try { done = await _login.SetTokenLockAsync(true, attempt); }
        catch (SteamTokenUnavailableException error) when (error.InnerException != null) { done = false; }
        if (!done)
        {
            _view.SetNotice(Notice.Failure("Not changed", SteamAccount.NotChanged));
            ShowEntry();
            return false;
        }
        GD.Print($"Steam sign-in lock turned on to play with code mods (in use: {_login.TokenLocked}).");
        if (!_login.TokenLocked) _view.SetNotice(Notice.Failure("No passcode", ModSignIn.NoPasscodeFor(LauncherTheme.DeviceNoun())));
        _view.ShowProgress(Starting, -1, canGoBack: true);
        return true;
    }

    /// <summary>Makes the game's assembly and pack from what is in the folder, offering to try again if that fails.</summary>
    private async Task<PreparationResult> PrepareGameAsync()
    {
        while (true)
        {
            try
            {
                return await GamePreparation.RunAsync((done, total) => Callable.From(() => ShowTextures(done, total)).CallDeferred());
            }
            catch (Exception error)
            {
                GD.PushError("Game preparation failed: " + error);
                // What it already did is kept, so trying again does not start over.
                await _view.AskAsync(PreparationFailure(error), "Try again");
                _view.ShowProgress("Preparing the game...", -1);
            }
        }
    }

    private static string PreparationFailure(Exception error) => error switch
    {
        IOException { HResult: 28 } => $"This {LauncherTheme.DeviceNoun()} ran out of space while preparing the game. Free up some space and try again.",
        _ => "The game could not be prepared (" + error.GetType().Name + "). What was done is kept, so trying again carries on.",
    };

    private void ShowTextures(int done, int total)
    {
        _view.Step = SetupStep.Prepare;
        if (done < total) _view.ShowProgress($"Converting the game's textures for this {LauncherTheme.DeviceNoun()}: {done} of {total}.\nThis happens once. If you leave this app, it carries on from here when you come back.", done / (double)total);
        else _view.ShowProgress("Writing the game's pack.\nThis happens once and is nearly done.", -1);
    }

    /// <summary>
    /// The pack is new, or the warmup did not finish: mounts what preparation made, warms up the shaders, and asks for the one reopen. The warmup runs before the
    /// reopen because the phone's GPU may stop drawing during it until the app starts again; after the reopen it would need a second one.
    /// </summary>
    private async Task FinishSetupAsync()
    {
        if (!GameMount.MountPrepared())
        {
            _noGameReason = Damaged;
            ShowEntry();
            return;
        }
        if (ShaderWarmup.IsNeeded)
        {
            _view.Step = SetupStep.Effects;
            if (_warmup.GetParent() == null) AddChild(_warmup);
            // Behind the launcher's own screen, which was there first.
            MoveChild(_warmup, 0);
            try { await WarmShadersAsync(_stop.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception error)
            {
                GD.PushError("Shader warmup stopped early: " + error.GetType().Name + ": " + error.Message);
                ShowReopen("Some effects could not be prepared. Close and reopen the app to play. Effects may pause briefly the first time they appear.",
                    openGameNext: true, skipWarmup: true);
                return;
            }
        }
        ShowReopen(Reopen, openGameNext: true);
    }

    /// <summary>The screen the player closes the app from.</summary>
    private void ShowReopen(string status, bool openGameNext = false, bool skipWarmup = false)
    {
        _settled = false;
        _view.Step = openGameNext ? SetupStep.Reopen : null;
        if (openGameNext && (skipWarmup || _login?.HasStoredCredentials == true))
        {
            try { File.WriteAllText(ProjectSettings.GlobalizePath(OpenGameNext), skipWarmup ? PlayWithoutWarmup : ""); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { GD.PushError("Could not note the next launch: " + error.Message); }
        }
        _view.ShowReopen(status);
    }

    private static string? TakeOpenGameNext()
    {
        string path = ProjectSettings.GlobalizePath(OpenGameNext);
        if (!File.Exists(path)) return null;
        string nextLaunch = File.ReadAllText(path);
        File.Delete(path);
        return nextLaunch;
    }

    /// <summary>The first screen for where things stand. Nothing goes to Steam until the player chooses.</summary>
    /// <param name="failed">The message is why the last attempt failed, so the stored sign-in may need replacing.</param>
    private void ShowEntry(string? message = null, bool failed = false)
    {
        _settled = true;
        LeaveSubScreens();
        bool underWay = _installer.Pending != null;
        // The player left a download or it stopped: the game that was here may be gone.
        if (underWay) _noGameReason ??= NoGame;
        bool signedIn = _login.HasStoredCredentials;
        var (version, branch, update) = _noGameReason == null ? InstalledSummary() : default;
        bool reopen = ModChangesPending && ModChangesNeedReopen;
        // With changes Play will prepare, the Steam multiplayer switch is for the mods Play starts with.
        bool codeMods = ModChangesPending && !reopen ? CodeModsOn(ModsOnAtPlay) : _codeMods;
        var screen = EntryScreen.For(new LauncherFacts(signedIn, signedIn ? _login.AccountName : null, _noGameReason, underWay, version, branch, update, ModLaunchSettings.Enabled,
            _login.OwnershipConfirmed, ModChangesPending, UnlockAllRequest.IsQueued(LauncherFolder), AppAbout.Version()?.Version, codeMods, _steamMultiplayer, LauncherTheme.DeviceNoun(),
            ModChangesNeedReopen: reopen), message, failed);
        _view.Step = screen.Kind switch
        {
            EntryKind.SignIn => _noGameReason != null ? SetupStep.SignIn : null,
            EntryKind.GetGame => SetupStep.Download,
            _ => null,
        };
        _view.ShowEntry(screen);
    }

    private void ToggleMods()
    {
        int scroll = _view.ScrollPosition;
        bool enabled = !ModLaunchSettings.Read(LauncherFolder);
        try
        {
            ModLaunchSettings.Write(LauncherFolder, enabled);
            _modsSwitchChanged = true;
            GD.Print($"Mods saved: {(enabled ? "on" : "off")}; {(ModChangesNeedReopen ? "applies after reopening" : "applies at Play")}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _view.SetNotice(Notice.Failure("Mods unchanged", "The choice could not be saved. Try again."));
        }
        ShowMods(preserveScroll: scroll);
    }

    /// <summary>Runs one attempt: connecting, then what the player asked for. Only one runs at a time.</summary>
    /// <param name="step">The step this attempt is, on a launch still in setup. Null leaves the row of steps as it is.</param>
    private async Task RunAsync(SetupStep? step, string status, Func<CancellationToken, Task> signIn, Func<CancellationToken, Task> then)
    {
        if (_attempt != null) return;
        _screenGeneration++;
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _attempt = attempt;
        // Something new has started, so how the last thing ended no longer applies.
        _view.SetNotice(null);
        if (step != null && (_noGameReason != null || _view.Step != null)) _view.Step = step;
        if (status.Length > 0) _view.ShowProgress(status, -1, canGoBack: true);
        try
        {
            await signIn(attempt.Token);
            await then(attempt.Token);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested && !_stop.IsCancellationRequested)
        {
            switch (_subScreen)
            {
                case SubScreen.CloudSaves: await OpenCloudSavesAsync(); break;
                case SubScreen.Backups: await OpenBackupsAsync(); break;
                case SubScreen.Tools: await OpenToolsAsync(); break;
                default: ShowEntry(); break;
            }
        }
        catch (Exception error)
        {
            ShowFailure(error);
        }
        finally
        {
            _attempt = null;
            _guard?.Dispose();
            _guard = null;
        }
    }

    /// <summary>Signed in: the game if there is one, otherwise the way to get one.</summary>
    private Task AfterSignInAsync(CancellationToken attempt)
    {
        if (_noGameReason == null) return StartGameAsync(attempt);
        _view.Step = SetupStep.Download;
        return _installer.Pending is { } pending ? FinishAsync(_install.ContinueAsync(pending, attempt)) : ChooseVersionAsync(attempt);
    }

    private Task ChooseVersionAsync(CancellationToken attempt)
    {
        _view.Step = SetupStep.Download;
        return FinishAsync(_install.ChooseAndDownloadAsync(attempt));
    }

    /// <summary>After a download: makes the assembly and pack and warms up, in this launch, ending at the reopen. A download that stopped goes back to the first screen, with why.</summary>
    private async Task FinishAsync(Task<string?> download)
    {
        if (await download is { } failure)
        {
            _view.SetNotice(GameInstallMessages.NotDownloaded(failure));
            ShowEntry();
            return;
        }
        // The game that was there is gone, so nothing can go back to it.
        _noGameReason = NoGame;
        _view.Step = SetupStep.Prepare;
        _view.ShowProgress($"Patching the game's code for this {LauncherTheme.DeviceNoun()}.", -1);
        var prepared = await PrepareGameAsync();
        if (prepared.Status == PreparationStatus.Prepared) await FinishSetupAsync();
        else
        {
            _view.SetNotice(Notice.Failure("Not prepared", prepared.Message ?? "The downloaded game could not be prepared. Download the game again."));
            ShowEntry();
        }
    }

    private async Task DeleteGameAsync(CancellationToken attempt)
    {
        await _install.DeleteAsync(attempt);
        _noGameReason = NoGame;
        _view.SetNotice(GameInstallMessages.DeletedNoticeFor(LauncherTheme.DeviceNoun()));
        ShowEntry();
    }

    /// <summary>
    /// Asks first, then signs out: Steam is asked to end the sign-in, and the sign-in is deleted here even if Steam cannot be told. Ends on
    /// the sign-in screen with how it went. Back on the question leaves everything as it was.
    /// </summary>
    private async Task SignOutAsync(CancellationToken attempt)
    {
        string device = LauncherTheme.DeviceNoun();
        if (!await _view.AskAsync(SignOut.QuestionFor(device), SignOut.ConfirmLabel, SignOut.CancelLabel, canGoBack: true, heading: SignOut.Heading, cancel: attempt))
        {
            ShowEntry();
            return;
        }
        _view.ShowWorking(SignOut.Working);
        var result = await _login.SignOutAsync(attempt);
        _view.SetNotice(SignOut.Result(result, device));
        ShowEntry();
    }

    /// <summary>Turns the Face ID or passcode lock on the stored sign-in on or off, then shows the account again with how it went.</summary>
    private async Task SwitchTokenLockAsync(CancellationToken attempt)
    {
        bool wanted = !_login.LockToken;
        _view.ShowWorking(SteamAccount.Working);
        bool done;
        try { done = await _login.SetTokenLockAsync(wanted, attempt); }
        catch (SteamTokenUnavailableException error) when (error.InnerException != null) { done = false; }
        if (!done) _view.SetNotice(Notice.Failure("Not changed", SteamAccount.NotChanged));
        else if (wanted && !_login.TokenLocked) _view.SetNotice(Notice.Failure("No passcode", SteamAccount.NoPasscodeFor(LauncherTheme.DeviceNoun())));
        ShowAccount();
    }

    private void ShowAccount()
    {
        LeaveSubScreens();
        _view.ShowAccount(_login.AccountName, _login.LockToken, _login.TokenLocked);
    }

    private async Task StartGameAsync(CancellationToken attempt)
    {
        if (!await ApplyModChangesAsync()) return;
        // The assembly loads here rather than at startup, so mod changes made before Play can still replace it. A build it does
        // not load with says so on the first screen, with the way to another version.
        _entry ??= LoadGame();
        if (_entry == null)
        {
            ShowEntry();
            return;
        }
        await _saves.OfferAsync(attempt);
        // The game gets a connection of its own that reads the token and connects on the first lobby request, so binding the account
        // also works offline and nothing the launcher unlocked stays in memory while the game runs. With code mods it gets one only when
        // the player chose Steam multiplayer, and that one signs in now, before any mod loads, and never reads the token again.
        SteamConnection? connection = null;
        if (!_codeMods || _steamMultiplayer)
        {
            connection = _login.ConnectionForGame(signInOnce: _codeMods);
            if (_codeMods) connection.Client.DebugNetworkListener = new ModSteamCallListener();
            // SteamKit2 reads its list of message handlers on the receiving thread without a lock. The lobby service adds one, so it
            // comes before the sign-in: added while Steam's first messages arrive, it would end that thread's reading for good,
            // with the socket still open and every later request unanswered.
            _lobbies = new SteamLobbies(connection, _login.SteamId, GodotSteamLogger.Instance);
            bool signedIn = false;
            try { signedIn = !_codeMods || await SignInForMultiplayerAsync(connection, attempt); }
            finally
            {
                if (!signedIn)
                {
                    _lobbies.Dispose();
                    _lobbies = null;
                }
            }
            if (!signedIn) return;
        }
        else
        {
            _login.ReleaseRefreshToken();
            GD.Print("Steam multiplayer off for this launch with code mods: the game gets no Steam connection and mods no Steam lobbies.");
        }
        _view.ShowProgress(Starting, -1);
        // The game's own start check: answered from the stored sign-in, which Play has just required, so it needs no connection either.
        RuntimeServices.BindOwnershipVerifier(() => Task.FromResult(_login.OwnershipConfirmed));
        RuntimeServices.BindAccount(_login.SteamId, _login.PlayerName);
        RuntimeServices.BindLobbies(_lobbies);
        SessionStats.Mark("game-start");
        try { GameLog.MarkGameLaunchStarted(ProjectSettings.GlobalizePath("user://")); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { GD.PushWarning("Could not mark game launch log: " + error.Message); }
        try
        {
            var graphics = PhoneGraphicsSettings.Load(ProjectSettings.GlobalizePath("user://" + PhoneGraphicsSettings.FileName));
            await LauncherOrientation.UseGameAsync(GetWindow(), graphics.StartInPortrait, graphics.ScreenFit);
            await StartEntryAsync();
        }
        catch when (_entry?.GameCreated != true)
        {
            // The game did not begin, so the player can try again, perhaps with another account, back on the launcher's portrait screens.
            RuntimeServices.Unbind();
            _lobbies?.Dispose();
            _lobbies = null;
            // The game's connection may be signed in once and held open; the launcher's next Steam request makes its own.
            _login.ReleaseRefreshToken();
            LauncherOrientation.UsePortrait(GetWindow());
            _gameStartFailed = true;
            throw;
        }
        _gameStarted = true;
        _view.Hide();
        GD.Print("The game reached its main menu.");
        SessionStats.Mark("main-menu");
    }

    /// <summary>
    /// A launch with code mods and Steam multiplayer signs in before the game starts, so its one Face ID prompt comes right after Play,
    /// and keeps the connection open for the launch: it does not read the token again, so a connection that closed would stay closed.
    /// False, back on the first screen with why, when the sign-in failed or was not unlocked.
    /// </summary>
    private async Task<bool> SignInForMultiplayerAsync(SteamConnection connection, CancellationToken attempt)
    {
        _view.ShowProgress(ModSignIn.SigningIn, -1, canGoBack: true);
        connection.SuspendIdleTimeout();
        try
        {
            await _login.SignInForGameAsync(connection, attempt);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GD.PushWarning("Steam multiplayer sign-in failed: " + error.GetType().Name + ": " + error.Message);
            _view.SetNotice(Notice.Failure(ModSignIn.NotSignedIn, SignInFailure.Describe(error, LauncherTheme.DeviceNoun()) + ModSignIn.PlayWithout));
            ShowEntry();
            return false;
        }
        GD.Print("Steam multiplayer on for this launch with code mods: signed in before the game, connection kept open, the sign-in token not read again.");
        return true;
    }

    /// <summary>Starts the game. <c>STS2_START_FAILURE</c> stands in for a failure at this point, to test the words shown with nobody there.</summary>
    private Task StartEntryAsync() => OS.GetEnvironment("STS2_START_FAILURE") switch
    {
        "unsupported" => throw new MissingMethodException("Test of the unsupported version message."),
        "start" => throw new InvalidOperationException("Test of a failure before the game begins."),
        _ => StartCheckedEntryAsync(),
    };

    /// <summary>
    /// From here on .NET looks up and connects to only the hosts NETWORK.md lists and the relays approved for this start. Steam Cloud's
    /// storage hosts go once the game is created, before its loader runs any mod: only the launcher's Get and Send use them, also after
    /// a start that failed before that point, and their names are open to anyone to register.
    /// </summary>
    private Task StartCheckedEntryAsync()
    {
        if (NetworkNameCheck.Install(host => SteamNetworkPolicy.IsAllowedHost(host) || GameNetworkPolicy.IsAllowedHost(host) ||
                PhoneRelayConnector.IsApprovedHost(host) || _entry?.GameCreated != true && SteamNetworkPolicy.IsCloudStorageHost(host)))
            GD.Print("Network: .NET's name lookups and connections are checked from here on.");
        return _entry!.StartAsync();
    }

    /// <summary>Compiles shaders ahead of play. A failure costs smoothness, never the game. The progress is on UIKit's screen, since the engine's may stop drawing.</summary>
    private Task WarmShadersAsync(CancellationToken attempt)
    {
        return _warmup.RunAsync((done, total) =>
        {
            if (done % 10 == 0 || done == total)
                GD.Print($"Warmup: {done} of {total} at {DateTime.Now:HH:mm:ss}. Footprint {MemoryFootprint.Read().Current / (1024 * 1024)} MB, thermal state {DevicePower.ThermalState()}.");
            _view.ShowOverEngine(
                $"Preparing effects for this {LauncherTheme.DeviceNoun()}: step {done} of {total}.\nThis takes a few minutes. If you leave the app, it carries on when you come back.", done / (double)Math.Max(total, 1));
        }, attempt);
    }

    private void ShowChallenge(string challenge, CancellationToken attempt)
    {
        if (attempt.IsCancellationRequested) return;
        using Image code = LauncherView.RenderChallenge(challenge);
        _view.ShowQr(code, "Scan this code with the Steam app on another device and approve the sign-in.");
    }

    /// <summary>Back leaves an attempt that is waiting on the player, or returns from a form to the first screen.</summary>
    private void GoBack()
    {
        if (_modQuestion != null) { _modQuestion.Cancel(); return; }
        if (WorkshopBack()) return;
        if (_attempt != null) { _attempt.Cancel(); return; }
        if (BackupsBack()) return;
        _view.SetNotice(null);
        ShowEntry();
    }

    private void ShowFailure(Exception error)
    {
        GD.PushError("Full-game startup failed: " + error);
        // A tested build's references were checked on the Mac, so for one this should not happen. An untested build whose game no longer has what the
        // host code calls ends here: a plain answer, and the way to another version.
        if (error is MissingMemberException or TypeLoadException)
            ShowReopen(Unsupported);
        else if (_entry?.GameCreated == true)
            ShowReopen("The game could not finish starting (" + error.GetType().Name + ").\n" + ReopenAfterFailure);
        else
        {
            bool atStart = _gameStartFailed;
            _gameStartFailed = false;
            _view.SetNotice(atStart
                ? Notice.Failure("Game did not start", SignInFailure.DescribeGameStart(error))
                : Notice.Failure("Could not continue", SignInFailure.Describe(error, LauncherTheme.DeviceNoun())));
            ShowEntry(failed: !atStart);
        }
    }

    public override void _Notification(int what)
    {
        // Against the progress lines' times, these show whether iOS really stopped the work while the player was away.
        if (what == NotificationApplicationPaused) GD.Print($"App left at {DateTime.Now:HH:mm:ss}.");
        else if (what == NotificationApplicationResumed)
        {
            GD.Print($"App back at {DateTime.Now:HH:mm:ss}.");
            if (!_gameStarted)
            {
                if (LauncherTheme.SyncAppearance(LauncherFolder)) _view?.RefreshTheme();
                _view?.RefreshSafeArea();
            }
        }
        if (what == NotificationApplicationPaused && _gameStarted) _entry!.FlushSaves();
    }

    public override void _ExitTree()
    {
        _stop.Cancel();
        // Leave any lobby while the connection is still there, so other players see us go.
        _lobbies?.Dispose();
        _login?.Dispose();
    }
}
