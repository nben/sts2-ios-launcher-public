using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Keeps <see cref="ModStartRecord"/> for a start with mods on, for the launcher's Mods screen and its offer to play without
/// mods. The record is written again as each mod finishes, as a mod's code is about to run, and as a patch is refused, so a
/// start that stops part way still says how far it got.
/// </summary>
internal static class ModStartWatch
{
    private const int LongestReason = 400;
    private static readonly object Lock = new();
    private static readonly Dictionary<string, ModStartResult> Finished = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<FailedPatch>> Refused = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, SortedSet<string>> RefusedHosts = new(StringComparer.Ordinal);
    private static readonly SortedSet<string> UnnamedRefusedHosts = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, SortedSet<string>> SteamCalls = new(StringComparer.Ordinal);
    private static readonly HashSet<string> LoggedRefusals = new(StringComparer.Ordinal);
    private static string? _launcherFolder;
    private static string? _lastError;
    private static DateTimeOffset _started;
    private static bool _reachedMenu;

    public static void Begin(string launcherFolder)
    {
        _launcherFolder = launcherFolder;
        _started = DateTimeOffset.UtcNow;
        ModManager.OnModDetected += Detected;
        Log.LogCallback += Logged;
        Write();
    }

    public static void MainMenuReached()
    {
        if (_launcherFolder == null) return;
        Log.LogCallback -= Logged;
        lock (Lock) _reachedMenu = true;
        Write();
        GD.Print("Mod start: the main menu was reached with mods on.");
    }

    /// <summary>An assembly from the mods folder loaded: its code may run next, so the record names it if the start stops there.</summary>
    public static void AssemblyLoaded() => Write();

    public static void PatchRefused(MethodBase method, string reason)
    {
        if (_launcherFolder == null) return;
        string name = $"{method.DeclaringType?.FullName}.{method.Name}";
        string? id = ModOnStack() ?? Loading();
        if (id == null)
        {
            GD.Print($"Mod start: a refused patch on {name} belongs to no mod the app can find.");
            return;
        }
        lock (Lock)
        {
            if (!Refused.TryGetValue(id, out var list)) Refused[id] = list = [];
            list.Add(new FailedPatch(name, reason));
        }
        Write();
    }

    private static void Detected(Mod mod)
    {
        string id = mod.manifest?.id ?? Path.GetFileName(mod.path);
        string name = mod.manifest?.name is { Length: > 0 } given ? given : id;
        lock (Lock)
        {
            Finished[id] = mod.state switch
            {
                ModLoadState.Loaded when mod.errors == null => new ModStartResult(id, name, ModStartState.Loaded),
                ModLoadState.Loaded or ModLoadState.Failed => new ModStartResult(id, name, ModStartState.Failed,
                    _lastError ?? string.Join(", ", mod.errors?.Select(error => error.LocEntryKey) ?? [])),
                _ => new ModStartResult(id, name, ModStartState.Skipped, $"the game's loader left it {mod.state}."),
            };
            _lastError = null;
        }
        Write();
    }

    /// <summary>
    /// <see cref="GameNetworkProxy"/> refused a connection, with mods on or off. The mod whose code is on the stack is named in the
    /// log and keeps the host in the record. On an HttpClient's first request no mod is on the stack (.NET sets up the client's
    /// handlers and sends from a continuation), so the host is kept for the start instead. The address's path and query are left
    /// out of both, since they may carry anything.
    /// </summary>
    public static void ConnectionRefused(Uri destination) =>
        HostRefused(destination.IsDefaultPort ? destination.Host : $"{destination.Host}:{destination.Port}");

