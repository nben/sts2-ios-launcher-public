namespace STS2Mobile.Steam.Workshop;

/// <summary>One upload of a Workshop item to download.</summary>
public sealed record WorkshopDownload(WorkshopItem Item, ulong Manifest);

/// <summary>
/// What one Download brings in: the items the chosen one needs that are not on this iPhone yet, then the item itself, each with its
/// upload for the player's game branch. A plan that cannot be carried out whole says why and downloads nothing.
/// </summary>
/// <param name="Downloads">Needed items first, the chosen item last; empty when <paramref name="Refusal"/> is set.</param>
public sealed record WorkshopDownloadPlan(IReadOnlyList<WorkshopDownload> Downloads, string? Refusal)
{
    /// <summary>How many of the downloads are items the chosen one needs.</summary>
    public int RequiredCount => Math.Max(Downloads.Count - 1, 0);

    /// <param name="withRequired">The item and what it needs, as <see cref="WorkshopClient.WithRequiredAsync"/> returns them: the item last.</param>
    /// <param name="installed">The Workshop items already on this iPhone.</param>
    /// <param name="branchName">The branch as the player knows it, for the refusal.</param>
    public static WorkshopDownloadPlan For(IReadOnlyList<WorkshopItem> withRequired, IReadOnlySet<ulong> installed, string branch, string branchName,
        WorkshopAppInfo app)
    {
        var chosen = withRequired[^1];
        var downloads = new List<WorkshopDownload>();
        foreach (var item in withRequired)
        {
            if (item != chosen && installed.Contains(item.Id)) continue;
            if (item.Problem != null)
                return Refused(item == chosen ? item.Problem : $"{chosen.Title} needs {item.Title}, which cannot be downloaded: {item.Problem}");
            ulong manifest = item.ManifestFor(branch, app.BranchesOldestFirst);
            if (manifest == 0)
                return Refused(item == chosen ? $"{item.Title} has no upload for the {branchName} game." : $"{chosen.Title} needs {item.Title}, which has no upload for the {branchName} game.");
            downloads.Add(new WorkshopDownload(item, manifest));
        }
        return new WorkshopDownloadPlan(downloads, null);
    }

    private static WorkshopDownloadPlan Refused(string why) => new([], why);
}
