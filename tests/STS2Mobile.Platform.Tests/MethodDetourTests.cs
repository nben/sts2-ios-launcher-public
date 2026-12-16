using System.Reflection;
using System.Runtime.CompilerServices;

namespace STS2Mobile.Platform.Tests;

// A redirect lasts for the rest of the process, so each test has target methods of its own. The tests share one detour
// because every update must follow the one before it, and the tests of one class never run at the same time.
public class MethodDetourTests
{
    private static readonly MethodDetour Detour = new(typeof(MethodDetourTests).Assembly, typeof(MethodDetourTests).Assembly.Location);

    [Fact]
    public void RedirectedMethodsKeepTheirNames()
    {
        Redirect((Method(typeof(Named), nameof(Named.Apple)), Pointer(nameof(CallerName))));
        Redirect((Method(typeof(Named), nameof(Named.Banana)), Pointer(nameof(CallerName))));
        Redirect((Method(typeof(Named), nameof(Named.Cherry)), Pointer(nameof(CallerName))));
        Assert.Equal(("Apple", "Banana", "Cherry"), (Named.Apple(), Named.Banana(), Named.Cherry()));
    }

    private static string CallerName() => new System.Diagnostics.StackTrace().GetFrame(1)!.GetMethod()!.Name;

    [Fact]
    public void StaticMethodRunsItsReplacement()
    {
        Assert.Equal(7, Sum(3, 4));
        Redirect((Method(typeof(StaticTarget), nameof(StaticTarget.Sum)), Pointer(nameof(Product))));
        Assert.Equal(12, Sum(3, 4));
    }

    [Fact]
    public void ClassMethodPassesItsInstanceFirst()
    {
        Assert.Equal(6, Attack(new Fighter(1), 5));
        Redirect((Method(typeof(Fighter), nameof(Fighter.Attack)), Pointer(nameof(AttackBonusFirst))));
        Assert.Equal(105, Attack(new Fighter(1), 5));
        Assert.Equal(205, Attack(new Fighter(2), 5));
    }

    [Fact]
    public void StructMethodChangesTheCallersValue()
    {
        Assert.Equal((58, 58), CountUp(50, 8));
        Redirect((Method(typeof(Tally), nameof(Tally.Add)), Pointer(nameof(Subtract))));
        Assert.Equal((42, 42), CountUp(50, 8));
    }

    [Fact]
    public void ManyArgumentsArriveInOrderAndByReference()
    {
        Assert.Equal("cat 25 original", Record(new Recorder("cat"), 10));
        Redirect((Method(typeof(Recorder), nameof(Recorder.Record)), Pointer(nameof(RecordInOrder))));
        Assert.Equal("cat patched 20 12345", Record(new Recorder("cat"), 10));
    }

    [Fact]
    public void OneUpdateRedirectsSeveralMethods()
    {
        Redirect(
            (Method(typeof(Batch), nameof(Batch.Third)), Pointer(nameof(ThirdPatched))),
            (Method(typeof(Batch), nameof(Batch.Second)), Pointer(nameof(SecondPatched))),
            (Method(typeof(Batch), nameof(Batch.First)), Pointer(nameof(FirstPatched))));
        Assert.Equal("first 2 second patched three third patched", BatchResults(1, "three"));
    }

    [Fact]
    public void LaterUpdatesKeepEarlierRedirects()
    {
        var alpha = Method(typeof(Chain), nameof(Chain.Alpha));
        Redirect((alpha, Pointer(nameof(Ten))));
        Assert.Equal((10, 2), ChainResults());
        Redirect((Method(typeof(Chain), nameof(Chain.Beta)), Pointer(nameof(Twenty))));
        Assert.Equal((10, 20), ChainResults());
        Redirect((alpha, Pointer(nameof(Thirty))));
        Assert.Equal((30, 20), ChainResults());
    }

    [Fact]
    public void UpdateWithoutRedirectsLeavesLaterOnesWorking()
    {
        Redirect((Method(typeof(Quiet), nameof(Quiet.Before)), Pointer(nameof(Ten))));
        Detour.Redirect([]);
        Assert.Equal((10, 2), QuietResults());
        Redirect((Method(typeof(Quiet), nameof(Quiet.After)), Pointer(nameof(Twenty))));
        Assert.Equal((10, 20), QuietResults());
    }

    [Fact]
    public void GenericMethodsAndMethodsOfGenericTypesAreRefused()
    {
        var pointer = Pointer(nameof(Ten));
        Assert.Throws<NotSupportedException>(() => Redirect((Method(typeof(Refused), nameof(Refused.Echo)), pointer)));
        Assert.Throws<NotSupportedException>(() => Redirect((typeof(Box<>).GetMethod(nameof(Box<int>.Size))!, pointer)));
        Assert.Throws<NotSupportedException>(() => Redirect((typeof(Box<>).GetMethod(nameof(Box<int>.Empty))!, pointer)));
    }

