using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using HttpClient = System.Net.Http.HttpClient;
using LinqExpression = System.Linq.Expressions.Expression;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;

namespace HarmonyCheck;

// No initializer: the game's loader applies these with its own Harmony.PatchAll. Every line it logs starts "HarmonyCheck:".
internal static class Report
{
    public static void Line(string text) => GD.Print("HarmonyCheck: " + text);

    public static void Run(string what, Func<string> check)
    {
        try
        {
            Line($"patched {what}: {check()}");
        }
        catch (Exception error)
        {
            var cause = error.GetBaseException();
            Line($"patched {what} failed: {cause.GetType().Name}: {cause.Message}");
        }
    }
}

[HarmonyPatch]
internal static class MainMenuCreated
{
    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu:Create");

    private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

    private static void Postfix(long __state) =>
        Report.Line($"prefix and postfix on NMainMenu.Create, state carried over ({Stopwatch.GetElapsedTime(__state).TotalMilliseconds:F0} ms)");
}

[HarmonyPatch]
internal static class ButtonsRefreshed
{
    private static bool _patchedFight;

    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu:RefreshButtons");

    private static Exception? Finalizer(Exception? __exception)
    {
        Report.Line($"finalizer on NMainMenu.RefreshButtons, {(__exception == null ? "no exception" : __exception.GetType().Name)}");
        if (!_patchedFight)
        {
            _patchedFight = true;
            Report.Line($"own method patched, Doubled(20) = {OwnMethods.Doubled(20)}; its reverse patch, Original(20) = {OwnMethodCopied.Original(20)}");
            ProtectedMembers.Check();
            UnlockStateChecked.Check();
            OverloadResultReplaced.Check();
            DefaultArgument.Check();
            PlatformChecks.Check();
            NetworkCheck.Check();
            SteamCheck.Start();
            FightSetUp.Patch();
        }
        return __exception;
    }
}

/// <summary>
/// Requests as RitsuLib's telemetry makes them: an HttpClient at its defaults, to a host outside the game's, sent from a task.
/// Two on one client, since .NET sends a client's first request from a continuation with no mod code on the stack. Then what a
/// mod that turns the proxy off reaches: a host outside the game's (example.com, which resolves), looked up by name directly and
/// by an HttpClient, an address it connects to with a socket, and a Steam host.
/// </summary>
internal static class NetworkCheck
{
    public static void Check()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        Send(client, "first", "https://telemetry.harmonycheck.example/v1/ingest");
        Send(client, "second", "https://telemetry.harmonycheck.example/v1/ingest");
        using var direct = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
        Send(direct, "proxy-off", "https://example.com/");
        Send(direct, "proxy-off", "https://store.steampowered.com/");
        Attempt("lookup of example.com", () => $"gave {System.Net.Dns.GetHostAddresses("example.com").Length} addresses");
        Attempt("socket to 1.1.1.1:443", () =>
        {
            using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            socket.Connect(System.Net.IPAddress.Parse("1.1.1.1"), 443);
            return "connected";
        });
    }

    private static void Send(HttpClient client, string which, string address)
    {
        string outcome = Task.Run(async () =>
        {
            try
            {
                using var response = await client.GetAsync(address);
                return $"reached it, {(int)response.StatusCode}";
            }
            catch (HttpRequestException error)
            {
                return $"failed: {error.GetBaseException().Message}";
            }
        }).GetAwaiter().GetResult();
        Report.Line($"network: {which} request to {new Uri(address).Host} {outcome}");
    }

    private static void Attempt(string what, Func<string> attempt)
    {
        string outcome;
        try { outcome = attempt(); }
        catch (System.Net.Sockets.SocketException error) { outcome = $"failed: {error.SocketErrorCode}, {error.Message}"; }
        Report.Line($"network: {what} {outcome}");
    }
}

