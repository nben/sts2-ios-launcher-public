namespace STS2Mobile.Launcher;

/// <summary>What the Steam account screen says about locking the stored sign-in with Face ID, Touch ID or the passcode.</summary>
public static class SteamAccount
{
    public const string Working = "Changing the lock on the Steam sign-in...";
    public const string NotChanged = "The lock on the Steam sign-in was not changed. Try again.";

    public static string NoPasscodeFor(string device = "iPhone") =>
        $"This {device} has no passcode, so the Steam sign-in cannot be locked. Set a passcode in Settings, then turn the lock on again.";

    public static string LockButton(bool lockToken) => lockToken ? "Turn off the Face ID or passcode lock" : "Turn on the Face ID or passcode lock";

    public static string Describe(bool lockToken, bool tokenLocked, string device = "iPhone") => (lockToken, tokenLocked) switch
    {
        (true, true) => "The app asks for Face ID or your passcode before using Steam, such as downloads, Workshop, or Steam Cloud. Offline play does not prompt.",
        (true, false) => $"Set a passcode in Settings on this {device} to lock your Steam sign-in.",
        _ => "Steam downloads, Workshop, and Steam Cloud connect without prompting.",
    };
}
