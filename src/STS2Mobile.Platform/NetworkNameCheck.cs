using System.Net;
using System.Runtime.InteropServices;

namespace STS2Mobile.Platform;

/// <summary>
/// The rule every .NET name lookup and connection asks on the phone, whatever the caller's proxy or handler settings: the Mono
/// library sends .NET's calls of libSystem.Native's lookup and connect through <c>tools/mono/network_check.c</c>, which looks a
/// name up only when the rule allows it and connects only to loopback or to an address an allowed lookup returned, putting any
/// other address to the rule as text. The rule never allows an address. Installed once, before the game starts: the first
/// install wins, so a later one cannot replace it, though code that changes private state by reflection can. Code that makes
/// system calls itself is not checked.
/// </summary>
public static unsafe partial class NetworkNameCheck
{
    private static Func<string, bool>? _rule;

    /// <summary>Told each refused name or address. What it throws is ignored.</summary>
    public static event Action<string>? Refused;

    /// <summary>Installs the rule. False when one already is, or off the phone, where .NET is not linked with the check.</summary>
    public static bool Install(Func<string, bool> rule)
    {
        if (!OperatingSystem.IsIOS() || Interlocked.CompareExchange(ref _rule, rule, null) != null) return false;
        return InstallCheck(&Check) != 0;
    }

    internal static bool Allows(Func<string, bool> rule, string host)
    {
        bool allowed;
        try { allowed = !IPAddress.TryParse(host, out _) && rule(host); }
        catch (Exception) { allowed = false; }
        if (allowed) return true;
        try { Refused?.Invoke(host); }
        catch (Exception) { }
        return false;
    }

    [UnmanagedCallersOnly]
    private static int Check(byte* host) => Allows(_rule!, Marshal.PtrToStringUTF8((nint)host) ?? "") ? 1 : 0;

    [LibraryImport("libsts2_network", EntryPoint = "sts2_network_check_install")]
    private static partial int InstallCheck(delegate* unmanaged<byte*, int> check);
}
