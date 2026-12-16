using System.Text.Json;

namespace STS2Mobile.Platform;

public sealed record ModDependency(string Id, string? MinVersion);

/// <summary>What the game's loader reads from a mod's manifest to decide whether and when to load it.</summary>
public sealed record ModManifestInfo(string Id, string Name, string? Version, IReadOnlyList<ModDependency> Dependencies, string? MinGameVersion)
{
    /// <summary>Reads a manifest whose id was already checked. Dependencies may be ids (the old form the game still reads) or
    /// objects with an <c>id</c> and an optional <c>min_version</c>.</summary>
    public static ModManifestInfo Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        string id = Text(root, "id") ?? throw new InvalidDataException("The manifest has no usable id.");
        var dependencies = new List<ModDependency>();
        if (root.TryGetProperty("dependencies", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } plain) dependencies.Add(new(plain, null));
                else if (entry.ValueKind == JsonValueKind.Object && Text(entry, "id") is { Length: > 0 } dependency) dependencies.Add(new(dependency, Text(entry, "min_version")));
            }
        string name = Text(root, "name") is { } given && !string.IsNullOrWhiteSpace(given) ? given : id;
        return new(id, name, Text(root, "version"), dependencies, Text(root, "min_game_version"));
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public enum ModIssueKind { MissingDependency, DisabledDependency, DependencyTooOld, NeedsNewerGame, DependencyLoop }

/// <summary>Something that stops the game's loader from loading a mod that is on.</summary>
public sealed record ModIssue(string ModId, ModIssueKind Kind, string Text);

/// <summary>
/// The checks the game's loader makes when it starts (dependencies, their versions, the game version), made in the launcher
/// first so the player can fix them before the game starts.
/// </summary>
public static class ModDiagnostics
{
    /// <param name="mods">Every imported mod whose manifest could be read, on or off.</param>
    /// <param name="gameVersion">The installed game's version, or null when it is not known.</param>
    public static IReadOnlyList<ModIssue> Check(IReadOnlyList<ModManifestInfo> mods, IReadOnlySet<string> disabled, string? gameVersion)
    {
        var byId = mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var on = mods.Where(mod => !disabled.Contains(mod.Id)).ToArray();
        var issues = new List<ModIssue>();
        foreach (var mod in on)
        {
            foreach (var dependency in mod.Dependencies)
            {
                if (!byId.TryGetValue(dependency.Id, out var installed))
                    issues.Add(new(mod.Id, ModIssueKind.MissingDependency, $"Needs {dependency.Id}, which is not installed."));
                else if (disabled.Contains(dependency.Id))
                    issues.Add(new(mod.Id, ModIssueKind.DisabledDependency, $"Needs {installed.Name}, which is turned off."));
                else if (dependency.MinVersion != null && !AtLeast(installed.Version, dependency.MinVersion))
                    issues.Add(new(mod.Id, ModIssueKind.DependencyTooOld,
                        $"Needs {installed.Name} {dependency.MinVersion} or later; the installed one is {installed.Version ?? "unversioned"}."));
            }
            if (mod.MinGameVersion != null && gameVersion != null && !AtLeast(gameVersion, mod.MinGameVersion))
                issues.Add(new(mod.Id, ModIssueKind.NeedsNewerGame, Read(mod.MinGameVersion) == null
                    ? $"Its minimum game version ({mod.MinGameVersion}) cannot be read, so the game will not load it."
                    : $"Needs game version {mod.MinGameVersion} or later; this game is {gameVersion}."));
        }
        var looped = Looped(on);
        foreach (string id in looped)
            issues.Add(new(id, ModIssueKind.DependencyLoop, $"Is in or waits on a dependency loop ({string.Join(", ", looped)}), so the game will not load it."));
        return issues;
    }

    /// <summary>The turned-off mods once <paramref name="id"/> and every installed mod it needs, directly or through another, are on.</summary>
    public static IReadOnlySet<string> EnableRequiredDependencies(IReadOnlyList<ModManifestInfo> mods, IReadOnlySet<string> disabled, string id)
    {
        var byId = mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var result = disabled.ToHashSet(StringComparer.Ordinal);
        var pending = new Stack<string>([id]);
        while (pending.TryPop(out string? next))
        {
            result.Remove(next);
            if (!byId.TryGetValue(next, out var mod)) continue;
            foreach (var dependency in mod.Dependencies)
                if (byId.ContainsKey(dependency.Id) && result.Contains(dependency.Id)) pending.Push(dependency.Id);
        }
        return result;
    }

    /// <summary>The mods in or waiting on a dependency loop, by id: the game's loader orders every other mod after the mods it needs.</summary>
    private static IReadOnlyList<string> Looped(IReadOnlyList<ModManifestInfo> mods)
    {
        var ids = mods.Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        var waiting = mods.ToDictionary(mod => mod.Id, mod => mod.Dependencies.Select(d => d.Id).Where(ids.Contains).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        var dependents = mods.SelectMany(mod => mod.Dependencies.Select(d => d.Id).Where(ids.Contains).Distinct(StringComparer.Ordinal).Select(d => (Needed: d, By: mod.Id)))
            .ToLookup(pair => pair.Needed, pair => pair.By, StringComparer.Ordinal);
        var ready = new Queue<string>(waiting.Where(pair => pair.Value == 0).Select(pair => pair.Key));
        var placed = new HashSet<string>(StringComparer.Ordinal);
        while (ready.TryDequeue(out string? next))
        {
            placed.Add(next);
            foreach (string dependent in dependents[next])
                if (--waiting[dependent] == 0) ready.Enqueue(dependent);
        }
        return ids.Except(placed).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary><paramref name="version"/> is at least <paramref name="minimum"/>. A version that cannot be read is never enough,
    /// as the game's loader refuses it.</summary>
    private static bool AtLeast(string? version, string minimum) => version != null && Compare(version, minimum) is >= 0;

    /// <summary>Compares two semantic versions (an optional leading v, a pre-release before its release), or null when one cannot be read.</summary>
    internal static int? Compare(string a, string b)
    {
        if (Read(a) is not { } left || Read(b) is not { } right) return null;
        for (int i = 0; i < 3; i++)
            if (left.Numbers[i] != right.Numbers[i]) return left.Numbers[i].CompareTo(right.Numbers[i]);
        if (left.Pre == right.Pre) return 0;
        if (left.Pre == null) return 1;
        if (right.Pre == null) return -1;
        return StringComparer.Ordinal.Compare(left.Pre, right.Pre);
    }

    private static (int[] Numbers, string? Pre)? Read(string version)
    {
        string text = version.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        int plus = text.IndexOf('+');
        if (plus >= 0) text = text[..plus];
        int dash = text.IndexOf('-');
        string? pre = dash >= 0 ? text[(dash + 1)..] : null;
        string[] parts = (dash >= 0 ? text[..dash] : text).Split('.');
        if (parts.Length is < 1 or > 3 || pre is "") return null;
        var numbers = new int[3];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, null, out numbers[i])) return null;
        return (numbers, pre);
    }
}
