using ProtoBuf;
using STS2Mobile.Steam.Connection;

namespace STS2Mobile.Steam.Cloud;

/// <summary>The Steam Cloud service calls <see cref="CloudClient"/> makes; tests stand in for Steam here.</summary>
internal interface ICloudCalls
{
    uint CellId => 0;

    Task<TResult> SendAsync<TRequest, TResult>(string method, TRequest request, CancellationToken cancellationToken = default)
        where TRequest : IExtensible, new()
        where TResult : IExtensible, new();
}

/// <summary>The signed-in connection, which sends one request at a time.</summary>
internal sealed class ConnectionCloudCalls(SteamConnection connection) : ICloudCalls
{
    public uint CellId => connection.Client.CellID ?? 0;

    public Task<TResult> SendAsync<TRequest, TResult>(string method, TRequest request, CancellationToken cancellationToken = default)
        where TRequest : IExtensible, new()
        where TResult : IExtensible, new() => connection.SendCloudAsync<TRequest, TResult>(method, request, cancellationToken);
}
