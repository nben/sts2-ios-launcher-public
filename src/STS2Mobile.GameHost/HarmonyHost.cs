using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Harmony's detours as hot reload updates of the assembly that holds each patched method: the game's, or a mod's loaded from
/// the app's mods folder. The app's copy of Harmony (tools/HarmonyEdit) calls these hooks where it would write a jump into
/// compiled code, which iOS does not allow.
/// </summary>
internal static class HarmonyHost
{
    private static readonly object Lock = new();
    private static readonly Dictionary<(Module, int, Type?), (MethodBase Method, MethodBody? Body)> Originals = new();
    private static readonly Dictionary<MethodBase, MethodBase> Pending = new();
    private static readonly Dictionary<Assembly, MethodDetour> Detours = new();
    private static readonly Dictionary<Assembly, string> Refusals = new();
    private static int _batches;

    /// <summary>
    /// With mods on, before the game starts: lets imported mods with an assembly load and patch the game with Harmony, if the game
    /// refers to the same Harmony version as the app's (<paramref name="gameHarmony"/>, read from the catalog that game preparation writes).
    /// </summary>
    public static void Install(Version? gameHarmony)
    {
        if (BuiltInMods.UseRuntimePatching(gameHarmony, typeof(Harmony).Assembly.GetName().Version!,
                (id, assembly) => new Harmony(id).PatchAll(assembly), assembly =>
                {
                    TakeUpdates(assembly);
                    ModStartWatch.AssemblyLoaded();
                }) is { } refusal)
        {
            GD.Print("Harmony host: mods that are not built into the app stay off: " + refusal);
            return;
        }
        TakeUpdates(typeof(NGame).Assembly);
        HostDetour.Apply = Apply;
        HostDetour.Batch = Batch;
        HostDetour.Identity = method => Original(method).Method;
        HostDetour.Body = method => Original(method).Body;
    }

    /// <summary>
    /// Makes an assembly's first update, which needs no other thread to read its metadata meanwhile (tools/mono/hot_reload_generation.c
    /// covers later updates only): the game's before the game runs threads, and that of an assembly in the app's mods folder as
    /// it loads, whether the game's loader or a mod loads it. Mono lets an assembly from the app's data folder take updates with
    /// its file unchanged (tools/mono/updatable_assembly.c).
    /// </summary>
    private static void TakeUpdates(Assembly assembly)
    {
        lock (Lock)
        {
            if (Detours.ContainsKey(assembly) || Refusals.ContainsKey(assembly)) return;
            string name = assembly.GetName().Name!;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var detour = new MethodDetour(assembly, assembly.Location);
                detour.Redirect([]);
                Detours.Add(assembly, detour);
                GD.Print($"Harmony host: {name} takes updates, first in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.");
            }
            catch (Exception error)
            {
                Refusals.Add(assembly, error.Message);
                GD.Print($"Harmony host: {name} cannot take updates, so its methods cannot be patched: {error.Message}");
            }
        }
    }

    /// <summary>
    /// Every update is a new generation of an assembly, so the detours of one PatchAll or PatchCategory call wait and go in one
    /// update per assembly when it returns. Harmony makes each replacement from all of a method's patches, so the last one stands.
    /// </summary>
    private static void Apply(MethodBase source, MethodBase replacement)
    {
        try
        {
            lock (Lock)
            {
                DetourOf(source).Check(source);
                if (_batches > 0) Pending[Original(source).Method] = replacement;
                else Redirect([(source, replacement)]);
            }
        }
        catch (Exception error)
        {
            ModStartWatch.PatchRefused(source, error.Message);
            throw;
        }
    }

    private static void Batch(bool start)
    {
        lock (Lock)
        {
            if (start) _batches++;
            else if (--_batches == 0 && Pending.Count > 0)
            {
                var redirects = Pending.Select(p => (p.Key, p.Value)).ToArray();
                Pending.Clear();
                foreach (var group in redirects.GroupBy(r => r.Key.Module.Assembly)) Redirect(group.ToArray());
            }
        }
    }

    private static MethodDetour DetourOf(MethodBase source)
    {
        var assembly = source.Module.Assembly;
        if (Detours.TryGetValue(assembly, out var detour)) return detour;
        throw new NotSupportedException($"{source.DeclaringType?.FullName}.{source.Name} is in {assembly.GetName().Name}, which cannot take updates: " +
            (Refusals.TryGetValue(assembly, out var reason) ? reason : "only the game's assembly and assemblies loaded from files in the app's mods folder can."));
    }

    private static void Redirect(IReadOnlyList<(MethodBase Source, MethodBase Replacement)> redirects)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        DetourOf(redirects[0].Source).Redirect(redirects.Select(r => (r.Source, MethodDetour.FunctionPointer((MethodInfo)r.Replacement))).ToArray());
        GD.Print($"Harmony host: {redirects.Count} {(redirects.Count == 1 ? "method" : "methods")} of {redirects[0].Source.Module.Assembly.GetName().Name} " +
            $"patched in one update, {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms: " +
            string.Join(", ", redirects.Select(r => $"{r.Source.DeclaringType?.FullName}.{r.Source.Name}")));
    }

    /// <summary>
    /// The runtime hands out a new method object after an update, and Harmony keys its patch table by the object; after a
    /// redirect a method's body is the jump. Both answer with what the method was before its first redirect.
    /// </summary>
    private static (MethodBase Method, MethodBody? Body) Original(MethodBase method)
    {
        if (method is DynamicMethod) return (method, null);
        lock (Lock)
        {
            var key = (method.Module, method.MetadataToken, method.DeclaringType);
            if (!Originals.TryGetValue(key, out var entry)) Originals[key] = entry = (method, method.GetMethodBody());
            return entry;
        }
    }
}
