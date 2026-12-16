using SteamKit2;
using SteamKit2.Authentication;
using STS2Mobile.Steam.Abstractions;
using STS2Mobile.Steam.Auth;
using STS2Mobile.Steam.Connection;

namespace STS2Mobile.Launcher;

/// <summary>
/// Steam sign-in and ownership verification for the launcher. Only the account name and a refresh token
/// are stored, in protected storage, and, once Steam has confirmed the account owns the game, its Steam
/// ID and Steam name. The token is read only when something connects to Steam. A password is handed
/// straight to SteamKit, which encrypts it for Steam; it is never stored or logged here.
/// </summary>
public sealed class SteamLoginSession : IDisposable
{
    private const string DeviceName = "STS2 Mobile";
    private const int ConnectAttempts = 3;
    private const string UnnamedPlayer = "Player";
    private static readonly TimeSpan RevokeTimeout = TimeSpan.FromSeconds(30);
    private readonly SteamCredentialStore _credentials;
    private readonly ILogger _logger;
    private readonly Func<string, string, CancellationToken, Task> _revoke;
    private SteamConnection? _connection;

    /// <summary>Steam is about to be asked whether the account owns the game. May be raised on any thread.</summary>
    public event Action? VerifyingOwnership;

    public SteamLoginSession(string dataDirectory, ISecureStorage secure, ITokenVault vault, ILogger logger) : this(dataDirectory, secure, vault, logger, null) { }

    /// <param name="revoke">Asks Steam to revoke a refresh token, given the account name and the token. Tests stand in for Steam here.</param>
    internal SteamLoginSession(string dataDirectory, ISecureStorage secure, ITokenVault vault, ILogger logger, Func<string, string, CancellationToken, Task>? revoke)
    {
        _logger = logger;
        _revoke = revoke ?? RevokeWithSteamAsync;
        Directory.CreateDirectory(dataDirectory);
        _credentials = new SteamCredentialStore(dataDirectory, secure, vault, logger);
        _credentials.Load();
    }

    /// <summary>
    /// The connection on the stored sign-in. Made here without connecting when nothing has connected yet in this launch (a Play that
    /// needed no Steam): it reads the token and connects when first used, for example by a lobby.
    /// </summary>
    public SteamConnection Connection => _connection ??= _credentials.HasCredentials
        ? new SteamConnection(_credentials.AccountName!, ReadRefreshToken, _logger)
        : throw new InvalidOperationException("Not signed in.");

    /// <summary>Blocks while the player answers a Face ID or passcode prompt, so it runs off the UI thread.</summary>
    private string ReadRefreshToken() => _credentials.ReadRefreshToken()
        ?? throw new SteamTokenUnavailableException();

    /// <summary>Before the game starts: closes this launch's connection and forgets its copy of the refresh token.</summary>
    public void ReleaseRefreshToken()
    {
        Dispose();
        _credentials.DropRefreshToken();
    }

    /// <summary>
    /// Before the game starts with Steam lobbies: releases the token as <see cref="ReleaseRefreshToken"/> does and makes the game's
    /// connection, unconnected. It reads the token from its file when a lobby first needs Steam, and the store keeps no copy of it.
    /// </summary>
    /// <param name="signInOnce">The connection drops the token too when its first sign-in ends and never reads it again, so once it
    /// is lost Steam is unavailable until a new connection is made.</param>
    public SteamConnection ConnectionForGame(bool signInOnce)
    {
        ReleaseRefreshToken();
        return _connection = new SteamConnection(AccountName, OpenRefreshToken, _logger, signInOnce);
    }

    /// <summary>
    /// Signs <paramref name="connection"/>, from <see cref="ConnectionForGame"/>, in now, off the calling thread. When that fails or is
    /// cancelled the connection is closed and dropped, so the launcher's next Steam request makes a new one that reads the token again
    /// instead of one whose single sign-in is spent.
    /// </summary>
    public async Task SignInForGameAsync(SteamConnection connection, CancellationToken cancellationToken)
    {
        // No ConfigureAwait(false): the release runs back on the caller's thread, which owns this session's connection.
        try { await Task.Run(() => connection.SignIn(cancellationToken), cancellationToken).WaitAsync(cancellationToken); }
        catch
        {
            ReleaseRefreshToken();
            throw;
        }
    }

    private string OpenRefreshToken() => _credentials.OpenRefreshToken() ?? throw new SteamTokenUnavailableException();

    /// <summary>The player wants Face ID, Touch ID or the passcode asked for before Steam is used. On unless they turned it off.</summary>
    public bool LockToken => _credentials.LockToken;

    /// <summary>The stored token does ask before it is read; false where the device has no passcode.</summary>
    public bool TokenLocked => _credentials.TokenLocked;

    /// <summary>Stores the token again, locked or not. Reading it first may ask the player to unlock it. False when it could not be done.</summary>
    public Task<bool> SetTokenLockAsync(bool lockToken, CancellationToken cancellationToken) =>
        Task.Run(() => _credentials.SetTokenLock(lockToken), cancellationToken);

