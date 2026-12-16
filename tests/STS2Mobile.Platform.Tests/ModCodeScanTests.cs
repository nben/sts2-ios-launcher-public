using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using STS2Mobile.ModApi;

namespace STS2Mobile.Platform.Tests;

public class ModCodeScanTests
{
    private static readonly Assembly Godot = GodotStandIn();

    private static readonly Dictionary<string, MemberInfo> References = new()
    {
        ["HttpClient"] = typeof(HttpClient),
        ["TcpListener"] = typeof(TcpListener),
        ["Socket.Bind"] = typeof(Socket).GetMethod(nameof(Socket.Bind))!,
        ["NativeLibrary.Load"] = typeof(NativeLibrary).GetMethod(nameof(NativeLibrary.Load), [typeof(string)])!,
        ["NativeLibrary.SetDllImportResolver"] = typeof(NativeLibrary).GetMethod(nameof(NativeLibrary.SetDllImportResolver))!,
        ["STS2Mobile.Platform"] = typeof(ModPackageImport),
        ["STS2Mobile.ModApi"] = typeof(IRelayTransport),
        ["Godot.HttpRequest"] = Godot.GetType("Godot.HttpRequest")!,
        ["Godot.TcpServer"] = Godot.GetType("Godot.TcpServer")!,
        ["Godot.OS.ShellOpen"] = Godot.GetType("Godot.OS")!.GetMethod("ShellOpen")!,
    };

    /// <summary>A GodotSharp with only the types the tests name, since the scan matches Godot's types by name.</summary>
    private static Assembly GodotStandIn()
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName("GodotSharp"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("GodotSharp");
        module.DefineType("Godot.HttpRequest", TypeAttributes.Public).CreateType();
        module.DefineType("Godot.TcpServer", TypeAttributes.Public).CreateType();
        var os = module.DefineType("Godot.OS", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        os.DefineMethod("ShellOpen", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(string)]).GetILGenerator().Emit(OpCodes.Ret);
        os.CreateType();
        using var stream = new MemoryStream();
        builder.Save(stream);
        stream.Position = 0;
        return new AssemblyLoadContext("GodotSharp", isCollectible: true).LoadFromStream(stream);
    }

    /// <summary>An assembly whose one method takes a token of each member, so its metadata references them and nothing else.</summary>
    internal static byte[] Assembly(MemberInfo[] references, bool nativeImport = false)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Probe"), typeof(object).Assembly);
        var type = builder.DefineDynamicModule("Probe").DefineType("Probe.Code", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var il = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static).GetILGenerator();
        foreach (var reference in references)
        {
            if (reference is Type referenced) il.Emit(OpCodes.Ldtoken, referenced);
            else il.Emit(OpCodes.Ldtoken, (MethodInfo)reference);
            il.Emit(OpCodes.Pop);
        }
        il.Emit(OpCodes.Ret);
        if (nativeImport)
            type.DefinePInvokeMethod("getpid", "libc", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard, typeof(int), Type.EmptyTypes, CallingConvention.Cdecl, CharSet.Ansi);
        type.CreateType();
        using var stream = new MemoryStream();
        builder.Save(stream);
        return stream.ToArray();
    }

    private static ModCodeReach Scan(byte[] bytes) => ModCodeScan.Scan(new MemoryStream(bytes));

    [Theory]
    [InlineData("HttpClient", ModCodeReach.Network)]
    [InlineData("TcpListener", ModCodeReach.Network | ModCodeReach.Listens)]
    [InlineData("Socket.Bind", ModCodeReach.Network | ModCodeReach.Listens)]
    [InlineData("NativeLibrary.Load", ModCodeReach.NativeCode)]
    [InlineData("NativeLibrary.SetDllImportResolver", ModCodeReach.None)]
    [InlineData("STS2Mobile.Platform", ModCodeReach.AppCode)]
    [InlineData("STS2Mobile.ModApi", ModCodeReach.None)]
    [InlineData("Godot.HttpRequest", ModCodeReach.Network)]
    [InlineData("Godot.TcpServer", ModCodeReach.Network | ModCodeReach.Listens)]
    [InlineData("Godot.OS.ShellOpen", ModCodeReach.OtherApps)]
    public void NamesWhatAnAssemblyReferences(string reference, ModCodeReach reach) =>
        Assert.Equal(reach, Scan(Assembly([References[reference]])));

    [Fact]
    public void ANativeImportIsNativeCode() => Assert.Equal(ModCodeReach.NativeCode, Scan(Assembly([], nativeImport: true)));

    [Fact]
    public void AFileThatIsNotAnAssemblyReachesNothing() => Assert.Equal(ModCodeReach.None, Scan([1, 2, 3]));

    [Fact]
    public void ADamagedAssemblyDoesNotStopTheImport()
    {
        byte[] probe = Assembly([References["HttpClient"], References["Godot.OS.ShellOpen"]], nativeImport: true);
        for (int length = 0; length < probe.Length; length += 16) Scan(probe[..length]);
        var random = new Random(119);
        for (int i = 0; i < 5000; i++)
        {
            byte[] damaged = (byte[])probe.Clone();
            for (int changes = random.Next(1, 8); changes > 0; changes--) damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            Scan(damaged);
        }
    }

    [Fact]
    public void AnAssemblyTooLargeToReadIsSaidToBe() => Assert.Equal(ModCodeReach.TooLarge, Scan(new byte[ModCodeScan.MaxBytes + 1]));

    [Fact]
    public void BoundedScanEnforcesRemainingBudgetAndStopsEarly()
    {
        byte[] probe = Assembly([References["HttpClient"]]);
        long budget = probe.Length;
        Assert.Equal(ModCodeReach.Network, ModCodeScan.Scan(new MemoryStream(probe), ref budget));
        Assert.Equal(0, budget);

        long smallBudget = 64;
        using var capped = new CountingReadStream(new byte[4096]);
        Assert.Throws<InvalidDataException>(() => ModCodeScan.Scan(capped, ref smallBudget));
        Assert.True(capped.TotalRead <= 65);

        using var compressed = new MemoryStream();
        using (var deflate = new System.IO.Compression.DeflateStream(compressed, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(new byte[1 << 20]);
        compressed.Position = 0;
        using var deflateBomb = new System.IO.Compression.DeflateStream(compressed, System.IO.Compression.CompressionMode.Decompress);
        long deflateBudget = 4_096;
        Assert.Throws<InvalidDataException>(() => ModCodeScan.Scan(deflateBomb, ref deflateBudget));
        Assert.True(deflateBudget < 0);
    }

    [Fact]
    public void SharedPackageAssemblyIsScannedOnceWithinBudget()
    {
        byte[] probe = Assembly([References["HttpClient"]]);
        int opens = 0;
        var source = new PackageSource("Shared/Net.dll", probe.Length, () =>
        {
            opens++;
            return new MemoryStream(probe);
        });
        var cache = new Dictionary<string, ModCodeReach>(StringComparer.OrdinalIgnoreCase);
        long budget = probe.Length;

        Assert.Equal(ModCodeReach.Network, ModCode.Scan([source], cache, ref budget));
        Assert.Equal(ModCodeReach.Network, ModCode.Scan([source], cache, ref budget));
        Assert.Equal(1, opens);
        Assert.Equal(0, budget);
    }

    private sealed class CountingReadStream(byte[] data) : MemoryStream(data)
    {
        public long TotalRead { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            TotalRead += read;
            return read;
        }
    }
}
