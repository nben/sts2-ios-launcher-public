using System;
using SteamKit2;
using STS2Mobile.Platform;
using STS2Mobile.Steam.Lobby;

namespace STS2Mobile.FullGame;

/// <summary>
/// Watches what the game's Steam connection sends in a launch with code mods. Every handler and service on the client sends through
/// SteamKit2's <c>CMClient.Send</c>, which hands each message to this listener on the sending thread, so
/// <see cref="SteamCallWatch"/> can name a mod that sent one outside the lobby API.
/// </summary>
internal sealed class ModSteamCallListener : IDebugNetworkListener
{
    public void OnIncomingNetworkMessage(EMsg msgType, byte[] data) { }

    public void OnOutgoingNetworkMessage(EMsg msgType, byte[] data) => SteamCallWatch.Sent(IsLobbyApi, () => Name(msgType, data));

    private static bool IsLobbyApi(Type type) =>
        type == typeof(SteamLobbies) || (type.Assembly == typeof(SteamLobbyService).Assembly && type.Namespace == typeof(SteamLobbyService).Namespace);

    /// <summary>A service call by its method, such as <c>Player.GetPlayerLinkDetails</c>; any other message by its <see cref="EMsg"/>.</summary>
    private static string Name(EMsg msgType, byte[] data)
    {
        if (msgType is not (EMsg.ServiceMethodCallFromClient or EMsg.ServiceMethodCallFromClientNonAuthed)) return msgType.ToString();
        string? job = new ClientMsgProtobuf(new PacketClientMsgProtobuf(msgType, data)).ProtoHeader.target_job_name;
        return string.IsNullOrEmpty(job) ? msgType.ToString() : job.Split('#')[0];
    }
}