    /// <summary>Silently tries to lock a token that the player wants locked but was stored unlocked (for example before a passcode was set).</summary>
    public Task<bool> TryRelockTokenAsync(CancellationToken cancellationToken) =>
        Task.Run(_credentials.TryRelockToken, cancellationToken);

    /// <summary>The account's Steam ID: the one kept when Steam confirmed the sign-in owns the game, so no connection is needed.</summary>
    public ulong SteamId => _credentials.SteamId ?? LiveSteamId ?? throw new InvalidOperationException("No authenticated Steam ID.");

    private ulong? LiveSteamId => _connection?.Client.SteamID?.ConvertToUInt64() is > 0 and var id ? id : null;

    public string AccountName => _credentials.AccountName ?? throw new InvalidOperationException("Not signed in.");

    /// <summary>
    /// The name the game shows for the local player: the account's Steam name, as other players see it, from this launch's connection
    /// or as stored at the last one, or a placeholder if Steam has never sent it. Never the account name, which is half of the sign-in.
    /// </summary>
    public string PlayerName => _connection?.PersonaName ?? _credentials.PersonaName ?? UnnamedPlayer;

    public bool HasStoredCredentials => _credentials.HasCredentials;

    /// <summary>
    /// The stored sign-in has passed Steam's ownership check, so Play and the game's own start check need no connection: the game on
    /// this iPhone could only be downloaded after that check. Signing out, or a later check that fails, ends it.
    /// </summary>
    public bool OwnershipConfirmed => _credentials.OwnershipConfirmed;

    /// <summary>What Play does before the game starts: nothing once ownership is confirmed, otherwise connects and verifies once.</summary>
    public Task PrepareToPlayAsync(CancellationToken cancellationToken) =>
        OwnershipConfirmed ? Task.CompletedTask : ConnectAndVerifyAsync(cancellationToken);

    /// <summary>
    /// For players who have Steam on a second device to scan the challenge.
    /// <paramref name="displayChallenge"/> receives the challenge each time Steam issues or rotates
    /// it and may be called from a background thread.
    /// </summary>
    public async Task SignInQrAsync(Action<string> displayChallenge, CancellationToken cancellationToken)
    {
        using (var steam = new SteamSignInClient())
        {
            await steam.EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            QrAuthSession session = await steam.Client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails
            {
                DeviceFriendlyName = DeviceName,
                IsPersistentSession = true
            }).WaitAsync(cancellationToken).ConfigureAwait(false);
            session.ChallengeURLChanged = () => displayChallenge(session.ChallengeURL);
            displayChallenge(session.ChallengeURL);
            AuthPollResult result = await WaitForApprovalAsync(session, steam, cancellationToken).ConfigureAwait(false);
            Retain(result);
        }
        await ConnectAndVerifyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The flow that works on a single phone: Steam Guard completes through <paramref name="guard"/>,
    /// where the player approves in the Steam app or types its code.
    /// </summary>
    public async Task SignInWithPasswordAsync(string accountName, string password, ISteamGuardPrompt guard, CancellationToken cancellationToken)
    {
        using (var steam = new SteamSignInClient())
        {
            await steam.EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var authenticator = new SteamGuardAuthenticator(guard);
            CredentialsAuthSession session = await steam.Client.Authentication.BeginAuthSessionViaCredentialsAsync(new AuthSessionDetails
            {
                Username = accountName,
                Password = password,
                Authenticator = authenticator,
                DeviceFriendlyName = DeviceName,
                IsPersistentSession = true
            }).WaitAsync(cancellationToken).ConfigureAwait(false);
            AuthPollResult result;
            try
            {
                result = await session.PollingWaitForResultAsync(cancellationToken).ConfigureAwait(false);
            }
            // Once the player's part is done, an interrupted wait only means iOS suspended the launcher
            // while they were in the Steam app. Keep polling the same session rather than starting over.
            catch (Exception error) when (authenticator.Submitted && IsInterruptedWait(error, cancellationToken))
            {
                result = await WaitForApprovalAsync(session, steam, cancellationToken).ConfigureAwait(false);
            }
            Retain(result);
        }
        await ConnectAndVerifyAsync(cancellationToken).ConfigureAwait(false);
    }

    private void Retain(AuthPollResult result)
    {
        // Only the account name and refresh token are kept. Steam's Guard data is not: nothing reads it, as a stored sign-in renews with the token alone.
        // A new sign-in replaces any Steam ID kept for the last one, so it plays without Steam only after its own ownership check.
        if (!_credentials.Save(result.AccountName, result.RefreshToken))
            throw new InvalidOperationException("Could not retain Steam authentication securely.");
    }

    private static bool IsInterruptedWait(Exception error, CancellationToken cancellationToken) =>
        error is OperationCanceledException or AsyncJobFailedException or TimeoutException && !cancellationToken.IsCancellationRequested;

