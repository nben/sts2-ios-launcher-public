using System.Diagnostics;
using System.Reflection;

namespace STS2Mobile.Platform;

/// <summary>
/// Names the mod behind a message sent through the game's Steam connection outside the lobby API. The connection's listener calls
/// <see cref="Sent"/> on the sending thread, before the message goes out, so the code that sent it is still on the stack.
/// </summary>
public static class SteamCallWatch
{
    /// <summary>A mod sent a Steam message itself: the mod's id and the call's name.</summary>
    public static event Action<string, string>? ModCall;

    /// <param name="lobbyApi">Whether a type is the lobby API's, whose messages are sent for mods on purpose.</param>
    /// <param name="call">Names the message; asked only when a mod sent it.</param>
    public static void Sent(Func<Type, bool> lobbyApi, Func<string> call)
    {
        if (ModCall is not { } handlers) return;
        if (Sender(new StackTrace().GetFrames().Select(frame => frame.GetMethod()), lobbyApi, BuiltInMods.ModOfFile) is { } id)
            handlers(id, call());
    }

    /// <summary>
    /// The mod whose code sent the message: the innermost method that is a mod's or the lobby API's decides, so a mod calling the
    /// lobby API is the API's call, and a mod's handler of a lobby event that sends a message itself is the mod's.
    /// </summary>
    internal static string? Sender(IEnumerable<MethodBase?> innermostFirst, Func<Type, bool> lobbyApi, Func<string, string?> modOfFile)
    {
        foreach (var method in innermostFirst)
        {
            if (method == null) continue;
            if (method.DeclaringType is { } type && lobbyApi(Outermost(type))) return null;
            if (method.Module.Assembly is { IsDynamic: false, Location: { Length: > 0 } file } && modOfFile(file) is { } id) return id;
        }
        return null;
    }

    // An async method or a lambda runs in a type the compiler nests in the one that declared it.
    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type;
    }
}