    /// <summary>
    /// <see cref="NetworkNameCheck"/> refused a name or an address, as <see cref="ConnectionRefused"/>. .NET looks a name up
    /// for an asynchronous connection on a thread of its own, so no mod is on the stack for most of them.
    /// </summary>
    public static void HostRefused(string host)
    {
        string? id = ModOnStack();
        bool added;
        lock (Lock)
        {
            added = LoggedRefusals.Add(id + "|" + host);
            if (added && id == null) UnnamedRefusedHosts.Add(host);
            else if (added)
            {
                if (!RefusedHosts.TryGetValue(id!, out var hosts)) RefusedHosts[id!] = hosts = new(StringComparer.Ordinal);
                hosts.Add(host);
            }
        }
        if (!added) return;
        GD.Print($"Network: refused a connection to {host}{(id == null ? "" : " from mod " + id)}: only Steam's and Mega Crit's hosts are allowed.");
        Write();
    }

    /// <summary><see cref="SteamCallWatch"/> found a mod sending a Steam message through the game's connection outside the lobby API.</summary>
    public static void SteamCallMade(string id, string call)
    {
        if (_launcherFolder == null) return;
        lock (Lock)
        {
            if (!SteamCalls.TryGetValue(id, out var calls)) SteamCalls[id] = calls = new(StringComparer.Ordinal);
            if (!calls.Add(call)) return;
        }
        GD.Print($"Steam: mod {id} sent {call} through the app's Steam connection, outside the lobby API.");
        Write();
    }

    /// <summary>The game logs why it fails a mod just before it says it is done with it, so the last error since the mod before is the reason.</summary>
    private static void Logged(LogLevel level, string text, int skipFrames)
    {
        if (level != LogLevel.Error || ModManager.State != ModManagerState.None) return;
        lock (Lock) _lastError = Reason(text);
    }

    /// <summary>The first line, and the innermost exception's first line when a wrapping one hides it.</summary>
    private static string Reason(string text)
    {
        string[] lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string reason = lines.Length == 0 ? text : lines[0];
        if (lines.LastOrDefault(line => line.StartsWith("--->", StringComparison.Ordinal)) is { } inner) reason += " " + inner;
        return reason.Length <= LongestReason ? reason : reason[..LongestReason] + "...";
    }

    /// <summary>The mod whose code asked for the patch, found by the first caller loaded from the mods folder.</summary>
    private static string? ModOnStack()
    {
        foreach (var frame in new StackTrace().GetFrames())
            if (frame.GetMethod()?.Module.Assembly is { IsDynamic: false, Location: { Length: > 0 } file } && BuiltInMods.ModOfFile(file) is { } id)
                return id;
        return null;
    }

    /// <summary>The mod the game's loader is loading: the first it has not finished, while it loads mods.</summary>
    private static string? Loading()
    {
        if (ModManager.State != ModManagerState.None) return null;
        lock (Lock)
            return ModManager.Mods.Select(mod => mod.manifest?.id).FirstOrDefault(id => id != null && !Finished.ContainsKey(id));
    }

    private static void Write()
    {
        if (_launcherFolder == null) return;
        try
        {
            ModStartRecord record;
            lock (Lock)
                record = new ModStartRecord(_started, _reachedMenu, ModManager.Mods.Where(mod => mod.manifest?.id != null).Select(mod =>
                {
                    string id = mod.manifest!.id!;
                    var result = Finished.TryGetValue(id, out var finished) ? finished
                        : new ModStartResult(id, mod.manifest.name is { Length: > 0 } name ? name : id, ModStartState.NotReached);
                    if (Refused.TryGetValue(id, out var patches)) result = result with { FailedPatches = patches.ToArray() };
                    if (SteamCalls.TryGetValue(id, out var calls)) result = result with { SteamCalls = calls.ToArray() };
                    return RefusedHosts.TryGetValue(id, out var hosts) ? result with { RefusedHosts = hosts.ToArray() } : result;
                }).ToArray(), UnnamedRefusedHosts.ToArray(), STS2Mobile.ModApi.Multiplayer.Lobbies != null);
            record.Write(_launcherFolder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("Mod start record not written: " + error.Message);
        }
    }
}
