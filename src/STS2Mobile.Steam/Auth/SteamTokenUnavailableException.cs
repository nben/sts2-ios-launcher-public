namespace STS2Mobile.Steam.Auth;

/// <summary>
/// The stored refresh token could not be used. With an inner exception, it was not unlocked: the player did not answer the Face ID or
/// passcode prompt, or the Keychain failed. Without one, it is gone and the player has to sign in again.
/// </summary>
public sealed class SteamTokenUnavailableException(Exception? notUnlocked = null)
    : Exception(notUnlocked == null ? "The stored Steam sign-in can no longer be read." : "The stored Steam sign-in was not unlocked.", notUnlocked);
