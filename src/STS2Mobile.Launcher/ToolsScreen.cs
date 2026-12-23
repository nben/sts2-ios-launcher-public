namespace STS2Mobile.Launcher;

/// <summary>Where Unlock all stands on the Tools screen.</summary>
public enum UnlockAllState
{
    /// <summary>The player can queue it.</summary>
    Offered,
    /// <summary>Queued: the game applies it when it starts next.</summary>
    Queued,
    /// <summary>The game on this iPhone was prepared without what Unlock all needs.</summary>
    Unavailable,
}

/// <summary>
/// What the player reads on the Tools screen: storage breakdown, shader cache reset, Save backups shortcut,
/// Share game log, and Unlock all (the game's own <c>unlock all</c> console command, queued here and applied
/// when the game starts next). The labels are also what <c>STS2_AUTO_TAP</c> presses.
/// </summary>
public static class ToolsScreen
{
    public const string Heading = "Tools";
    public const string UnlockLabel = "Unlock all";
    public const string ConfirmLabel = "Back up and unlock all";
    public const string KeepLabel = "Cancel";
    public const string CancelQueuedLabel = "Cancel Unlock all";
    public const string Working = "Copying your saves to a backup...";
    public const string ClearShaderCacheLabel = "Clear shader cache";
    public const string ClearShaderCacheWorking = "Clearing shader cache...";
    public const string ShareGameLogLabel = "Share game log";

    public static string ClearShaderCacheQuestionFor(string device = "iPhone") =>
        $"Clear the shader cache on this {device}?\nYou will need to close and reopen the app. Preparing effects for the installed game takes a few minutes.";

    public static string ShaderCacheCleared(string freedSize) =>
        $"Shader cache cleared. Freed {freedSize}. Close and reopen the app to prepare effects for the installed game.";

    private const string What = "Unlock all changes the profile you start the game with. With mods on, it changes your separate Modded saves. You keep runs in progress.\n\n"
        + "The game's unlock all command marks every card, relic, potion, monster, event and act as discovered. It reveals every epoch on the timeline and opens every ascension.";

    /// <summary>Send is the one way the unlocks reach another device's game.</summary>
    public const string CloudWarning = "To keep your computer's progress, do not press Send to Steam Cloud after this. Sending replaces the saves in Steam Cloud with these.";

    public static string QuestionFor(string device = "iPhone") =>
        $"Unlock everything the next time the game starts?\n\nThe game cannot undo Unlock all. The app backs up your saves on this {device} first.\n\nSteam Cloud stays as it is unless you press Send. " + CloudWarning;

    public static string Status(UnlockAllState state, string device = "iPhone") => state switch
    {
        UnlockAllState.Queued => "The game will apply Unlock all before the main menu next time it starts. Cancel it here to play without it.\n\n" + CloudWarning,
        UnlockAllState.Unavailable => $"The app can't run Unlock all with the game version on this {device}.\n\n" + What,
        _ => What + $"\n\nThe app backs up your saves on this {device} first.\n\n" + CloudWarning,
    };

    /// <summary>The home screen row's value.</summary>
    public static string RowValue(bool queued) => queued ? "Unlock all queued" : "";

    public static Notice Queued(string? backup) => Notice.Success("Unlock all queued",
        (backup == null ? "There were no saves to back up." : $"Your saves are backed up in {Path.GetFileName(backup)}.") + " Unlock all is applied when the game starts next.");

    public static Notice NotQueued(Exception error) => Notice.Failure("Unlock all not queued",
        "Your saves could not be backed up, or Unlock all could not be noted for the next start (" + error.GetType().Name + "). Nothing was changed.");

    public static readonly Notice Cancelled = Notice.Success("Unlock all cancelled", "The game starts without it. Cancelling does not delete backups.");

    public static readonly Notice NotCancelled = Notice.Failure("Unlock all still queued", "It could not be cancelled. Try again.");
}
