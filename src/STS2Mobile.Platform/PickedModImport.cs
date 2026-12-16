namespace STS2Mobile.Platform;

/// <summary>
/// What the launcher's Mods screen and the game's Mods screen share when the player adds a mod, as a zip from Files or Open In or as a
/// Steam Workshop download: installing it with <see cref="ModPackageImport"/>, asking each time the install needs the player's
/// agreement, and deleting the zip's copy after.
/// </summary>
public static class PickedModImport
{
    /// <summary>
    /// Installs <paramref name="archive"/>, asking through <paramref name="ask"/> whenever the install needs agreement first (a mod with
    /// code, or one that replaces a mod already here), with that result's message; a zip that holds several mods is asked about once.
    /// Null when the player said no. The install runs off the caller's thread and everything after it, <paramref name="ask"/> included,
    /// back on the caller's context.
    /// </summary>
    public static Task<ModImportResult?> InstallAsync(string archive, string inputsDirectory, Func<ModImportResult, Task<bool>> ask) =>
        InstallAsync(archive, inputsDirectory, ask, RelayPermissions.Device);

    internal static Task<ModImportResult?> InstallAsync(string archive, string inputsDirectory, Func<ModImportResult, Task<bool>> ask,
        IRelayPermissions permissions) =>
        AskingAsync((replace, code, relays) => ModPackageImport.Install(archive, inputsDirectory, replace, code, relays, permissions), ask);

    /// <summary>
    /// Installs an unpacked mod folder, such as a Steam Workshop download, asking the same way. An update the player has already agreed
    /// to (<paramref name="source"/> names the mods it updates) is not asked again about replacing those mods, and their code only when
    /// it has something the installed copy's code did not; a relay host it brings still is, and so is replacing any other installed mod.
    /// </summary>
    public static Task<ModImportResult?> InstallFolderAsync(string folder, string inputsDirectory, Func<ModImportResult, Task<bool>> ask, ModPackageSource source) =>
        InstallFolderAsync(folder, inputsDirectory, ask, source, RelayPermissions.Device);

    internal static Task<ModImportResult?> InstallFolderAsync(string folder, string inputsDirectory, Func<ModImportResult, Task<bool>> ask, ModPackageSource source,
        IRelayPermissions permissions) =>
        AskingAsync((replace, code, relays) => ModPackageImport.InstallFromDirectory(folder, inputsDirectory, replace, code, relays, permissions, source: source),
            ask);

    private static async Task<ModImportResult?> AskingAsync(Func<bool, bool, IReadOnlyCollection<RelayDecision>, ModImportResult> install,
        Func<ModImportResult, Task<bool>> ask)
    {
        bool code = false, replace = false;
        var relays = new List<RelayDecision>();
        var result = await Task.Run(() => install(replace, code, relays));
        while (result.Status is ModImportStatus.NeedsCodeConfirmation or ModImportStatus.NeedsReplaceConfirmation or ModImportStatus.NeedsRelayConfirmation)
        {
            bool allow = await ask(result);
            if (result.Status == ModImportStatus.NeedsRelayConfirmation) relays.Add(new(result.Ids[0], result.RelayHost!, allow));
            else if (!allow) return null;
            else if (result.Status == ModImportStatus.NeedsCodeConfirmation) code = true;
            else replace = true;
            result = await Task.Run(() => install(replace, code, relays));
        }
        return result;
    }

    /// <summary>
    /// Deletes the copy of the zip the Files picker or Open In handed over, which is in the app's temporary folder. A file anywhere else is never
    /// deleted. Returns why the copy could not be deleted, or null.
    /// </summary>
    public static string? Discard(string archive) => Discard(archive, Path.GetTempPath());

    internal static string? Discard(string archive, string temporaryFolder)
    {
        try
        {
            // The separator keeps a sibling such as "tmp-other" from passing for "tmp".
            string folder = Path.GetFullPath(temporaryFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(archive);
            if (full.StartsWith(folder, StringComparison.Ordinal) && File.Exists(full)) File.Delete(full);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return error.Message;
        }
    }
}
