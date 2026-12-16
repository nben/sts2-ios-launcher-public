using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace STS2Mobile.Platform;

/// <summary>What a mod's code reaches beyond the game, as far as its assemblies' references show. Nothing is refused for it.</summary>
[Flags]
public enum ModCodeReach
{
    None = 0,
    Network = 1,
    Listens = 2,
    NativeCode = 4,
    AppCode = 8,
    OtherApps = 16,
    TooLarge = 32,
}

/// <summary>
/// Reads an assembly's metadata, without loading or running it, for references to the network, native code, the app's private
/// assemblies and other apps. A mod can still reach these through reflection or the game's own code, so finding nothing does not
/// mean the mod reaches nothing.
/// </summary>
internal static class ModCodeScan
{
    public const int MaxBytes = 64 << 20;

    private static readonly HashSet<string> NetworkTypes = [
        "Godot.HttpRequest", "Godot.HttpClient", "Godot.StreamPeerTcp", "Godot.StreamPeerTls", "Godot.PacketPeerUdp", "Godot.WebSocketPeer",
        "Godot.WebSocketMultiplayerPeer", "Godot.ENetConnection", "Godot.ENetMultiplayerPeer", "Godot.ENetPacketPeer", "Godot.WebRtcPeerConnection",
        "Godot.WebRtcMultiplayerPeer", "Godot.WebRtcDataChannel", "Godot.PacketPeerDtls", "Godot.Upnp", "Godot.UpnpDevice"];
    private static readonly HashSet<string> ListeningTypes = [
        "System.Net.HttpListener", "System.Net.Sockets.TcpListener", "Godot.TcpServer", "Godot.UdpServer", "Godot.DtlsServer"];
    private static readonly HashSet<string> ListeningMembers = [
        "System.Net.Sockets.Socket::Bind", "System.Net.Sockets.Socket::Listen", "Godot.ENetMultiplayerPeer::CreateServer",
        "Godot.WebSocketMultiplayerPeer::CreateServer"];
    // Godot's C# build gives every library a NativeLibrary.SetDllImportResolver call, so only loading a library counts.
    private static readonly HashSet<string> NativeMembers = [
        "System.Runtime.InteropServices.NativeLibrary::Load", "System.Runtime.InteropServices.NativeLibrary::TryLoad",
        "Godot.GDExtensionManager::LoadExtension"];
    // iOS starts no other process, so only opening a link in another app counts.
    private static readonly HashSet<string> OtherAppMembers = ["Godot.OS::ShellOpen", "Godot.OS::ShellShowInFileManager"];

    /// <summary>What the assembly in <paramref name="input"/> reaches; a file that is not a .NET assembly reaches nothing, since
    /// the runtime cannot load it.</summary>
    public static ModCodeReach Scan(Stream input)
    {
        long budget = long.MaxValue;
        return Scan(input, ref budget);
    }

    /// <summary>What the assembly in <paramref name="input"/> reaches while charging every decompressed byte read against
    /// <paramref name="remainingBudget"/> before loading metadata into memory.</summary>
    public static ModCodeReach Scan(Stream input, ref long remainingBudget)
    {
        if (remainingBudget < 0) throw new InvalidDataException(ModPackageImport.TooLarge);
        using var bytes = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            int assemblyRoom = MaxBytes - (int)bytes.Length;
            int maxRead = Math.Min(buffer.Length, assemblyRoom + 1);
            if (remainingBudget < maxRead) maxRead = (int)remainingBudget + 1;
            int read = input.Read(buffer, 0, maxRead);
            if (read <= 0) break;
            remainingBudget -= read;
            if (remainingBudget < 0) throw new InvalidDataException(ModPackageImport.TooLarge);
            if (bytes.Length + read > MaxBytes) return ModCodeReach.TooLarge;
            bytes.Write(buffer, 0, read);
        }
        bytes.Position = 0;
        try
        {
            using var pe = new PEReader(bytes);
            return pe.HasMetadata ? Scan(pe.GetMetadataReader()) : ModCodeReach.None;
        }
        // Damaged metadata can also overflow the reader's offset arithmetic.
        catch (Exception error) when (error is BadImageFormatException or OverflowException) { return ModCodeReach.None; }
    }

    private static ModCodeReach Scan(MetadataReader metadata)
    {
        var reach = ModCodeReach.None;
        foreach (var handle in metadata.AssemblyReferences)
        {
            string name = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
            if ((name.StartsWith("STS2Mobile.", StringComparison.OrdinalIgnoreCase) && !name.Equals("STS2Mobile.ModApi", StringComparison.OrdinalIgnoreCase))
                || name.Equals("SteamKit2", StringComparison.OrdinalIgnoreCase))
                reach |= ModCodeReach.AppCode;
        }
        if (metadata.GetTableRowCount(TableIndex.ImplMap) > 0) reach |= ModCodeReach.NativeCode;
        foreach (var handle in metadata.TypeReferences)
        {
            var (ns, full) = FullName(metadata, handle);
            if (ns == "System.Net" || ns.StartsWith("System.Net.", StringComparison.Ordinal) || NetworkTypes.Contains(full)) reach |= ModCodeReach.Network;
            if (ListeningTypes.Contains(full)) reach |= ModCodeReach.Network | ModCodeReach.Listens;
        }
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            string name = FullName(metadata, (TypeReferenceHandle)member.Parent).Full + "::" + metadata.GetString(member.Name);
            if (ListeningMembers.Contains(name)) reach |= ModCodeReach.Network | ModCodeReach.Listens;
            if (NativeMembers.Contains(name)) reach |= ModCodeReach.NativeCode;
            if (OtherAppMembers.Contains(name)) reach |= ModCodeReach.OtherApps;
        }
        return reach;
    }

    // A nested type's namespace is its outermost type's. The depth bound stops a crafted reference that names itself as its scope.
    private static (string Namespace, string Full) FullName(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var type = metadata.GetTypeReference(handle);
        string full = metadata.GetString(type.Name);
        for (int depth = 0; type.ResolutionScope.Kind == HandleKind.TypeReference; depth++)
        {
            if (depth == 64) throw new BadImageFormatException("A type reference nests too deeply.");
            type = metadata.GetTypeReference((TypeReferenceHandle)type.ResolutionScope);
            full = metadata.GetString(type.Name) + "+" + full;
        }
        string ns = metadata.GetString(type.Namespace);
        return (ns, ns.Length > 0 ? ns + "." + full : full);
    }
}
