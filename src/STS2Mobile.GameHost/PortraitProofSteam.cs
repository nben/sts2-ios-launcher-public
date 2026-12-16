using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using STS2Mobile.ModApi;

namespace STS2Mobile.GameHost;

/// <summary>
/// <c>steam-lobby</c>: through the lobby API mods use, searches for the game's Steam lobbies and then creates a private lobby and leaves it,
/// as a matchmaking mod does when its search finds none; twice, the second time past the connection's idle timeout. The log shows whether
/// this launch has lobbies at all, how long Steam took to answer each request, whether the connection closed in between and signed in
/// again, and around each sign-in when the token was read and whether the connection forgot it.
/// </summary>
internal static partial class PortraitProof
{
    private static readonly TimeSpan PastIdleTimeout = TimeSpan.FromSeconds(40);

    private static async Task RunSteamLobbyAsync()
    {
        if (Multiplayer.Lobbies is not { } lobbies)
        {
            GD.Print("Portrait proof steam-lobby: this launch has no Steam lobbies.");
            return;
        }
        for (int search = 1; search <= 2; search++)
        {
            if (search == 2) await Task.Delay(PastIdleTimeout);
            var started = DateTime.UtcNow;
            try
            {
                // Signing in blocks while the token is unlocked, so it stays off the game thread.
                var found = await Task.Run(() => lobbies.SearchAsync(new Dictionary<string, string>(), 1, 10, CancellationToken.None));
                GD.Print($"Portrait proof steam-lobby: search {search} found {(found == null ? "nothing (a Steam error)" : found.Count + " lobbies")} in {Elapsed(started)}.");
            }
            catch (Exception error)
            {
                GD.Print($"Portrait proof steam-lobby: search {search} failed in {Elapsed(started)}: {error.GetType().Name}: {error.Message}");
            }
            started = DateTime.UtcNow;
            try
            {
                ulong? lobby = await Task.Run(() => lobbies.CreateAsync(PrivateLobby, 2, CancellationToken.None));
                GD.Print($"Portrait proof steam-lobby: create {search} {(lobby == null ? "refused or not sent" : "made a lobby")} in {Elapsed(started)}.");
                if (lobby is { } made) lobbies.Leave(made);
            }
            catch (Exception error)
            {
                GD.Print($"Portrait proof steam-lobby: create {search} failed in {Elapsed(started)}: {error.GetType().Name}: {error.Message}");
            }
        }
    }

    // Steam's k_ELobbyTypePrivate: nobody can find or join it.
    private const int PrivateLobby = 0;

    private static string Elapsed(DateTime started) => $"{(DateTime.UtcNow - started).TotalSeconds:0.0} s";
}
