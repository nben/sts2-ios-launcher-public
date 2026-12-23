namespace STS2Mobile.Platform;

/// <summary>An imported mod as the Mods screen lists it.</summary>
/// <param name="Status">Its switch and preparation for this launch or the next start; a prepared mod can still fail in the game.</param>
/// <param name="On">The mod's own switch: a mod that is off is neither woven nor published.</param>
/// <param name="Issues">What would stop the game's loader from loading it, for a mod that is on.</param>
/// <param name="LastStart">What the last start with mods did with it, when that start included it.</param>
/// <param name="OffInGame">On here but off in the game's own Settings &gt; Mods list, so the game's loader skips it.</param>
public sealed record ModLibraryItem(string Id, string Name, string Status, bool Refused = false, bool On = true, bool HasCode = false,
    IReadOnlyList<ModIssue>? Issues = null, ModStartLine? LastStart = null, bool OffInGame = false)
{
    public IReadOnlyList<ModIssue> Issues { get; init; } = Issues ?? [];
}

public static class ModLibrary
{
    /// <param name="enabled">The mods switch this launch was started with.</param>
    /// <param name="prepared">This launch's preparation included the mods.</param>
    /// <param name="changed">Mods added, deleted or switched since this launch's preparation: they change when the game next starts.</param>
    /// <param name="gameVersion">The installed game's version, for the mods' minimum game versions.</param>
    /// <param name="lastStart">What the last start with mods did with each mod.</param>
    /// <param name="offInGame">The mods the game's own list has off (<see cref="GameModList"/>).</param>
    public static IReadOnlyList<ModLibraryItem> Read(string inputsDirectory, ModSelectionSettings selection, bool enabled, bool prepared,
        IReadOnlySet<string>? changed = null, string? gameVersion = null, ModStartRecord? lastStart = null, IReadOnlySet<string>? offInGame = null)
    {
        var read = ReadAll(inputsDirectory);
        var manifests = read.Select(item => item.Manifest).OfType<ModManifestInfo>().ToArray();
        var issues = ModDiagnostics.Check(manifests, selection.DisabledIds, gameVersion).ToLookup(issue => issue.ModId, StringComparer.Ordinal);
        return read.Select(item =>
        {
            if (item.Manifest is not { } manifest) return new ModLibraryItem(item.Id, item.Id, item.Problem!, Refused: true, On: selection.IsEnabled(item.Id));
            bool on = selection.IsEnabled(item.Id), waiting = changed?.Contains(item.Id) == true;
            string status = (on, waiting) switch
            {
                (false, true) => "Off when the game next starts",
                (false, false) => "Off",
                (true, true) => "On when the game next starts",
                _ => !enabled ? "Off for this launch" : prepared ? "Prepared for this launch" : "Waiting for preparation",
            };
            return new ModLibraryItem(item.Id, manifest.Name, status, On: on, HasCode: item.HasCode, Issues: issues[item.Id].ToArray(),
                LastStart: lastStart?.Line(item.Id), OffInGame: on && offInGame?.Contains(item.Id) == true);
        }).ToArray();
    }

    /// <summary>A mod with code (a DLL, or scripts in its pack) is on, so a launch with mods runs code that has the app's access, the Steam
    /// sign-in included.</summary>
    public static bool AnyCodeOn(string inputsDirectory, ModSelectionSettings selection) =>
        ReadAll(inputsDirectory).Any(item => item.HasCode && selection.IsEnabled(item.Id));

    /// <summary>The manifests of the imported mods that can be read, for the dependency checks and their fixes.</summary>
    public static IReadOnlyList<ModManifestInfo> Manifests(string inputsDirectory) =>
        ReadAll(inputsDirectory).Select(item => item.Manifest).OfType<ModManifestInfo>().ToArray();

    private static (string Id, ModManifestInfo? Manifest, bool HasCode, string? Problem)[] ReadAll(string inputsDirectory) =>
        !Directory.Exists(inputsDirectory) ? []
            : Directory.EnumerateDirectories(inputsDirectory).Order(StringComparer.Ordinal).Select(Path.GetFileName).OfType<string>().Where(ModFiles.IsValidId)
                .Select(id => ReadItem(Path.Combine(inputsDirectory, id), id)).ToArray();

    private static (string Id, ModManifestInfo? Manifest, bool HasCode, string? Problem) ReadItem(string folder, string id)
    {
        try
        {
            string manifest = File.ReadAllText(Path.Combine(folder, id + ".json"));
            var info = ModPackageImport.ReadManifest(manifest);
            if (info.Id != id) throw new InvalidDataException("The manifest names a different mod.");
            if (info.HasDll && !File.Exists(Path.Combine(folder, id + ".dll")))
                throw new InvalidDataException("The mod's code file is missing. Import its zip again.");
            if (info.HasPack && !File.Exists(Path.Combine(folder, ModPackageImport.PreparedPack)))
                throw new InvalidDataException("The mod's prepared pack is missing. Import its zip again.");
            return (id, ModManifestInfo.Parse(manifest), ModPackageImport.HasCode(folder, info.HasDll, info.HasPack), null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            return (id, null, false, error is System.Text.Json.JsonException ? "The manifest could not be read. Import its zip again." : error.Message);
        }
    }
}
