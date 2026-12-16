using STS2Mobile.Platform;

namespace STS2Mobile.GamePatcher;

/// <summary>
/// The player's imported mods, checked before a launch with mods. They are never woven into the game: the game's loader loads each
/// code mod from its own folder as its author shipped it, and the app's Harmony patches the game while it runs.
/// </summary>
public static class ImportedModFolder
{
    /// <summary>The ids of the code mods that are on. A folder the loader must not be given throws <see cref="InvalidDataException"/>:
    /// an invalid or reserved id, a manifest that names another id, or a code mod whose files are missing.</summary>
    public static IReadOnlyList<string> CodeModsOn(string folder, ModSelectionSettings? selection = null)
    {
        selection ??= ModSelectionSettings.Empty;
        ModPackageImport.Recover(folder);
        if (!Directory.Exists(folder)) return [];
        var code = new List<string>();
        foreach (string directory in Directory.GetDirectories(folder).Order(StringComparer.Ordinal))
        {
            string id = Path.GetFileName(directory);
            // Atomic imports may leave a temporary folder after an interrupted copy.
            if (id.StartsWith('.')) continue;
            if (!ModFiles.IsValidId(id)) throw new InvalidDataException("Invalid imported mod id: " + id);
            if (!selection.IsEnabled(id)) continue;
            if (ModPackageImport.IsReservedId(id)
                || GameLayout.Files.Any(file => Path.GetFileName(file.GamePath).Equals(id + ".dll", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"{id}: this assembly name is reserved by the game or app.");
            var (manifestId, hasDll, hasPack) = ModPackageImport.ReadManifest(File.ReadAllText(Path.Combine(directory, id + ".json")));
            if (manifestId != id) throw new InvalidDataException($"{id}: the manifest names another id.");
            if (!hasDll) continue;
            foreach (string name in hasPack ? [id + ".dll", ModPackageImport.PreparedPack] : new[] { id + ".dll" })
                if (!File.Exists(Path.Combine(directory, name))) throw new InvalidDataException($"{id}: {name} is missing.");
            code.Add(id);
        }
        return code;
    }
}
