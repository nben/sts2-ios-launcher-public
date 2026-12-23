using System.Globalization;
using STS2Mobile.GamePatcher;

namespace STS2Mobile.Launcher;

/// <summary>What the player reads about getting the game: plain sentences that say what happened to their files and what to do.</summary>
public static class GameInstallMessages
{
    public const string ChooseVersion = "Which version do you want?\nStable is the regular Steam release. Beta has changes being tested. Saves do not always move between them.";
    public const string StableLabel = "Stable version";
    public const string BetaLabel = "Beta version";
    public const string UntestedChecked = "This build has not been tested with this app, but its code was checked first: every change the game needs fits it, and it has everything the app's code uses.";
    public const string BetaToStable = "Saves made in the beta may not open in Stable.";
    private const double Gigabyte = 1_000_000_000;

    public static string KeptOn(string device = "iPhone") => $"Your saves and Steam sign-in stay on this {device}.";

    public static string UntestedOn(string device = "iPhone") =>
        $"This build has not been tested with this app. The app patches it on this {device} after the download, and if a change the game needs cannot be made to this build, it tells you then.";

    public static string Gb(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / Gigabyte:0.0} GB");

    public static string Mb(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, bytes / 1_000_000)} MB");

    /// <summary>The branch as the player knows it: Stable or Beta.</summary>
    public static string Name(string branch) => branch == GameInstaller.BetaBranch ? "Beta" : "Stable";

    /// <summary>Which build, and whether this app has tested it: "v0.115.0, tested" or "build 23811903, untested".</summary>
    public static string Describe(GameVersionCheck check) => check.Profile is { } profile
        ? $"v{profile.Version}, tested"
        : check.Build is { BuildId: > 0 } build ? $"build {build.BuildId}, untested" : "untested";

    /// <summary>Why this version cannot be used, with nothing changed.</summary>
    public static string Problem(GameVersionCheck check, string name, string device = "iPhone") => check.Problem switch
    {
        GameVersionProblem.NotEnoughSpace => $"The {name} version needs {Gb(check.RequiredBytes)} free and this {device} has {Gb(check.AvailableBytes)}, so nothing was downloaded or deleted.\nFree up some space and try again.",
        GameVersionProblem.CannotRun => $"{CannotRun(check, name)} Only its code was fetched to check that, and nothing else was downloaded or deleted.",
        _ => $"Steam has no {name} version for this account, so nothing was downloaded or deleted.",
    };

    /// <summary>The same for neither version, which leaves the player nothing to choose.</summary>
    public static string NeitherUsable(GameVersionCheck normal, GameVersionCheck beta, string device = "iPhone") =>
        Short(normal, "Stable", device) + "\n" + Short(beta, "Beta", device) + "\n"
        + (normal.CodeChecked || beta.CodeChecked ? "Only code was fetched for the check, and nothing else was downloaded or deleted." : "Nothing was downloaded or deleted.");

    /// <summary>Asked before anything is deleted or fetched.</summary>
    /// <param name="installed">The installed game, when this replaces it; null when there is none, or only part of a download.</param>
    /// <param name="other">The version that cannot be used, when that is why the player is not choosing. Null when they chose.</param>
    public static string Confirm(GameVersionCheck check, long downloadBytes, bool replacesGame, InstalledBuild? installed = null, GameVersionCheck? other = null, string? otherName = null, string device = "iPhone")
    {
        string name = Name(check.Build!.Branch);
        string what = $"{Describe(check)}, {Gb(downloadBytes)}";
        string first = replacesGame
            ? $"This deletes the game on this {device}{(installed == null ? "" : " (" + Describe(installed) + ")")}, then downloads Steam's {name} version ({what})."
            : $"Download Steam's {name} version ({what})?";
        var lines = new List<string> { first };
        if (other != null) lines.Add(Short(other, otherName!, device));
        if (IsSwitch(installed, check.Build.Branch))
            lines.Add((installed!.Branch == GameInstaller.BetaBranch && check.Build.Branch == GameInstaller.NormalBranch ? BetaToStable + " " : "")
                + "Your saves are copied to a backup before anything is deleted.");
        if (!check.Tested) lines.Add(UntestedNote(check, device));
        if (LeftOutNote(check) is { } leftOut) lines.Add(leftOut);
        lines.Add($"Setting it up needs {Gb(check.RequiredBytes)} free for a while. {KeptOn(device)}");
        return string.Join("\n", lines);
    }

    /// <summary>The installed game came from the other branch, so replacing it is a switch, and the saves are backed up first.</summary>
    public static bool IsSwitch(InstalledBuild? installed, string branch) => installed is { Branch.Length: > 0 } && installed.Branch != branch;

    /// <summary>The installed game, as the version screen and the confirmations name it: "v0.115.0, Beta, tested".</summary>
    public static string Describe(InstalledBuild installed)
    {
        string branch = InstalledBuild.BranchName(installed.Branch);
        return $"v{installed.Version}{(branch.Length > 0 ? ", " + branch : "")}, {(installed.Tested ? "tested" : "untested")}";
    }

    /// <param name="gameBytes">What deleting frees, or null for a download under way, whose partial files have their final length but not that much on disk.</param>
    public static string ConfirmDelete(long? gameBytes, string device = "iPhone") => gameBytes is { } bytes
        ? $"Delete the game from this {device}? That frees {Gb(bytes)}.\n{KeptOn(device)} Playing again means downloading it again."
        : $"Delete what was downloaded so far?\n{KeptOn(device)} Playing means downloading the game from the start.";

    public static string DeletedOn(string device = "iPhone") => $"The game was deleted. {KeptOn(device)}";

    /// <summary>The result the player sees once every file is in.</summary>
    /// <param name="version">The game's version, from the release information the download brought.</param>
    /// <param name="backup">Where the saves were copied before a switch, or null.</param>
    public static Notice Downloaded(GameVersionCheck check, string version, long downloadBytes, string? backup = null, string device = "iPhone") => Notice.Success("Download complete",
        $"Steam's {Name(check.Build!.Branch)} version (v{version}, {(check.Tested ? "tested" : "untested")}, {Gb(downloadBytes)}) came from Steam and every file was checked. "
        + (backup == null ? "" : "Your saves were copied to a backup first. ")
        + $"Next the app prepares it for this {device}, once.");

    /// <summary>The result the player sees when a download stopped or never started; <paramref name="why"/> says which and what to do.</summary>
    public static Notice NotDownloaded(string why) => Notice.Failure("Not downloaded", why);

    public static Notice DeletedNoticeFor(string device = "iPhone") => Notice.Success("Game deleted", DeletedOn(device));

    /// <summary>The saves could not be copied, so nothing was deleted and the switch did not start.</summary>
    public static string BackupFailed(Exception error) =>
        $"Your saves could not be copied to a backup ({error.GetType().Name}), so nothing was downloaded or deleted.\nFree up some space and try again.";

    /// <summary>While an untested build's code is fetched and checked, before the choice or the confirmation.</summary>
    public static string CheckingCode(string name, long codeBytes) =>
        $"Checking Steam's {name} version with this app.\nOnly its code comes first ({Mb(codeBytes)}), to see that it runs before the whole game is downloaded.";

    public static string Progress(long doneBytes, long totalBytes) =>
        $"Downloading {Gb(doneBytes).Replace(' ', '\u00a0')} of {Gb(totalBytes).Replace(' ', '\u00a0')}\nIf you leave the app, the download resumes when you come back.";

    /// <summary>Why a download stopped. <see cref="IOException"/> 28 is the system's "no space left on device".</summary>
    public static string Failure(Exception error, string device = "iPhone")
    {
        string rest = "\nWhat it already fetched is kept. " + KeptOn(device);
        return error switch
        {
            IOException { HResult: 28 } => $"This {device} ran out of space, so the download stopped." + rest,
            UnauthorizedAccessException => "Steam refused the download (" + error.Message + ").",
            InvalidDataException => "The downloaded game was not what this app expects (" + error.Message + ").",
            _ when IsNetwork(error) => "The download stopped because Steam could not be reached. Check the connection and try again." + rest,
            _ => "Something went wrong and the download stopped (" + error.GetType().Name + "). Try again." + rest,
        };
    }

    /// <summary>
    /// A failure of the connection itself: no route, a dropped socket or Steam connection, or a request that timed out. The player going back
    /// never reaches <see cref="Failure"/>, so a cancellation here is a timeout.
    /// </summary>
    private static bool IsNetwork(Exception error) =>
        error is HttpRequestException or TimeoutException or System.Net.Sockets.SocketException or OperationCanceledException or SteamKit2.AsyncJobFailedException;

    /// <summary>What the confirmation says about an untested build: checked before the download when it was, and what it plays without.</summary>
    public static string UntestedNote(GameVersionCheck check, string device = "iPhone") => !check.CodeChecked ? UntestedOn(device)
        : check.Skipped is { Count: > 0 } skipped
            ? $"This build has not been tested with this app, but its code was checked first: it runs, and plays without: {string.Join("; ", skipped)}."
            : UntestedChecked;

    /// <summary>The built-in mods the game would start without on this build, each with why, or null when it fits them all.</summary>
    public static string? LeftOutNote(GameVersionCheck check) => check.LeftOut is { Count: > 0 } mods
        ? string.Join("\n", mods.Select(mod => $"{mod.Name} does not fit this build, so the game would start without it: {mod.Reason}."))
        : null;

    private static string CannotRun(GameVersionCheck check, string name) => $"Steam's {name} version ({Describe(check)}) cannot run with this app: {check.Reason}.";

    private static string Short(GameVersionCheck check, string name, string device) => check.Problem switch
    {
        GameVersionProblem.NotEnoughSpace => $"The {name} version needs {Gb(check.RequiredBytes)} free and this {device} has {Gb(check.AvailableBytes)}.",
        GameVersionProblem.CannotRun => CannotRun(check, name),
        _ => $"Steam has no {name} version for this account.",
    };
}
