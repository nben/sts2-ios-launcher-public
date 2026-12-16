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

    private const string What = "Unlock all marks every card, relic, potion, monster, event and act as discovered, reveals every epoch on the timeline and opens every ascension, as the game's own unlock all command does. It changes the save profile the game opens with; with mods on, that is the game's separate saves for mods. Runs in progress are kept.";

    /// <summary>Send is the one way the unlocks reach another device's game.</summary>
    public const string CloudWarning = "If you play on a computer too and want to keep its progress, do not press Send to Steam Cloud after this: Send would replace the saves in Steam Cloud with these.";

    public static string QuestionFor(string device = "iPhone") =>
        $"Unlock everything when the game starts next?\nYour saves are copied to a backup on this {device} first. The game cannot undo Unlock all, and your progress in Steam Cloud stays as it is unless you press Send.\n" + CloudWarning;

    public static string Status(UnlockAllState state, string device = "iPhone") => state switch
    {
        UnlockAllState.Queued => "Unlock all is queued: the game applies it when it starts next, before its main menu. Your saves were backed up first. Cancel it here to play without it.\n" + CloudWarning,
        UnlockAllState.Unavailable => What + $"\nThe game version on this {device} does not have the unlock all command this app runs, so Unlock all is not offered.",
        _ => What + $"\nYour saves are copied to a backup on this {device} first.\n" + CloudWarning,
    };

    /// <summary>The home screen row's value.</summary>
    public static string RowValue(bool queued) => queued ? "Unlock all queued" : "";

    public static Notice Queued(string? backup) => Notice.Success("Unlock all queued",
        (backup == null ? "There were no saves to back up." : $"Your saves are backed up in {Path.GetFileName(backup)}.") + " Unlock all is applied when the game starts next.");

    public static Notice NotQueued(Exception error) => Notice.Failure("Unlock all not queued",
        "Your saves could not be backed up, or Unlock all could not be noted for the next start (" + error.GetType().Name + "). Nothing was changed.");

    public static readonly Notice Cancelled = Notice.Success("Unlock all cancelled", "The game starts without it. The backup of your saves is kept.");

    public static readonly Notice NotCancelled = Notice.Failure("Unlock all still queued", "It could not be cancelled. Try again.");
}
