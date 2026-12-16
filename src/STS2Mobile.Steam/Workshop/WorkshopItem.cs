using SteamKit2;
using SteamKit2.Internal;

namespace STS2Mobile.Steam.Workshop;

/// <summary>One upload of a Workshop item that its author marked for a range of the game's Steam branches.</summary>
/// <param name="MinBranch">The oldest branch it is for; empty means every branch up to <paramref name="MaxBranch"/>.</param>
/// <param name="MaxBranch">The newest branch it is for; empty means every branch from <paramref name="MinBranch"/> on.</param>
/// <param name="Manifest">Its files on Steam's content servers.</param>
public sealed record WorkshopSnapshot(uint Timestamp, string MinBranch, string MaxBranch, ulong Manifest);

/// <summary>What the launcher shows and downloads of one Steam Workshop item.</summary>
/// <param name="Creator">The Steam account that published it.</param>
/// <param name="Summary">Steam's short description.</param>
/// <param name="TimeUpdated">The latest upload, in Unix seconds.</param>
/// <param name="Bytes">The latest upload's size.</param>
/// <param name="Manifest">The latest upload's files on Steam's content servers, or 0 when it has none there.</param>
/// <param name="Required">The items it needs, which Steam lists as its children.</param>
/// <param name="Snapshots">Uploads its author marked for game branches; empty when every upload is for every branch.</param>
/// <param name="Problem">Why it cannot be downloaded, or null.</param>
public sealed record WorkshopItem(ulong Id, string Title, ulong Creator, string Summary, uint TimeUpdated, ulong Bytes, ulong Manifest,
    IReadOnlyList<ulong> Required, IReadOnlyList<WorkshopSnapshot> Snapshots, string? Problem)
{
    // EWorkshopFileType: a community item, as opposed to a collection, guide, artwork or screenshot.
    private const uint CommunityItem = 0;

    internal static WorkshopItem From(PublishedFileDetails details, uint appId)
    {
        string title = string.IsNullOrWhiteSpace(details.title) ? "Workshop item " + details.publishedfileid : details.title.Trim();
        var snapshots = details.author_snapshots.Select(snapshot =>
            new WorkshopSnapshot(snapshot.timestamp, snapshot.game_branch_min ?? "", snapshot.game_branch_max ?? "", snapshot.manifestid)).ToList();
        var required = details.children.Where(child => child.file_type == CommunityItem).OrderBy(child => child.sortorder)
            .Select(child => child.publishedfileid).Distinct().ToList();
        return new WorkshopItem(details.publishedfileid, title, details.creator, details.short_description?.Trim() ?? "", details.time_updated, details.file_size,
            details.hcontent_file, required, snapshots, ProblemWith(details, title, appId, snapshots));
    }

    private static string? ProblemWith(PublishedFileDetails details, string title, uint appId, List<WorkshopSnapshot> snapshots)
    {
        if ((EResult)details.result != EResult.OK) return $"Steam has no Workshop item {details.publishedfileid} that this account can see ({(EResult)details.result}).";
        if (details.consumer_appid != appId) return title + " is not a Slay the Spire 2 item.";
        if (details.banned) return title + " was removed from the Workshop.";
        if (details.file_type != CommunityItem) return title + " is not a mod: it is a collection, guide or other Workshop page.";
        // An older kind of upload is a single file on a host outside Steam's content servers, which NETWORK.md does not allow.
        if (details.hcontent_file == 0 && snapshots.Count == 0)
            return string.IsNullOrEmpty(details.file_url) ? title + " has no files." : title + " is stored where this app does not download from.";
        return null;
    }

    /// <summary>
    /// The upload for <paramref name="branch"/>, the way Steam picks one: the newest upload marked for a range of branches that
    /// includes it, or 0 when none is. <paramref name="branchesOldestFirst"/> places the branches a range names.
    /// </summary>
    public ulong ManifestFor(string branch, IReadOnlyList<string> branchesOldestFirst)
    {
        if (Snapshots.Count == 0) return Manifest;
        var candidates = Snapshots.ToList();
        // Steam may list only the marked uploads; the latest one is then for every branch.
        if (Manifest != 0 && candidates.All(snapshot => snapshot.Manifest != Manifest)) candidates.Add(new WorkshopSnapshot(TimeUpdated, "", "", Manifest));
        int at = Index(branch, branchesOldestFirst);
        return candidates.Where(snapshot => NoNewerThanBranch(snapshot.MinBranch) && NoOlderThanBranch(snapshot.MaxBranch))
            .OrderByDescending(snapshot => snapshot.Timestamp).Select(snapshot => snapshot.Manifest).FirstOrDefault();

        bool NoNewerThanBranch(string min) => min.Length == 0 || min == branch || (at >= 0 && Index(min, branchesOldestFirst) is >= 0 and var index && index <= at);
        bool NoOlderThanBranch(string max) => max.Length == 0 || max == branch || (at >= 0 && Index(max, branchesOldestFirst) is >= 0 and var index && index >= at);
    }

    private static int Index(string branch, IReadOnlyList<string> branches)
    {
        for (int index = 0; index < branches.Count; index++)
            if (branches[index] == branch) return index;
        return -1;
    }
}
