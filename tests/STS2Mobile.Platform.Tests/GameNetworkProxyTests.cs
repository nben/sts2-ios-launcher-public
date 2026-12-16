using System.Net;
using System.Net.Sockets;

namespace STS2Mobile.Platform.Tests;

public sealed class GameNetworkProxyTests : IDisposable
{
    private readonly TcpListener _target = new(IPAddress.Loopback, 0);
    private readonly List<Uri> _refused = [];

    public GameNetworkProxyTests() => _target.Start();

    public void Dispose() => _target.Stop();

    private Uri Target => Address("http");

    private Uri Address(string scheme) => new($"{scheme}://127.0.0.1:{((IPEndPoint)_target.LocalEndpoint).Port}/telemetry");

    private static HttpClient ClientAtDefaults(IWebProxy proxy) => new(new SocketsHttpHandler { Proxy = proxy }) { Timeout = TimeSpan.FromSeconds(2) };

    [Fact]
    public async Task AnHttpsAddressOutsideTheGamesHostsFailsWithoutReachingIt()
    {
        using var proxy = new GameNetworkProxy(_refused.Add);
        using var client = ClientAtDefaults(proxy);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(Address("https")));
        Assert.Equal([Address("https")], _refused);
        Assert.False(_target.Pending());
    }

    [Fact]
    public async Task AnHttpAddressOutsideTheGamesHostsIsForbiddenWithoutReachingIt()
    {
        using var proxy = new GameNetworkProxy(_refused.Add);
        using var client = ClientAtDefaults(proxy);
        using var response = await client.GetAsync(Target);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal([Target], _refused);
        Assert.False(_target.Pending());
    }

    [Fact]
    public async Task AFailingReportStillRefuses()
    {
        using var proxy = new GameNetworkProxy(_ => throw new InvalidOperationException("report failed"));
        using var client = ClientAtDefaults(proxy);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(Address("https")));
        Assert.False(_target.Pending());
    }

    [Theory]
    [InlineData("https://feedback.sts2.megacrit.com/v1", true)]
    [InlineData("https://store.steampowered.com/", true)]
    [InlineData("https://ritsulib-telemetry.ritsukage.com/v1/ingest", false)]
    [InlineData("http://megacrit.com/", false)]
    [InlineData("https://steam.example/", false)]
    public void OnlyTheGamesHostsGoDirect(string address, bool direct)
    {
        using var proxy = new GameNetworkProxy(_refused.Add);
        var uri = new Uri(address);
        Assert.Equal(direct, proxy.IsBypassed(uri));
        Assert.Equal(direct, proxy.GetProxy(uri) == null);
        Assert.Equal(direct ? 0 : 1, _refused.Count);
    }
}