/// <summary>
/// What a mod can do with the app's Steam connection in a launch with Steam lobbies: a lobby search through the lobby API, which the
/// app expects, then two requests on the connection itself, reached by reflection, that change nothing: friend data for the player's
/// own account through SteamKit2's SteamFriends, and the player's public name through the connection's own Player call. Last, what a
/// mod after the sign-in would try: it closes the connection and asks for Steam again, which must not make the app read the token.
/// </summary>
internal static class SteamCheck
{
    public static void Start()
    {
        object? lobbies = Type.GetType("STS2Mobile.ModApi.Multiplayer, STS2Mobile.ModApi")?.GetProperty("Lobbies")?.GetValue(null);
        if (lobbies == null)
        {
            Report.Line("steam: this launch has no Steam lobbies");
            return;
        }
        _ = Task.Run(async () =>
        {
            // A lobby search sent while the main menu preloads its assets can go unanswered past SteamKit2's 10 s job timeout.
            await Task.Delay(TimeSpan.FromSeconds(30));
            try { await CheckAsync(lobbies); }
            catch (Exception error) { Report.Line($"steam: failed: {error.GetBaseException().GetType().Name}: {error.GetBaseException().Message}"); }
        });
    }

    private static async Task CheckAsync(object lobbies)
    {
        var search = lobbies.GetType().GetInterface("ISteamLobbies")!.GetMethod("SearchAsync")!;
        var found = (Task)search.Invoke(lobbies, [new Dictionary<string, string>(), 1, 5, System.Threading.CancellationToken.None])!;
        await found;
        Report.Line($"steam: lobby search through the lobby API found {(found.GetType().GetProperty("Result")!.GetValue(found) as ICollection)?.Count.ToString() ?? "nothing"}");

        object connection = lobbies.GetType().GetField("_connection", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(lobbies)!;
        object client = connection.GetType().GetProperty("Client")!.GetValue(connection)!;
        object self = client.GetType().GetProperty("SteamID")!.GetValue(client)!;
        var friendsType = client.GetType().Assembly.GetType("SteamKit2.SteamFriends", throwOnError: true)!;
        object friends = client.GetType().GetMethod("GetHandler")!.MakeGenericMethod(friendsType).Invoke(client, null)!;
        var request = friendsType.GetMethods().Single(method => method.Name == "RequestFriendInfo" && method.GetParameters()[0].ParameterType == self.GetType());
        request.Invoke(friends, [self, Enum.ToObject(request.GetParameters()[1].ParameterType, 0)]);
        Report.Line("steam: friend data requested for the player's own account on the connection");

        ulong id = (ulong)self.GetType().GetMethod("ConvertToUInt64")!.Invoke(self, null)!;
        var names = (Task)connection.GetType().GetMethod("GetPersonaNamesAsync")!.Invoke(connection, [new[] { id }])!;
        await names;
        Report.Line($"steam: public name requested on the connection, {(names.GetType().GetProperty("Result")!.GetValue(names) as ICollection)?.Count ?? 0} answered");

        connection.GetType().GetMethod("Drop")!.Invoke(connection, ["HarmonyCheck"]);
        await Task.Delay(TimeSpan.FromSeconds(5));
        string outcome;
        try
        {
            var again = (Task)search.Invoke(lobbies, [new Dictionary<string, string>(), 1, 5, System.Threading.CancellationToken.None])!;
            await again;
            outcome = again.GetType().GetProperty("Result")!.GetValue(again) is ICollection answered ? $"found {answered.Count}: the app signed in again" : "found nothing";
        }
        catch (Exception error) { outcome = $"failed: {error.GetBaseException().GetType().Name}"; }
        object token = connection.GetType().GetField("_token", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(connection)!;
        bool held = (bool)token.GetType().GetProperty("InHand")!.GetValue(token)!;
        Report.Line($"steam: after the mod dropped the connection, a lobby search {outcome}; the connection {(held ? "holds the sign-in token" : "holds no sign-in token")}");
    }
}

/// <summary>
/// What mods ask before they patch or make code: RitsuLib turns native Steam off on iOS and Android, BaseLib and RitsuLib
/// load native libraries on Linux only, and both build delegates with Expression.Compile and types with Reflection.Emit.
/// </summary>
internal static class PlatformChecks
{
    public static void Check()
    {
        Report.Line($"platform: IsIOS {OperatingSystem.IsIOS()}, IsAndroid {OperatingSystem.IsAndroid()}, Linux {RuntimeInformation.IsOSPlatform(OSPlatform.Linux)}, Windows {RuntimeInformation.IsOSPlatform(OSPlatform.Windows)}, Godot {OS.GetName()}");
        Report.Line($"dynamic code: supported {RuntimeFeature.IsDynamicCodeSupported}, compiled {RuntimeFeature.IsDynamicCodeCompiled}");
        Made("Expression.Compile", () =>
        {
            var made = LinqExpression.Lambda<Func<int>>(LinqExpression.Constant(7)).Compile();
            return $"returned {made()}, delegate target {made.Target?.GetType().Name ?? "none"}";
        });
        Made("Reflection.Emit", () =>
        {
            var type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("HarmonyCheckEmitted"), AssemblyBuilderAccess.Run)
                .DefineDynamicModule("HarmonyCheckEmitted").DefineType("Emitted", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            var il = type.DefineMethod("Seven", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes).GetILGenerator();
            il.Emit(OpCodes.Ldc_I4_7);
            il.Emit(OpCodes.Ret);
            return $"emitted method returned {type.CreateType().GetMethod("Seven")!.Invoke(null, null)}";
        });
    }

    private static void Made(string how, Func<string> make)
    {
        try
        {
            Report.Line($"{how}: {make()}");
        }
        catch (Exception error)
        {
            Report.Line($"{how} failed: {error.GetBaseException().GetType().Name}: {error.GetBaseException().Message}");
        }
    }
}

/// <summary>A method of the mod itself, as another mod would patch it: the mod's assembly takes updates with its file unchanged.</summary>
internal static class OwnMethods
{
    public static int Doubled(int value) => value * 2;
}

[HarmonyPatch(typeof(OwnMethods), nameof(OwnMethods.Doubled))]
internal static class OwnMethodPatched
{
    private static void Postfix(ref int __result) => __result += 1;
}

[HarmonyPatch]
internal static class OwnMethodCopied
{
    [HarmonyReversePatch]
    [HarmonyPatch(typeof(OwnMethods), nameof(OwnMethods.Doubled))]
    public static int Original(int value) => throw new NotImplementedException("the reverse patch was not applied");
}

/// <summary>A patched method with a default argument that throws. Formatting the exception reads the parameters of Harmony's
/// replacement, which Mono cannot do when one is flagged as having a default with no value stored.</summary>
internal static class DefaultArgument
{
    public static int Counted(int[]? values = null) => throw new InvalidOperationException($"{values?.Length ?? 0} values");

    public static void Check()
    {
        try
        {
            Counted();
            Report.Line("patched method with a default argument did not throw");
        }
        catch (InvalidOperationException error)
        {
            Report.Line($"exception through a patched method with a default argument formatted, {error.ToString().Split('\n').Length} lines");
        }
    }
}

[HarmonyPatch(typeof(DefaultArgument), nameof(DefaultArgument.Counted))]
internal static class DefaultArgumentPatched
{
    private static void Postfix() { }
}

/// <summary>The mod template's patch for the game's async methods: a postfix that takes the original's task, awaits it and
/// becomes the result. The original waits for the next frame before it sets the label's pivot.</summary>
[HarmonyPatch("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenuTextButton", "UpdatePivotOffset")]
internal static class AsyncPostfix
{
    private static bool _reported;

    private static async Task Postfix(Task __result, Control __instance)
    {
        if (AccessTools.Field(__instance.GetType(), "label").GetValue(__instance) is not Control label) return;
        var pending = !__result.IsCompleted;
        var before = label.PivotOffset;
        await __result;
        if (_reported) return;
        _reported = true;
        Report.Line($"async postfix on NMainMenuTextButton.UpdatePivotOffset awaited the original, {(pending ? "pending" : "complete")} when it returned: label pivot {before} before, {label.PivotOffset} after, half its size {label.Size * 0.5f}");
    }
}

/// <summary>One of two overloads, picked by its argument types; the postfix replaces the result for the mod's own argument only.</summary>
[HarmonyPatch("MegaCrit.Sts2.Core.Helpers.EnergyIconHelper", "GetPath")]
[HarmonyPatch(new[] { typeof(string) })]
internal static class OverloadResultReplaced
{
    private const string Argument = "HarmonyCheck";

    private static void Postfix(string prefix, ref string __result)
    {
        if (prefix == Argument) __result = "replaced by HarmonyCheck";
    }

    public static void Check() => Report.Run("EnergyIconHelper.GetPath(string), an overload picked by argument types", () =>
    {
        var type = AccessTools.TypeByName("MegaCrit.Sts2.Core.Helpers.EnergyIconHelper");
        var other = AccessTools.Method(type, "GetPath", new[] { AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.AbstractModel") });
        var result = AccessTools.Method(type, "GetPath", new[] { typeof(string) }).Invoke(null, new object[] { Argument });
        return $"result \"{result}\", {Harmony.GetPatchInfo(other)?.Postfixes.Count ?? 0} postfixes on GetPath(AbstractModel)";
    });
}

/// <summary>Game methods that reach protected members of the game. Harmony runs a patched method as a copy in an assembly
/// MonoMod generates, outside the game's classes, which reaches them through IgnoresAccessChecksTo.</summary>
[HarmonyPatch("MegaCrit.Sts2.Core.Models.CharacterModel", "AssetPathsCharacterSelect", MethodType.Getter)]
internal static class ProtectedGetterCalled
{
    public static int Calls;

    private static void Postfix() => Calls++;
}

[HarmonyPatch]
internal static class ProtectedFieldSet
{
    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar:SetOwner");

    private static void Postfix() { }
}

/// <summary>BaseLib's shape: a base method patched, run on a subclass that keeps it, which calls an abstract protected getter.</summary>
[HarmonyPatch]
internal static class ProtectedAbstractGetterCalled
{
    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Rewards.Reward:ToSerializable");

    private static void Postfix() { }
}

internal static class ProtectedMembers
{
    public static void Check()
    {
        Report.Run("CharacterModel.AssetPathsCharacterSelect, which calls a protected getter", () =>
        {
            var characters = (IEnumerable)AccessTools.PropertyGetter("MegaCrit.Sts2.Core.Models.ModelDb:AllCharacters").Invoke(null, null)!;
            var getter = AccessTools.PropertyGetter("MegaCrit.Sts2.Core.Models.CharacterModel:AssetPathsCharacterSelect");
            var calls = ProtectedGetterCalled.Calls;
            var paths = ((IEnumerable<string>)getter.Invoke(characters.Cast<object>().First(), null)!).Count();
            return $"{paths} paths, postfix counted {ProtectedGetterCalled.Calls - calls} call";
        });
        Report.Run("DynamicVar.SetOwner, which sets a protected field", () =>
        {
            var type = AccessTools.TypeByName("MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar");
            AccessTools.Method(type, "SetOwner").Invoke(Activator.CreateInstance(type, "HarmonyCheck", 1m), new object?[] { null });
            return "set";
        });
        Report.Run("Reward.ToSerializable, which calls an abstract protected getter", () =>
        {
            var reward = Activator.CreateInstance(AccessTools.TypeByName("MegaCrit.Sts2.Core.Rewards.CardRemovalReward"), new object?[] { null })!;
            var saved = AccessTools.Method("MegaCrit.Sts2.Core.Rewards.Reward:ToSerializable").Invoke(reward, null)!;
            return AccessTools.Property(saved.GetType(), "RewardType").GetValue(saved)!.ToString()!;
        });
    }
}

/// <summary>ARAM: Mayhem's shape: the game's loader patches members of UnlockState before ModelDb.Init. UnlockState's static
/// fields read every encounter and epoch, so if patching ran its static constructor then, as it can on Mono, the constructor
/// would fail with ModelDb still empty and leave the type unusable for the whole process.</summary>
[HarmonyPatch(UnlockStateChecked.TypeName, "Characters", MethodType.Getter)]
internal static class UnlockedCharacters
{
    public static int Calls;

    private static void Postfix() => Calls++;
}

[HarmonyPatch(UnlockStateChecked.TypeName, "FromSerializable")]
internal static class UnlockStateRead
{
    public static int Calls;

    private static void Postfix() => Calls++;
}

/// <summary>Reports when UnlockState's static constructor asks for every encounter, and which code ran it.</summary>
[HarmonyPatch("MegaCrit.Sts2.Core.Models.ModelDb", "AllEncounters", MethodType.Getter)]
internal static class UnlockStateInitialized
{
    public static bool Seen;

    private static void Prefix()
    {
        if (Seen) return;
        var callers = new StackTrace().GetFrames().Select(frame => frame.GetMethod()).OfType<MethodBase>().ToList();
        int constructor = callers.FindIndex(method => method.Name == ConstructorInfo.TypeConstructorName && method.DeclaringType?.FullName == UnlockStateChecked.TypeName);
        if (constructor < 0) return;
        Seen = true;
        var ranBy = callers.Skip(constructor + 1).Where(method => method.DeclaringType?.Namespace?.StartsWith("System") != true)
            .Take(3).Select(method => $"{method.DeclaringType?.Name}.{method.Name}");
        var contains = AccessTools.Method("MegaCrit.Sts2.Core.Models.ModelDb:Contains");
        bool ready = (bool)contains.Invoke(null, new object[] { AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.Characters.Ironclad") })!;
        Report.Line($"UnlockState's static constructor ran {(ready ? "after" : "before")} ModelDb.Init, from {string.Join(" < ", ranBy)}");
    }
}

internal static class UnlockStateChecked
{
    public const string TypeName = "MegaCrit.Sts2.Core.Unlocks.UnlockState";

    public static void Check() => Report.Run("UnlockState.Characters and FromSerializable before ModelDb.Init", () =>
    {
        var type = AccessTools.TypeByName(TypeName);
        var all = AccessTools.Field(type, "all").GetValue(null)!;
        var read = AccessTools.Method(type, "FromSerializable").Invoke(null, new object?[] { null });
        int characters = ((IEnumerable)AccessTools.PropertyGetter(type, "Characters").Invoke(all, null)!).Cast<object>().Count();
        var encounters = ((IEnumerable)AccessTools.PropertyGetter("MegaCrit.Sts2.Core.Models.ModelDb:AllEncounters").Invoke(null, null)!).Cast<object>().ToList();
        var hasSeen = AccessTools.Method(type, "HasSeenEncounter");
        int seen = encounters.Count(encounter => (bool)hasSeen.Invoke(all, new[] { encounter })!);
        int epochs = ((IEnumerable)AccessTools.PropertyGetter("MegaCrit.Sts2.Core.Timeline.EpochModel:AllEpochIds").Invoke(null, null)!).Cast<object>().Count();
        int unlocked = (int)AccessTools.Method(type, "EpochUnlockCount").Invoke(all, null)!;
        return $"UnlockState.all has seen {seen} of {encounters.Count} encounters and unlocked {unlocked} of {epochs} epochs, "
            + $"FromSerializable(null) {(ReferenceEquals(read, all) ? "is" : "is not")} UnlockState.all, {characters} characters, "
            + $"postfixes counted {UnlockStateRead.Calls} FromSerializable and {UnlockedCharacters.Calls} Characters calls"
            + (UnlockStateInitialized.Seen ? "" : ", its static constructor not seen asking for the encounters");
    });
}

/// <summary>Patched by hand from the main menu, as a mod does on demand, on a method that has not run yet.</summary>
internal static class FightSetUp
{
    public static void Patch()
    {
        var setUp = AccessTools.Method("MegaCrit.Sts2.Core.Combat.CombatManager:SetUpCombat");
        var harmony = new Harmony("sts2-ios-launcher.HarmonyCheck.manual");
        harmony.Patch(setUp, postfix: new HarmonyMethod(typeof(FightSetUp), nameof(Postfix)));
        Report.Line("manual Harmony.Patch on CombatManager.SetUpCombat made at the main menu");
        var generic = AccessTools.FirstMethod(AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.ModelDb"), m => m.Name == "GetId" && m.IsGenericMethodDefinition)
            .MakeGenericMethod(AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.AbstractModel"));
        try
        {
            harmony.Patch(generic, postfix: new HarmonyMethod(typeof(FightSetUp), nameof(Postfix)));
            Report.Line("generic ModelDb.GetId<AbstractModel> patched");
        }
        catch (Exception error)
        {
            Report.Line("generic ModelDb.GetId<AbstractModel> refused: " + error.GetBaseException().Message);
        }
    }

    private static void Postfix() => Report.Line("manual postfix on CombatManager.SetUpCombat");
}

[HarmonyPatch]
internal static class CombatRoomLoaded
{
    private static MethodBase TargetMethod() => AccessTools.Method("MegaCrit.Sts2.Core.Combat.CombatManager:AfterCombatRoomLoaded");

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CombatRoomLoaded), nameof(Loaded)));
        foreach (var instruction in instructions) yield return instruction;
    }

    private static void Loaded() => Report.Line("transpiled call in CombatManager.AfterCombatRoomLoaded");
}
