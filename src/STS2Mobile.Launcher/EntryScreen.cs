namespace STS2Mobile.Launcher;

/// <summary>Which first screen the launcher shows: nothing goes to Steam until the player chooses on it.</summary>
public enum EntryKind
{
    /// <summary>No stored sign-in: the ways to sign in.</summary>
    SignIn,
    /// <summary>Signed in, with no game to play: the way to get one.</summary>
    GetGame,
    /// <summary>Signed in, with a game: Play, and a row for each thing the player can look after.</summary>
    Home,
}

/// <summary>Where things stand when the launcher shows its first screen.</summary>
/// <param name="SignedIn">A sign-in is stored on this iPhone.</param>
/// <param name="AccountName">The stored sign-in's account name, if known.</param>
/// <param name="NoGameReason">Why there is no game to play, or null when there is one.</param>
/// <param name="DownloadUnderWay">A download was started and has not finished, so it can carry on.</param>
/// <param name="InstalledVersion">The game version on this iPhone, as the player knows it, or null.</param>
/// <param name="InstalledBranch">Stable or Beta, if known.</param>
/// <param name="UpdateAvailable">Steam's build of that branch, as the version screen last saw it, is another one.</param>
/// <param name="OwnershipConfirmed">The stored sign-in has passed Steam's ownership check, so Play needs no connection.</param>
/// <param name="ModChangesPending">Mod changes were saved that the game does not have yet.</param>
/// <param name="UnlockAllQueued">Unlock all is queued for the next game start, from the Tools screen.</param>
/// <param name="AppVersion">The app's own version, where iOS says it.</param>
/// <param name="CodeModsOn">The game Play starts loads mods with code.</param>
/// <param name="SteamMultiplayer">The player chose Steam multiplayer for this launch, which only a launch with code mods asks.</param>
/// <param name="ModChangesNeedReopen">Play cannot prepare the pending mod changes, so they wait for the app to open again.</param>
public sealed record LauncherFacts(bool SignedIn, string? AccountName, string? NoGameReason, bool DownloadUnderWay, string? InstalledVersion,
    string? InstalledBranch = null, bool UpdateAvailable = false, bool ModsEnabled = false, bool OwnershipConfirmed = false, bool ModChangesPending = false,
    bool UnlockAllQueued = false, string? AppVersion = null, bool CodeModsOn = false, bool SteamMultiplayer = false, string Device = "iPhone",
    bool ModChangesNeedReopen = false);

/// <summary>One row of the home screen: what it is about, and how that stands now. The label is also the button the row is.</summary>
public sealed record HomeRow(string Label, string Value);

/// <summary>What the first screen says and offers, decided here so the view only draws it.</summary>
/// <param name="Status">The sentence under the heading.</param>
/// <param name="PrimaryAction">The label of the button at the bottom.</param>
/// <param name="Rows">The home screen's rows, top to bottom; empty on the other screens.</param>
/// <param name="OfferSignInAgain">The last attempt failed and the stored sign-in may be why, so another sign-in is offered.</param>
/// <param name="OfferGameVersion">The game version screen is reachable from here.</param>
/// <param name="SteamMultiplayer">The home screen's Steam multiplayer choice for this launch, or null where it is not offered.</param>
public sealed record EntryScreen(EntryKind Kind, string Heading, string Status, string PrimaryAction, IReadOnlyList<HomeRow> Rows, bool OfferSignInAgain, bool OfferGameVersion,
    bool? SteamMultiplayer = null)
{
    public const string DownloadUnderWay = "The download stopped before it finished.\nIt carries on from where it was.";

    public static string WelcomeText(string device = "iPhone") => $"Sign in to Steam to verify that you own the game.\nThis app keeps its saves in its own {device} sandbox.";
    public static string WelcomeNoGameText(string device = "iPhone") => $"Sign in to Steam to download the game you own.\nThis app holds none of it, and keeps its saves in its own {device} sandbox.";
    public static string NoGameText(string device = "iPhone") => $"The game is not on this {device} yet.";
    public static string ReadyText(string device = "iPhone") => $"The game is on this {device}. Nothing is sent to Steam until you press Play.";
    public static string ReadyOfflineText(string device = "iPhone") => $"The game is on this {device}. Play needs no connection to Steam, so it works offline too.";

    public const string GameVersionRow = "Game version";
    public const string CloudSavesRow = "Cloud saves";
    public const string AccountRow = "Steam account";
    public const string ModsRow = "Mods";
    public const string SettingsRow = "Settings";
    public const string ToolsRow = "Tools";
    public const string AboutRow = "About";

    /// <summary>The first screen for <paramref name="facts"/>.</summary>
    /// <param name="message">Said instead of the usual sentence, for example why the last attempt stopped.</param>
    /// <param name="failed">The message is why the last attempt failed.</param>
    public static EntryScreen For(LauncherFacts facts, string? message = null, bool failed = false)
    {
        string device = facts.Device;
        if (!facts.SignedIn)
            return new(EntryKind.SignIn, "Sign in to Steam", message ?? (facts.NoGameReason == null ? WelcomeText(device) : WelcomeNoGameText(device)), "", [], false, false);
        if (facts.NoGameReason != null)
        {
            string status = message ?? (facts.DownloadUnderWay ? DownloadUnderWay : facts.NoGameReason);
            string action = facts.DownloadUnderWay ? "Continue the download" : "Download the game";
            return new(EntryKind.GetGame, "Get the game", status, action, [], failed, facts.DownloadUnderWay);
        }
        HomeRow[] rows =
        [
            new(GameVersionRow, facts.UpdateAvailable ? "Update available"
                : facts.InstalledVersion is { } version ? "v" + version + (string.IsNullOrEmpty(facts.InstalledBranch) ? "" : " " + facts.InstalledBranch) : $"On this {device}"),
            new(CloudSavesRow, ""),
            new(AccountRow, facts.AccountName ?? "Signed in"),
            new(ModsRow, facts.ModChangesPending ? (facts.ModChangesNeedReopen ? "Changes apply after reopening" : "Changes apply at Play") : facts.ModsEnabled ? "On" : "Off"),
            new(SettingsRow, ""),
            new(ToolsRow, ToolsScreen.RowValue(facts.UnlockAllQueued)),
            new(AboutRow, facts.AppVersion ?? ""),
        ];
        return new(EntryKind.Home, "Slay the Spire 2", message ?? (facts.OwnershipConfirmed ? ReadyOfflineText(device) : ReadyText(device)), "Play", rows, failed, true,
            facts.CodeModsOn ? facts.SteamMultiplayer : null);
    }
}
