namespace STS2Mobile.Steam.Cloud;

public sealed record CloudFileInfo(string Name, long Size, DateTimeOffset Timestamp, string Sha1Hex, string? RawName = null)
{
    /// <summary>The exact filename Steam Cloud reported, for download and delete calls when it differs from <see cref="Name"/>.</summary>
    public string WireName => string.IsNullOrEmpty(RawName) ? Name : RawName;
}
