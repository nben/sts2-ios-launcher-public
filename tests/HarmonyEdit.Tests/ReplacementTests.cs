using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace HarmonyEdit.Tests;

// Under the app's Mono, MonoMod makes Harmony's replacement methods with its Cecil generator: a real assembly whose calls
// name their targets by signature. Here it is chosen by switch. The host's detour is left out: each test keeps the
// replacement Harmony made and calls it as the detour would.
public class ReplacementTests
{
    static ReplacementTests()
    {
        AppContext.SetData("MonoMod.DMDType", "cecil");
        HostDetour.Body = method => method.GetMethodBody()!;
        HostDetour.Identity = method => method;
    }

    [Fact]
    public void ReplacementSetsAnInitOnlyProperty()
    {
        var replacement = Replacement(nameof(Targets.Named));
        Assert.Equal("Bash", ((Card)replacement.Invoke(null, ["Bash"])!).Name);
    }

    [Fact]
    public void ReplacementPassesAnInArgumentThroughAnInterface()
    {
        var replacement = Replacement(nameof(Targets.Scored));
        Assert.Equal(7, replacement.Invoke(null, [3, 4]));
    }

    // Mono's reflection aborts the process on a parameter flagged as having a default value with none stored, as when an
    // exception's stack trace names the replacement.
    [Fact]
    public void ReplacementClaimsADefaultValueOnlyWithTheValue()
    {
        var replacement = Replacement(nameof(Targets.Counted));
        var parameter = Assert.Single(replacement.GetParameters());
        Assert.Equal(parameter.HasDefaultValue, parameter.Attributes.HasFlag(ParameterAttributes.HasDefault));
        Assert.Equal(2, replacement.Invoke(null, [new[] { 1, 2 }]));
    }

    [Fact]
    public void PatchingAndIdentifiableNeverInitializeMonoModPlatformTriple()
    {
        var replacement = Replacement(nameof(Targets.Named));
        Assert.Same(typeof(Targets).GetMethod(nameof(Targets.Named)), Harmony.GetOriginalMethod(replacement));
        Assert.Same(replacement, replacement.Identifiable());

        var inherited = typeof(DerivedTarget).GetMethod(nameof(BaseTarget.BaseValue))!;
        Assert.Equal(typeof(DerivedTarget), inherited.ReflectedType);
        var identified = inherited.Identifiable();
        Assert.Equal(typeof(BaseTarget), identified.ReflectedType);
        Assert.Equal(typeof(BaseTarget), identified.DeclaringType);

        var inheritedOpenGeneric = typeof(DerivedTarget).GetMethod(nameof(BaseTarget.GenericValue))!;
        var identifiedOpenGeneric = inheritedOpenGeneric.Identifiable();
        Assert.Equal(typeof(BaseTarget), identifiedOpenGeneric.ReflectedType);
        Assert.Equal(typeof(BaseTarget), identifiedOpenGeneric.DeclaringType);

        var inheritedGeneric = inheritedOpenGeneric.MakeGenericMethod(typeof(int));
        var identifiedGeneric = inheritedGeneric.Identifiable();
        Assert.Equal(typeof(BaseTarget), identifiedGeneric.ReflectedType);
        Assert.Equal(typeof(BaseTarget), identifiedGeneric.DeclaringType);

        var inheritedFromGenericBase = typeof(DerivedFromGenericBase).GetMethod(nameof(GenericBaseTarget<string>.Item))!;
        var identifiedFromGenericBase = inheritedFromGenericBase.Identifiable();
        Assert.Equal(typeof(GenericBaseTarget<string>), identifiedFromGenericBase.ReflectedType);
        Assert.Equal(typeof(GenericBaseTarget<string>), identifiedFromGenericBase.DeclaringType);

        var inheritedFromOpenGenericBase = typeof(DerivedOpenGeneric<>).GetMethod(nameof(GenericBaseTarget<object>.Item))!;
        var identifiedFromOpenGenericBase = inheritedFromOpenGenericBase.Identifiable();
        Assert.Equal(inheritedFromOpenGenericBase.DeclaringType, identifiedFromOpenGenericBase.ReflectedType);
        Assert.Equal(inheritedFromOpenGenericBase.DeclaringType, identifiedFromOpenGenericBase.DeclaringType);

        var dynamicMethod = new DynamicMethod("DynamicIdentifiable", typeof(void), Type.EmptyTypes);
        Assert.Same(dynamicMethod, dynamicMethod.Identifiable());
        Assert.Throws<ArgumentNullException>(() => ((MethodInfo)null!).Identifiable());

        var tripleType = typeof(Harmony).Assembly.GetType("MonoMod.Core.Platforms.PlatformTriple")!;
        var lazyCurrent = tripleType.GetField("lazyCurrent", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Null(lazyCurrent.GetValue(null));
    }

    private static MethodInfo Replacement(string target)
    {
        MethodBase? replacement = null;
        HostDetour.Apply = (_, made) => replacement = made;
        new Harmony("harmony-edit-tests").Patch(typeof(Targets).GetMethod(target), postfix: new HarmonyMethod(typeof(ReplacementTests), nameof(Postfix)));
        return (MethodInfo)replacement!;
    }

    private static void Postfix()
    {
    }
}

public sealed class Card
{
    public string Name { get; init; } = "";
}

public readonly record struct Pair(int A, int B);

// Only a virtual method's `in` parameter carries modreq(InAttribute).
public interface IScore
{
    int Total(in Pair pair);
}

public sealed class Sum : IScore
{
    public int Total(in Pair pair) => pair.A + pair.B;
}

public static class Targets
{
    public static Card Named(string name) => new() { Name = name };

    public static int Scored(int a, int b) => ((IScore)new Sum()).Total(new Pair(a, b));

    public static int Counted(int[]? values = null) => values?.Length ?? 0;
}

public class BaseTarget
{
    public int BaseValue() => 1;
    public T GenericValue<T>(T value) => value;
}

public sealed class DerivedTarget : BaseTarget;

public class GenericBaseTarget<T>
{
    public T Item(T value) => value;
}

public sealed class DerivedFromGenericBase : GenericBaseTarget<string>;

public sealed class DerivedOpenGeneric<T> : GenericBaseTarget<T>;
