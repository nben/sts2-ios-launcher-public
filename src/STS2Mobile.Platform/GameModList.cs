using System.Text.Json;

namespace STS2Mobile.Platform;

/// <summary>
/// The game's own per-mod list from its Settings &gt; Mods screen, kept in <c>steam/&lt;account&gt;/settings.save</c> as
/// <c>mod_settings.mod_list</c>. The game's loader leaves a mod Disabled when an entry with its id and source says
/// <c>is_enabled: false</c>; a mod with no entry is on. The launcher only reads it: the game's tickboxes stay the game's.
/// </summary>
public static class GameModList
{
    public const string SettingsFile = "settings.save";
    // The launcher publishes every mod to the game's mods folder, the source the game records as this.
    private const string ModsFolderSource = "mods_directory";

    /// <summary>The ids the game will leave off, or none when the account has no settings yet or they cannot be read.</summary>
    public static IReadOnlySet<string> OffInGame(string userRoot, string account)
    {
        string path = Path.Combine(userRoot, "steam", account, SettingsFile);
        try
        {
            if (!File.Exists(path)) return new HashSet<string>();
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("mod_settings", out var settings) || !settings.TryGetProperty("mod_list", out var list)
                || list.ValueKind != JsonValueKind.Array) return new HashSet<string>();
            return list.EnumerateArray()
                .Where(entry => entry.TryGetProperty("is_enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False
                    && entry.TryGetProperty("source", out var source) && source.GetString() == ModsFolderSource
                    && entry.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                .Select(entry => entry.GetProperty("id").GetString()!)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return new HashSet<string>();
        }
    }
}
