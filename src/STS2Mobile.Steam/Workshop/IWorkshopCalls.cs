using ProtoBuf;
using STS2Mobile.Steam.Connection;

namespace STS2Mobile.Steam.Workshop;

/// <summary>The Workshop service calls <see cref="WorkshopClient"/> makes; tests stand in for Steam here.</summary>
internal interface IWorkshopCalls
{
    ulong SteamId { get; }

    Task<TResult> SendAsync<TRequest, TResult>(string method, TRequest request)
        where TRequest : IExtensible, new()
        where TResult : IExtensible, new();
}

/// <summary>The signed-in connection, which sends one request at a time.</summary>
internal sealed class ConnectionWorkshopCalls(SteamConnection connection) : IWorkshopCalls
{
    public ulong SteamId => connection.SteamId;

    public Task<TResult> SendAsync<TRequest, TResult>(string method, TRequest request)
        where TRequest : IExtensible, new()
        where TResult : IExtensible, new() => connection.SendPublishedFileAsync<TRequest, TResult>(method, request);
}
