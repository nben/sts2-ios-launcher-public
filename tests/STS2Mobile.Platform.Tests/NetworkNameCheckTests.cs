namespace STS2Mobile.Platform.Tests;

public sealed class NetworkNameCheckTests : IDisposable
{
    private readonly List<string> _refused = [];

    public NetworkNameCheckTests() => NetworkNameCheck.Refused += _refused.Add;

    public void Dispose() => NetworkNameCheck.Refused -= _refused.Add;

    private static bool SteamOnly(string host) => host == "store.steampowered.com";

    [Fact]
    public void AllowsWhatTheRuleAllows()
    {
        Assert.True(NetworkNameCheck.Allows(SteamOnly, "store.steampowered.com"));
        Assert.Empty(_refused);
    }

    [Fact]
    public void RefusesAndReportsWhatTheRuleRefuses()
    {
        Assert.False(NetworkNameCheck.Allows(SteamOnly, "telemetry.example.com"));
        Assert.Equal(["telemetry.example.com"], _refused);
    }

    [Theory]
    [InlineData("93.184.215.14")]
    [InlineData("2001:db8::1")]
    [InlineData("::ffff:10.0.0.1")]
    public void NeverAllowsAnAddressWhateverTheRule(string address)
    {
        Assert.False(NetworkNameCheck.Allows(_ => true, address));
        Assert.Equal([address], _refused);
    }

    [Fact]
    public void ARuleThatThrowsRefuses()
    {
        Assert.False(NetworkNameCheck.Allows(_ => throw new InvalidOperationException(), "store.steampowered.com"));
        Assert.Equal(["store.steampowered.com"], _refused);
    }

    [Fact]
    public void AListenerThatThrowsDoesNotChangeTheAnswer()
    {
        Action<string> throwing = _ => throw new InvalidOperationException();
        NetworkNameCheck.Refused += throwing;
        try { Assert.False(NetworkNameCheck.Allows(SteamOnly, "telemetry.example.com")); }
        finally { NetworkNameCheck.Refused -= throwing; }
    }

    [Theory]
    [InlineData("time.megacrit.com", true)]
    [InlineData("api.steampowered.com", true)]
    [InlineData("MEGACRIT.COM", true)]
    [InlineData("megacrit.com.evil.test", false)]
    [InlineData("cmp1-fra1.steamserver.net", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("", false)]
    public void TheGameRuleNamesItsHosts(string host, bool allowed) => Assert.Equal(allowed, GameNetworkPolicy.IsAllowedHost(host));
}
