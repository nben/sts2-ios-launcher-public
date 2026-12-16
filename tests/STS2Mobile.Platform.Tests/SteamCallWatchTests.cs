using System.Diagnostics;
using System.Reflection;

namespace STS2Mobile.Platform.Tests;

public sealed class SteamCallWatchTests
{
    private static readonly string ThisAssembly = typeof(SteamCallWatchTests).Assembly.Location;
    private static readonly MethodBase SteamKitSend = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;
    private static readonly MethodBase ModCode = typeof(ModType).GetMethod(nameof(ModType.Run))!;
    private static readonly MethodBase LobbyApiCode = typeof(LobbyApi).GetMethod(nameof(LobbyApi.Create))!;
    private static readonly MethodBase LobbyApiTask = typeof(LobbyApi.CreateTask).GetMethod(nameof(LobbyApi.CreateTask.MoveNext))!;

    private static string? Sender(params MethodBase?[] innermostFirst) =>
        SteamCallWatch.Sender(innermostFirst, type => type == typeof(LobbyApi), file => file == ThisAssembly ? "TestMod" : null);

    [Fact]
    public void AModSendingThroughTheConnectionIsNamed()
    {
        Assert.Equal("TestMod", Sender(SteamKitSend, null, ModCode));
        Assert.Equal("TestMod", SteamCallWatch.Sender(new StackTrace().GetFrames().Select(frame => frame.GetMethod()), _ => false,
            file => file == ThisAssembly ? "TestMod" : null));
    }

    [Fact]
    public void TheLobbyApiCalledByAModIsNotTheMods()
    {
        Assert.Null(Sender(SteamKitSend, LobbyApiCode, ModCode));
        Assert.Null(Sender(SteamKitSend, LobbyApiTask, ModCode));
    }

    [Fact]
    public void AModsHandlerOfALobbyEventSendingItselfIsNamed() =>
        Assert.Equal("TestMod", Sender(SteamKitSend, ModCode, LobbyApiCode));

    [Fact]
    public void ASendWithNoModOnTheStackIsLeftAlone() =>
        Assert.Null(Sender(SteamKitSend, SteamKitSend));
}

// Top level, as the lobby API's types are: the watch matches a compiler-nested type by the type it is nested in.
internal static class ModType
{
    public static void Run() { }
}

internal static class LobbyApi
{
    public static void Create() { }

    public sealed class CreateTask
    {
        public void MoveNext() { }
    }
}
