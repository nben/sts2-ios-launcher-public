using System.Net;
using SteamKit2;
using STS2Mobile.Launcher;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Network;

namespace STS2Mobile.Steam.Tests;

public sealed class CloudDiagnosticsTests
{
    [Fact]
    public void NamesBlockedHostOnNetworkPolicyError()
    {
        var error = new NetworkPolicyException(NetworkPolicyFailure.InvalidDestination, "scheme=https host=steamcloud-new.example.com port=443");
        string message = CloudDiagnostics.Describe(error, "download");
        Assert.Contains("steamcloud-new.example.com", message);
        Assert.Contains("allowed storage hosts", message);
    }

    [Fact]
    public void NamesRedirectTargetOnRedirectPolicyError()
    {
        var error = new NetworkPolicyException(NetworkPolicyFailure.Redirect, "scheme=https host=other.example.com port=443");
        string message = CloudDiagnostics.Describe(error, "upload");
        Assert.Contains("redirected", message);
        Assert.Contains("other.example.com", message);
    }

    [Fact]
    public void ExplainsHttpStatusAndSteamQuotaErrorsClearly()
    {
        Assert.Contains("403", CloudDiagnostics.Describe(new HttpRequestException("denied", null, HttpStatusCode.Forbidden), "upload"));
        Assert.Contains("503", CloudDiagnostics.Describe(new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable), "download"));
        Assert.Contains("full", CloudDiagnostics.Describe(new CloudRequestException("ClientBeginFileUpload", EResult.LimitExceeded), "upload"));
        Assert.Contains("conflict", CloudDiagnostics.Describe(new CloudRequestException("ClientBeginFileUpload", EResult.RemoteFileConflict), "upload"));
        Assert.Contains("took too long", CloudDiagnostics.Describe(new TimeoutException("slow"), "download"));
    }
}
