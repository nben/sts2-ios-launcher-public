using SteamKit2;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Depot;

namespace STS2Mobile.Steam.Workshop;

/// <summary>What the game's product information says about its Workshop items' files.</summary>
/// <param name="Depot">The depot that holds the items' uploads: the game's <c>workshopdepot</c>, or the game's own id when it sets none.</param>
/// <param name="BranchesOldestFirst">The game's branches by their build, which places the branches an item's upload is marked for.</param>
public sealed record WorkshopAppInfo(uint Depot, IReadOnlyList<string> BranchesOldestFirst)
{
    public static async Task<WorkshopAppInfo> ReadAsync(SteamConnection connection, uint appId, CancellationToken cancellationToken) =>
        Read(await SteamBuilds.ReadDepotsAsync(connection, appId, cancellationToken).ConfigureAwait(false), appId);

    internal static WorkshopAppInfo Read(KeyValue depots, uint appId)
    {
        uint depot = depots["workshopdepot"].AsUnsignedInteger();
        var branches = depots["branches"].Children.Where(branch => !string.IsNullOrEmpty(branch.Name))
            .OrderBy(branch => branch["buildid"].AsUnsignedInteger()).ThenBy(branch => branch.Name, StringComparer.Ordinal)
            .Select(branch => branch.Name!).ToList();
        return new WorkshopAppInfo(depot == 0 ? appId : depot, branches);
    }
}
