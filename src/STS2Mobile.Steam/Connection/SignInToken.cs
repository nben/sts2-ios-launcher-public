namespace STS2Mobile.Steam.Connection;

/// <summary>
/// The refresh token a connection signs in with. An ordinary connection reads it once and keeps it for its reconnects. One that signs
/// in once (a launch with code mods and Steam multiplayer) drops it when its first sign-in ends, accepted or not, and never reads it
/// again: that sign-in happens before the game starts, so the connection holds no reference to it while a mod runs, a mod cannot make the
/// connection read it, and no unlock prompt during play is the app's.
/// </summary>
internal sealed class SignInToken(Func<string> read, bool signInOnce)
{
    private readonly object _gate = new();
    private string? _token;
    private bool _ended;

    public bool SignsInOnce => signInOnce;

    public bool InHand => Volatile.Read(ref _token) != null;

    /// <summary>May wait for the player to unlock the token. A read that fails is tried again by the next call.</summary>
    public string Get()
    {
        lock (_gate)
        {
            if (_ended) throw new SteamSignInEndedException();
            return _token ??= read();
        }
    }

    /// <summary>A sign-in attempt with the token is over.</summary>
    public void SignInEnded()
    {
        if (!signInOnce) return;
        lock (_gate)
        {
            _token = null;
            _ended = true;
        }
    }
}
