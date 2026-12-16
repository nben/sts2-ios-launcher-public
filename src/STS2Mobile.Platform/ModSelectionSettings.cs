using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace STS2Mobile.Platform;

/// <summary>Which Steam Workshop item, and which upload of it, an installed mod came from.</summary>
/// <param name="Updated">When the item was last updated on the Workshop at download, in Unix seconds.</param>
/// <param name="Manifest">The upload's files on Steam's content servers, compared on an update check.</param>
public sealed record ModWorkshopRecord(ulong Item, uint Updated, ulong Manifest);

/// <summary>
/// The player's choices for imported mods, read when the game is prepared: which are turned off, and which mods came from the Steam
/// Workshop.
/// Ids that are not installed are ignored.
/// </summary>
public sealed class ModSelectionSettings
{
    public const string FileName = "mods-state.json";

    public static readonly ModSelectionSettings Empty = new([], new Dictionary<string, ModWorkshopRecord>());

    private ModSelectionSettings(IEnumerable<string> disabledIds, IReadOnlyDictionary<string, ModWorkshopRecord> workshop)
    {
        DisabledIds = disabledIds.ToHashSet(StringComparer.Ordinal);
        Workshop = workshop;
    }

    public IReadOnlySet<string> DisabledIds { get; }

    /// <summary>The mods downloaded from the Steam Workshop, by mod id.</summary>
    public IReadOnlyDictionary<string, ModWorkshopRecord> Workshop { get; }

    public bool IsEnabled(string id) => !DisabledIds.Contains(id);

    public ModSelectionSettings WithEnabled(string id, bool enabled) =>
        new(enabled ? DisabledIds.Where(other => other != id) : DisabledIds.Append(id), Workshop);

    public ModSelectionSettings WithDisabledIds(IEnumerable<string> disabledIds) => new(disabledIds, Workshop);

    public ModSelectionSettings Added(string id, ModWorkshopRecord? workshop = null) => Added([id], workshop);

    /// <summary>
    /// A replaced mod keeps its switch. A mod added from a zip is no longer the Workshop item it may have come from, so update checks
    /// leave it alone. Mods added from a Workshop item replace that item's earlier records, so a mod an update no longer brings stays
    /// installed as if added from a zip.
    /// </summary>
    public ModSelectionSettings Added(IReadOnlyList<string> ids, ModWorkshopRecord? workshop = null)
    {
        var records = Workshop.Where(pair => !ids.Contains(pair.Key) && pair.Value.Item != workshop?.Item).ToDictionary(StringComparer.Ordinal);
        if (workshop != null)
            foreach (string id in ids) records[id] = workshop;
        return new(DisabledIds, records);
    }

    /// <summary>A deleted mod is forgotten, so adding it again starts it on. The other mods its Workshop item brought lose
    /// their records too: the item is only on this iPhone while all of its mods are, so a download of it brings them back.</summary>
    public ModSelectionSettings Removed(string id)
    {
        ulong? item = Workshop.TryGetValue(id, out var record) ? record.Item : null;
        return new(DisabledIds.Where(other => other != id),
            Workshop.Where(pair => pair.Key != id && pair.Value.Item != item).ToDictionary(StringComparer.Ordinal));
    }

    /// <summary>A missing file means every mod is on. A damaged one also does, since only the app writes it and always whole.</summary>
    public static ModSelectionSettings Read(string launcherFolder)
    {
        string path = Path.Combine(launcherFolder, FileName);
        try
        {
            if (!File.Exists(path)) return Empty;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return new(Ids(document.RootElement, "disabled"), WorkshopRecords(document.RootElement));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return Empty;
        }
    }

    public void Write(string launcherFolder)
    {
        Directory.CreateDirectory(launcherFolder);
        string path = Path.Combine(launcherFolder, FileName), partial = path + ".partial";
        var document = new JsonObject
        {
            ["disabled"] = new JsonArray(DisabledIds.Order(StringComparer.Ordinal).Select(id => (JsonNode)id).ToArray()),
            ["workshop"] = new JsonObject(Workshop.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)new JsonObject
            {
                ["item"] = pair.Value.Item.ToString(CultureInfo.InvariantCulture),
                ["updated"] = pair.Value.Updated,
                ["manifest"] = pair.Value.Manifest.ToString(CultureInfo.InvariantCulture),
            }))),
        };
        File.WriteAllText(partial, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        File.Move(partial, path, overwrite: true);
    }

    /// <summary>A record that does not read whole is dropped: that mod is then treated as added from a zip.</summary>
    private static Dictionary<string, ModWorkshopRecord> WorkshopRecords(JsonElement root)
    {
        var records = new Dictionary<string, ModWorkshopRecord>(StringComparer.Ordinal);
        if (!root.TryGetProperty("workshop", out var list) || list.ValueKind != JsonValueKind.Object) return records;
        foreach (var entry in list.EnumerateObject())
        {
            var record = entry.Value;
            if (ModFiles.IsValidId(entry.Name) && record.ValueKind == JsonValueKind.Object
                && record.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.String
                && ulong.TryParse(item.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong itemId)
                && record.TryGetProperty("updated", out var updated) && updated.ValueKind == JsonValueKind.Number && updated.TryGetUInt32(out uint time)
                && record.TryGetProperty("manifest", out var manifest) && manifest.ValueKind == JsonValueKind.String
                && ulong.TryParse(manifest.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong manifestId))
                records[entry.Name] = new ModWorkshopRecord(itemId, time, manifestId);
        }
        return records;
    }

    private static IEnumerable<string> Ids(JsonElement root, string name) =>
        root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.String).Select(id => id.GetString()!).Where(ModFiles.IsValidId).ToArray()
            : [];
}
