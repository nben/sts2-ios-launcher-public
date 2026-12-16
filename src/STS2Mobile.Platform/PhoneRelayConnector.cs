using System.Collections.Generic;
using STS2Mobile.ModApi;

namespace STS2Mobile.Platform;

public sealed class PhoneRelayConnector : IRelayTransport
{
    private static IReadOnlySet<string> _approvedHosts = new HashSet<string>();
    private readonly RelayNetworkPolicy _policy;
    private PhoneRelayConnector(RelayNetworkPolicy policy) => _policy = policy;

    /// <summary>A relay host the player approved for a mod of this start.</summary>
    public static bool IsApprovedHost(string host) => _approvedHosts.Contains(host);

    /// <summary>Gives each mod whose code runs in this start the relay the player approved for it. Call it once the imported mods are published.</summary>
    public static void Register(string inputsDirectory) => Register(inputsDirectory, RelayPermissions.Device);

    internal static void Register(string inputsDirectory, IRelayPermissions permissions)
    {
        var approved = new Dictionary<string, IRelayTransport>(StringComparer.Ordinal);
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in BuiltInMods.CodeModIds)
        {
            if (RelaySettings.ApprovedHost(inputsDirectory, id, permissions) is { } host)
            {
                approved.Add(id, new PhoneRelayConnector(new RelayNetworkPolicy(host)));
                hosts.Add(host);
            }
        }
        _approvedHosts = hosts;
        Multiplayer.ResolveRelay = assembly => BuiltInMods.CodeModOf(assembly) is { } id && approved.TryGetValue(id, out var relay) ? relay : null;
    }

    public IRelaySocket Open(string region, IRelayListener listener) =>
        new Socket(RelayConnection.Open(_policy, region, listener.Opened, listener.Received, listener.Closed));

    private sealed class Socket(RelayConnection connection) : IRelaySocket
    {
        public void Send(byte[] message) => connection.Send(message);

        public void Dispose() => connection.Dispose();
    }
}
