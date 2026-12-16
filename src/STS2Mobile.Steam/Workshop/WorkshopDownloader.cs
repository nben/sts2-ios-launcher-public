using SteamKit2;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Depot;

namespace STS2Mobile.Steam.Workshop;

/// <summary>
/// Downloads one upload of a Workshop item into a folder, from Steam's content servers the way the game's own files come
/// (<see cref="SteamDepot"/>, so <c>NETWORK.md</c> holds), each chunk and file checked against Steam's hashes. The folder is then
/// installed by the same importer as a zip, which decides what of it is kept.
/// </summary>
public static class WorkshopDownloader
{
    // The importer's own limits, applied here before anything is downloaded.
    public const int MaxFiles = 1024;
    public const long MaxBytes = 1L << 30;
    // Uploads are not on a game branch; DepotDownloader asks with this one too.
    private const string ManifestBranch = "public";

    public static async Task DownloadAsync(SteamConnection connection, uint appId, WorkshopAppInfo app, ulong manifest, string folder,
        Action<long, long>? progress, CancellationToken cancellationToken)
    {
        using var depot = await SteamDepot.OpenAsync(connection, appId, app.Depot, manifest, ManifestBranch, cancellationToken).ConfigureAwait(false);
        await new DepotDownload(depot, Files(depot.Manifest, folder), progress).RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where each file of the upload goes under <paramref name="folder"/>. Folders come with their files.</summary>
    internal static List<DepotFile> Files(DepotManifest manifest, string folder)
    {
        var entries = manifest.Files ?? [];
        if (entries.Count > MaxFiles) throw new InvalidDataException("The Workshop item has too many files for one mod.");
        var files = new List<DepotFile>();
        ulong bytes = 0;
        const ulong maxBytes = (ulong)MaxBytes;
        foreach (var entry in entries)
        {
            string path = entry.FileName.Replace('\\', '/');
            if (entry.Flags.HasFlag(EDepotFileFlag.Symlink) || !string.IsNullOrEmpty(entry.LinkTarget))
                throw new InvalidDataException($"The Workshop item contains a link ({path}).");
            if (path.StartsWith('/') || path.Contains(':') || path.Contains('\0') || path.Split('/').Any(part => part is ".." or "." or ""))
                throw new InvalidDataException($"The Workshop item contains a path outside its own folder ({path}).");
            if (entry.Flags.HasFlag(EDepotFileFlag.Directory)) continue;
            if (entry.TotalSize > maxBytes - bytes) throw new InvalidDataException("The Workshop item is larger than 1 GB.");
            bytes += entry.TotalSize;
            files.Add(new DepotFile(entry, Path.Combine(folder, path), null));
        }
        return files;
    }
}
