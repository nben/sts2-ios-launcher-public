using SteamKit2;

namespace STS2Mobile.Steam.Workshop;

/// <summary>Steam answered a Workshop (PublishedFile) request with a result other than OK.</summary>
public sealed class WorkshopRequestException(string method, EResult result) : InvalidOperationException($"PublishedFile.{method} failed: {result}")
{
    public EResult Result { get; } = result;
}
