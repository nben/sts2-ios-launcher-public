using STS2Mobile.ModApi;

namespace STS2Mobile.Platform;

/// <summary>
/// What the game's patched platform calls reach on the phone (src/STS2Mobile.GamePatcher). The launcher
/// binds the signed-in account here before the game starts.
/// </summary>
public static class RuntimeServices
{
    private const string UnknownPlayerName = "[unknown]";
    private static Func<Task<bool>>? _verifyOwnership;
    private static ulong _steamId;
    private static string? _displayName;
    private static Action? _progressLoaded;

    public static void BindOwnershipVerifier(Func<Task<bool>> verifyOwnership)
    {
        ArgumentNullException.ThrowIfNull(verifyOwnership);
        if (Interlocked.CompareExchange(ref _verifyOwnership, verifyOwnership, null) != null)
            throw new InvalidOperationException("An ownership verifier is already bound.");
    }

    /// <summary>
    /// The game's own start check (NGame.InitializePlatform). The launcher answers it from the stored sign-in, which has passed Steam's
    /// ownership check, so it needs no connection and the game starts offline too.
    /// </summary>
    public static async Task<bool> RequireOwnershipAsync()
    {
        var verifier = _verifyOwnership ?? throw new InvalidOperationException("Steam sign-in and ownership verification are required.");
        if (!await verifier().ConfigureAwait(false))
            throw new UnauthorizedAccessException("This Steam account does not own Slay the Spire 2.");
        return true;
    }

    public static void BindAccount(ulong steamId, string displayName)
    {
        if (steamId == 0 || string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("Authenticated account required.");
        if (_steamId != 0) throw new InvalidOperationException("An account is already bound.");
        _steamId = steamId;
        _displayName = displayName;
    }

    /// <summary>
    /// The phone's services for imported multiplayer mods, bound with the account: Steam lobbies on the signed-in account, or none
    /// in a launch with code mods whose player did not choose Steam multiplayer, so that <see cref="Multiplayer.Lobbies"/> stays null.
    /// </summary>
    public static void BindLobbies(ISteamLobbies? lobbies)
    {
        if (lobbies != null) Multiplayer.BindLobbies(lobbies);
        Multiplayer.ProfilePrompt = RequestSteamProfile;
        Multiplayer.Voice = new PhoneVoiceDevice();
    }

    private static unsafe bool RequestSteamProfile(ulong steamId)
    {
        var prompt = (delegate* unmanaged<ulong, int>)NativeExports.Find("sts2_request_steam_profile");
        return prompt != null && prompt(steamId) != 0;
    }

    /// <summary>The game did not start, so the next attempt can bind again, perhaps with another account.</summary>
    public static void Unbind()
    {
        Volatile.Write(ref _verifyOwnership, null);
        Multiplayer.UnbindLobbies();
        Multiplayer.ProfilePrompt = null;
        Multiplayer.Voice = null;
        Volatile.Write(ref _progressLoaded, null);
        _steamId = 0;
        _displayName = null;
    }

    /// <summary>Runs <paramref name="action"/> the first time the game has read the player's progress, before its main menu.</summary>
    public static void WhenProgressLoaded(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Volatile.Write(ref _progressLoaded, action);
    }

    /// <summary>
    /// The game has read the player's progress (patched in at the end of <c>SaveManager.InitProgressData</c>) and has not drawn its main
    /// menu yet, so a change to the progress made by the action given to <see cref="WhenProgressLoaded"/> is what the menu shows.
    /// </summary>
    public static void ProgressLoaded() => Interlocked.Exchange(ref _progressLoaded, null)?.Invoke();

    public static ulong GetLocalPlayerId() => _steamId != 0 ? _steamId : throw new InvalidOperationException("Steam account not bound.");

    /// <summary>
    /// The account's own name for the local player, a lobby member's Steam name for another player in a lobby we are in, and
    /// Steam's placeholder for anyone else.
    /// </summary>
    public static string GetPlayerName(ulong playerId) =>
        playerId == GetLocalPlayerId() ? _displayName! : Multiplayer.Lobbies?.MemberName(playerId) ?? UnknownPlayerName;

    /// <summary>
    /// The game waits on this before reading saves. Saves move to and from Steam Cloud only when the
    /// player asks in the launcher, never from the game, so there is nothing left to do.
    /// </summary>
    public static Task SynchronizeCloudAsync() => Task.CompletedTask;

    /// <summary>
    /// The game's feedback form would upload zipped logs and a screenshot; it reports a failed send instead.
    /// </summary>
    public static Task<bool> RejectFeedbackUploadAsync() => Task.FromResult(false);

    /// <summary>The game's external links are refused: a browser would reach hosts outside the app's network policy.</summary>
    public static void RejectExternalLink(string url) => throw new NotSupportedException("External links are not opened: a browser would leave the app's network policy.");
}
