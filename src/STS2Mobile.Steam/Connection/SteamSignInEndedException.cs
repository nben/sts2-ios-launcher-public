namespace STS2Mobile.Steam.Connection;

/// <summary>
/// A connection that signs in once is no longer signed in, and does not read the token to sign in again. Steam stays unavailable
/// through it; the launcher makes a new connection the next time the player presses Play.
/// </summary>
public sealed class SteamSignInEndedException()
    : Exception("Steam multiplayer has ended for this launch: the connection to Steam was lost. Close the app and open it again to go online.");