    private static async Task<AuthPollResult> WaitForApprovalAsync(AuthSession session, SteamSignInClient steam, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await steam.EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
                if (await session.PollAuthSessionStatusAsync().ConfigureAwait(false) is { } result) return result;
            }
            // A poll that timed out or lost its connection is expected when iOS suspends the launcher
            // while the player approves in the Steam app. The challenge stays valid, so poll again.
            // An expired or rejected challenge surfaces as AuthenticationException and ends the attempt.
            catch (Exception error) when (IsInterruptedWait(error, cancellationToken)) { }
            await Task.Delay(session.PollingInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<bool> VerifyOwnershipAsync(CancellationToken cancellationToken) =>
        OwnershipVerifier.VerifyAsync(Connection).WaitAsync(cancellationToken);

    public async Task ConnectAndVerifyAsync(CancellationToken cancellationToken)
    {
        if (!_credentials.HasCredentials) throw new InvalidOperationException("Steam sign-in required.");
        // Reuse an already-connected verified session in the same launch so back-to-back Cloud/Workshop actions
        // do not drop the socket or re-prompt for Face ID.
        if (_connection is { IsConnected: true } && _credentials.OwnershipConfirmed) return;
        VerifyingOwnership?.Invoke();
        bool owns;
        for (int attempt = 1; ; attempt++)
        {
            _connection?.Dispose();
            _connection = new SteamConnection(_credentials.AccountName!, ReadRefreshToken, _logger);
            try
            {
                // The connection's first sign-in blocks its caller; keep it off the UI thread.
                // Connecting can hold that thread for its whole timeout, and Back should not wait for it.
                owns = await Task.Run(() => VerifyOwnershipAsync(cancellationToken), cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
                break;
            }
            // A server that does not answer says nothing about the account or the network: the next connection tries another.
            catch (TimeoutException) when (attempt < ConnectAttempts)
            {
                _logger.Info("Connection", "Steam did not answer; retrying");
            }
            // Steam sometimes answers a valid sign-in by sending the client to another of its servers.
            // That says nothing about the account, so it is retried instead of shown as a failure.
            catch (SteamLoginFailedException busy) when (IsServerBusy(busy.Result) && attempt < ConnectAttempts)
            {
                _logger.Info("Connection", "Steam asked for another server (" + busy.Result + "); retrying");
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
        }
        if (!owns)
        {
            // For example a refund: this sign-in no longer starts the game without asking Steam.
            _credentials.ForgetOwnership();
            throw new UnauthorizedAccessException("The signed-in Steam account does not own Slay the Spire 2.");
        }
        ulong steamId = LiveSteamId ?? throw new InvalidOperationException("Steam did not provide an authenticated account identity.");
        // Kept with the sign-in, so from now on Play and the game's own check need no connection, and the game gets the same identity offline.
        if (!_credentials.RecordOwnership(steamId, _connection!.PersonaName))
            _logger.Warn("Ownership", "Confirmed ownership could not be stored; the next launch asks Steam again");
    }

    /// <summary>
    /// Signs out of Steam on this device: asks Steam to revoke the stored refresh token, then forgets the sign-in here whatever Steam
    /// answered, or after <see cref="RevokeTimeout"/> without an answer. The game and the saves are not touched.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting for Steam; the sign-in is still forgotten here.</param>
    public async Task<SignOutResult> SignOutAsync(CancellationToken cancellationToken)
    {
        // Another connection signed in with the same token could be what Steam ends first.
        Dispose();
        bool revoked = false;
        if (_credentials.HasCredentials)
        {
            try
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                wait.CancelAfter(RevokeTimeout);
                string token = await Task.Run(ReadRefreshToken, wait.Token).ConfigureAwait(false);
                await _revoke(_credentials.AccountName!, token, wait.Token).ConfigureAwait(false);
                revoked = true;
            }
            catch (Exception error)
            {
                _logger.Warn("SignOut", "Steam did not confirm revoking the sign-in", error);
            }
        }
        bool forgotten = _credentials.Delete();
        _logger.Info("SignOut", $"Signed out (revoked={revoked}, forgotten={forgotten})");
        return new SignOutResult(revoked, forgotten);
    }

    /// <summary>A connection of its own, signed in with the token one last time. It is closed once the request ends, even after the wait gives up.</summary>
    private async Task RevokeWithSteamAsync(string accountName, string refreshToken, CancellationToken cancellationToken)
    {
        var connection = new SteamConnection(accountName, refreshToken, _logger);
        // Connecting blocks its caller, so it runs off the UI thread.
        Task revoke = Task.Run(connection.RevokeRefreshTokenAsync);
        _ = revoke.ContinueWith(_ => connection.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        await revoke.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Results that mean "this server cannot take you now", never "this account is refused".</summary>
    public static bool IsServerBusy(EResult result) => result is EResult.TryAnotherCM or EResult.ServiceUnavailable;

    public void Dispose() { _connection?.Dispose(); _connection = null; }
}
