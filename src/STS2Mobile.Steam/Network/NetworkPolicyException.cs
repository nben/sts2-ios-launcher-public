namespace STS2Mobile.Steam.Network;

/// <summary>UI, logging and retry decisions use <see cref="Failure"/>, which is stable; the message is not.</summary>
public sealed class NetworkPolicyException : HttpRequestException
{
    public NetworkPolicyFailure Failure { get; }

    /// <summary>Safe scheme, host and port of the blocked destination (never path, query or signed tokens), when known.</summary>
    public string? Destination { get; }

    public NetworkPolicyException(NetworkPolicyFailure failure, string? destination = null) : base(FormatMessage(failure, destination))
    {
        Failure = failure;
        Destination = destination;
    }

    private static string FormatMessage(NetworkPolicyFailure failure, string? destination)
    {
        string baseMessage = failure switch
        {
            NetworkPolicyFailure.InvalidDestination => "Destination blocked by the Steam network policy.",
            NetworkPolicyFailure.HostOverride => "Host override blocked by the Steam network policy.",
            NetworkPolicyFailure.Redirect => "Redirect blocked by the Steam network policy.",
            NetworkPolicyFailure.Method => "Method blocked by the Steam network policy.",
            _ => "Request blocked by the Steam network policy."
        };
        return string.IsNullOrEmpty(destination) ? baseMessage : $"{baseMessage} ({destination})";
    }
}