    [Fact]
    public void SameMethodTwiceOrAMethodOfAnotherAssemblyIsRefused()
    {
        var plain = Method(typeof(Refused), nameof(Refused.Plain));
        Assert.Throws<ArgumentException>(() => Redirect((plain, Pointer(nameof(Ten))), (plain, Pointer(nameof(Twenty)))));
        Assert.Throws<ArgumentException>(() => Redirect((Method(typeof(MethodDetour), nameof(MethodDetour.FunctionPointer)), Pointer(nameof(Ten)))));
        Assert.Equal(1, Plain());
    }

    [Fact]
    public void RefusedUpdateLeavesTheDetourWorking()
    {
        Assert.Throws<NotSupportedException>(() => Redirect(
            (Method(typeof(Refused), nameof(Refused.Plain)), Pointer(nameof(Ten))),
            (Method(typeof(Refused), nameof(Refused.Echo)), Pointer(nameof(Ten)))));
        Assert.Equal(1, Plain());
        Redirect((Method(typeof(Refused), nameof(Refused.Later)), Pointer(nameof(Twenty))));
        Assert.Equal(20, Later());
    }

    private static void Redirect(params (MethodBase Source, IntPtr Target)[] redirects) => Detour.Redirect(redirects);

    private static MethodInfo Method(Type type, string name) =>
        type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)!;

    private static IntPtr Pointer(string replacement) => MethodDetour.FunctionPointer(Method(typeof(MethodDetourTests), replacement));

    // A caller compiled before an update may keep the old body inlined, so every call goes through a caller of its own.
    [MethodImpl(MethodImplOptions.NoInlining)] private static int Sum(int a, int b) => StaticTarget.Sum(a, b);
    [MethodImpl(MethodImplOptions.NoInlining)] private static int Attack(Fighter fighter, int damage) => fighter.Attack(damage);
    [MethodImpl(MethodImplOptions.NoInlining)] private static (int, int) CountUp(int start, int step)
    {
        var tally = new Tally { Count = start };
        var result = tally.Add(step);
        return (result, tally.Count);
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static string Record(Recorder recorder, int total)
    {
        var name = recorder.Record(1, 2, 3, 4, 5, ref total, out var note);
        return $"{name} {total} {note}";
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static string BatchResults(int value, string text) =>
        $"{Batch.First(value)} {new Batch().Second(text)} {Batch.Third()}";
    [MethodImpl(MethodImplOptions.NoInlining)] private static (int, int) ChainResults() => (Chain.Alpha(), Chain.Beta());
    [MethodImpl(MethodImplOptions.NoInlining)] private static (int, int) QuietResults() => (Quiet.Before(), Quiet.After());
    [MethodImpl(MethodImplOptions.NoInlining)] private static int Plain() => Refused.Plain();
    [MethodImpl(MethodImplOptions.NoInlining)] private static int Later() => Refused.Later();

    private static int Product(int a, int b) => a * b;
    private static int Subtract(ref Tally tally, int step) => tally.Count -= step;
    private static int AttackBonusFirst(Fighter fighter, int damage) => fighter.Bonus * 100 + damage;
    private static string RecordInOrder(Recorder recorder, int a, int b, int c, int d, int e, ref int total, out string note)
    {
        total *= 2;
        note = $"{a}{b}{c}{d}{e}";
        return recorder.Name + " patched";
    }
    private static string FirstPatched(int value) => $"first {value + 1}";
    private static string SecondPatched(Batch batch, string text) => $"second patched {text}";
    private static string ThirdPatched() => "third patched";
    private static int Ten() => 10;
    private static int Twenty() => 20;
    private static int Thirty() => 30;
}

public static class StaticTarget
{
    public static int Sum(int a, int b) => a + b;
}

public class Fighter(int bonus)
{
    public int Bonus { get; } = bonus;
    public int Attack(int damage) => damage + Bonus;
}

public struct Tally
{
    public int Count;
    public int Add(int step) => Count += step;
}

public class Recorder(string name)
{
    public string Name { get; } = name;

    public string Record(int a, int b, int c, int d, int e, ref int total, out string note)
    {
        total += a + b + c + d + e;
        note = "original";
        return Name;
    }
}

public class Batch
{
    public static string First(int value) => $"first {value}";
    public string Second(string text) => $"second {text}";
    public static string Third() => "third";
}

public static class Chain
{
    public static int Alpha() => 1;
    public static int Beta() => 2;
}

public static class Quiet
{
    public static int Before() => 1;
    public static int After() => 2;
}

public static class Refused
{
    public static int Plain() => 1;
    public static T Echo<T>(T value) => value;
    public static int Later() => 2;
}

public class Box<T>
{
    public int Size() => 1;
    public static int Empty() => 0;
}

public static class Named
{
    public static string Apple() => "a";
    public static string Banana() => "b";
    public static string Cherry() => "c";
}
