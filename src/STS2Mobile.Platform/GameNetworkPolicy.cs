namespace STS2Mobile.Platform;

public static class GameNetworkPolicy
{
    // The game's own requests also reach Mega Crit, which the launcher's Steam policy must not allow.
    private static readonly string[] Roots = ["megacrit.com", "steampowered.com", "steamcommunity.com", "steamcontent.com", "steamstatic.com"];

    public static bool IsAllowed(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
        IsAllowedHost(uri.IdnHost);

    public static bool IsAllowedHost(string? host) => HostNames.IsPlainDnsName(host) && HostNames.IsUnder(host!, Roots);

    public static void RequireAllowed(Uri? uri)
    {
        if (!IsAllowed(uri)) throw new HttpRequestException("Game destination rejected by network policy.");
    }
}
