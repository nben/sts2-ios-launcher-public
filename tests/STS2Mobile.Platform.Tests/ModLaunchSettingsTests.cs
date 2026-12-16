using System.Reflection;
using System.Reflection.Emit;
using STS2Mobile.ModApi;
using STS2Mobile.Platform;

namespace STS2Mobile.Platform.Tests;

public sealed class ModLaunchSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mod-choice-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void MissingOrInvalidChoiceLeavesModsOff()
    {
        Assert.False(ModLaunchSettings.Read(_folder));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, ModLaunchSettings.FileName), "unexpected");
        Assert.False(ModLaunchSettings.Read(_folder));
    }

    [Fact]
    public void ChoiceSurvivesReopeningAndCanBeTurnedOffAgain()
    {
        ModLaunchSettings.Write(_folder, true);
        Assert.True(ModLaunchSettings.Read(_folder));
        ModLaunchSettings.Write(_folder, false);
        Assert.False(ModLaunchSettings.Read(_folder));
        Assert.False(File.Exists(Path.Combine(_folder, ModLaunchSettings.FileName + ".partial")));
    }

    [Fact]
    public void OffModeDoesNotReadCodeOrExposeExistingPacksToTheGame()
    {
        string mods = Path.Combine(_folder, "mods");
        Directory.CreateDirectory(mods);
        string pack = Path.Combine(mods, "Existing.pck");
        File.WriteAllText(pack, "existing pack");
        ModLaunchSettings.Capture(_folder, "0");
        bool loaded = false;
        Assert.Throws<InvalidOperationException>(() => BuiltInMods.Register([], _ =>
        {
            loaded = true;
            return typeof(ModLaunchSettingsTests).Assembly;
        }, _ => { }));
        Assert.False(loaded);
        Assert.False(BuiltInMods.AssemblyFileExists(new object(), Path.Combine(mods, "Existing.dll")));
        Assert.Throws<InvalidOperationException>(() => BuiltInMods.LoadFromAssemblyPath(
            System.Runtime.Loader.AssemblyLoadContext.Default, Path.Combine(mods, "Existing.dll")));
        string anchor = BuiltInMods.ModLoaderAnchor();
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(anchor)!, "mods")));
        Assert.NotEqual(_folder, Path.GetDirectoryName(anchor));
        BuiltInMods.WriteManifests(mods);
        Assert.Equal("existing pack", File.ReadAllText(pack));
        Assert.Single(Directory.EnumerateFiles(mods));
        // A choice for the next launch cannot change an assembly already selected in this one.
        ModLaunchSettings.Write(_folder, true);
        Assert.False(ModLaunchSettings.Enabled);
        Assert.Equal(ModLaunchSettings.PlainAssembly, ModLaunchSettings.AssemblyFile);
    }

    [Fact]
    public void AnImportedModWithCodeLoadsItsOwnDllFromTheModsFolderAndPatchesThroughTheHost()
    {
        string mods = Path.Combine(_folder, "mods");
        ModLaunchSettings.Capture(_folder, "1");
        BuiltInMods.WriteManifests(mods);
        string name = "Plain" + Guid.NewGuid().ToString("N");
        string dll = SaveAssembly(Path.Combine(mods, name), name);
        string outside = Path.Combine(_folder, name + ".dll");
        File.Copy(dll, outside);
        string nested = Path.Combine(mods, name, "data", name + ".dll"), packOnly = Path.Combine(mods, "PackOnly", "PackOnly.dll"), loose = Path.Combine(mods, "Loose", "Loose.dll");
        foreach (string other in new[] { nested, packOnly, loose })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            File.Copy(dll, other);
        }
        BuiltInMods.UseImported([(name, true), ("PackOnly", false)]);
        var patched = new List<(string, System.Reflection.Assembly)>();
        var seen = new List<System.Reflection.Assembly>();

        Assert.Null(BuiltInMods.UseRuntimePatching(new Version(2, 4, 2, 0), new Version(2, 4, 2, 0), (id, assembly) => patched.Add((id, assembly)), seen.Add));

        Assert.True(BuiltInMods.AssemblyFileExists(new object(), dll));
        Assert.False(BuiltInMods.AssemblyFileExists(new object(), Path.Combine(mods, "Missing", "Missing.dll")));
        foreach (string other in new[] { outside, nested, packOnly, loose })
        {
            Assert.False(BuiltInMods.AssemblyFileExists(new object(), other));
            Assert.Throws<NotSupportedException>(() => BuiltInMods.LoadFromAssemblyPath(System.Runtime.Loader.AssemblyLoadContext.Default, other));
        }
        var loaded = BuiltInMods.LoadFromAssemblyPath(System.Runtime.Loader.AssemblyLoadContext.Default, dll);
        Assert.Equal(name, loaded.GetName().Name);
        Assert.Equal([loaded], seen);
        BuiltInMods.PatchAll(BuiltInMods.CreatePatcher("author." + name), loaded);
        Assert.Equal([("author." + name, loaded)], patched);
    }

    [Fact]
    public void TheLoaderReadsOnlyTheManifestsTheAppPublished()
    {
        string mods = Path.Combine(_folder, "mods");
        ModLaunchSettings.Capture(_folder, "1");
        BuiltInMods.WriteManifests(mods);
        BuiltInMods.UseImported([("Nice", false)]);

        Assert.True(BuiltInMods.ReadsManifest(Path.Combine(mods, "Nice", "Nice.json")));
        Assert.True(BuiltInMods.ReadsManifest(Path.Combine(mods.StartsWith("/var/") ? "/private" + mods : mods, "Nice", "Nice.json")));
        Assert.False(BuiltInMods.ReadsManifest(Path.Combine(mods, "Nice", "data", "Hidden Mod.json")));
        Assert.False(BuiltInMods.ReadsManifest(Path.Combine(mods, "Nice", "data", "Nice.json")));
        Assert.False(BuiltInMods.ReadsManifest(Path.Combine(mods, "Nice", "Other.json")));
        Assert.False(BuiltInMods.ReadsManifest(Path.Combine(mods, "Loose", "Loose.json")));
        Assert.False(BuiltInMods.ReadsManifest(Path.Combine(mods, "Nice.json")));

        BuiltInMods.UseImported([]);
        Assert.False(BuiltInMods.ReadsManifest(Path.Combine(mods, "Nice", "Nice.json")));
    }

    [Fact]
    public void LibraryLoadedFromAModsOwnFolderIsSeenAndOneFromElsewhereIsNot()
    {
        string mods = Path.Combine(_folder, "mods");
        ModLaunchSettings.Capture(_folder, "1");
        BuiltInMods.WriteManifests(mods);
        string library = SaveAssembly(Path.Combine(mods, "Mod", "lib", "1.0"), "Library" + Guid.NewGuid().ToString("N"));
        string elsewhere = SaveAssembly(_folder, "Elsewhere" + Guid.NewGuid().ToString("N"));
        var seen = new List<System.Reflection.Assembly>();
        Assert.Null(BuiltInMods.UseRuntimePatching(new Version(2, 4, 2, 0), new Version(2, 4, 2, 0), (_, _) => { }, seen.Add));

        // macOS, like iOS, has its temporary folder at /var/..., whose real path is /private/var/...
        var loaded = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(library.StartsWith("/var/") ? "/private" + library : library);
        System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(elsewhere);

        Assert.Equal([loaded], seen);
        Assert.Equal("Mod", BuiltInMods.ModOfFile(loaded.Location));
        Assert.Null(BuiltInMods.ModOfFile(elsewhere));
        Assert.Null(BuiltInMods.ModOfFile(Path.Combine(mods, "Loose.dll")));
    }

    private static string SaveAssembly(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        string dll = Path.Combine(folder, name + ".dll");
        var builder = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName(name), typeof(object).Assembly);
        builder.DefineDynamicModule(name).DefineType(name + ".Entry", System.Reflection.TypeAttributes.Public).CreateType();
        builder.Save(dll);
        return dll;
    }

    private sealed class RelayApprovals : Dictionary<string, string>, IRelayPermissions
    {
        public string? Read(string id) => this.GetValueOrDefault(id);
        public void Write(string id, string decision) => this[id] = decision;
    }

    /// <summary>An assembly whose <c>Caller.Get</c> asks the app for its relay.</summary>
    private static string SaveRelayCaller(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        string dll = Path.Combine(folder, name + ".dll");
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var type = builder.DefineDynamicModule(name).DefineType("Caller", TypeAttributes.Public);
        var il = type.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Static, typeof(IRelayTransport), Type.EmptyTypes).GetILGenerator();
        il.Emit(OpCodes.Call, typeof(Multiplayer).GetMethod(nameof(Multiplayer.GetRelay))!);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        builder.Save(dll);
        return dll;
    }

    private static Func<IRelayTransport?> RelayOf(string dll, System.Runtime.Loader.AssemblyLoadContext? context = null) =>
        (context ?? System.Runtime.Loader.AssemblyLoadContext.Default).LoadFromAssemblyPath(dll).GetType("Caller")!.GetMethod("Get")!.CreateDelegate<Func<IRelayTransport?>>();

    [Fact]
    public void AnImportedModWithCodeGetsTheRelayApprovedForItAndNothingElseDoes()
    {
        string mods = Path.Combine(_folder, "mods"), inputs = Path.Combine(_folder, "mod-inputs");
        ModLaunchSettings.Capture(_folder, "1");
        BuiltInMods.WriteManifests(mods);
        string approved = "Approved" + Guid.NewGuid().ToString("N"), refused = "Refused" + Guid.NewGuid().ToString("N"), other = "Other" + Guid.NewGuid().ToString("N");
        var approvals = new RelayApprovals { [approved] = "+relay.example.test", [refused] = "-relay.example.test" };
        foreach (string id in new[] { approved, refused })
        {
            Directory.CreateDirectory(Path.Combine(inputs, id));
            File.WriteAllText(Path.Combine(inputs, id, id + ".cfg"), "relay = wss://relay.example.test");
        }
        var approvedMod = RelayOf(SaveRelayCaller(Path.Combine(mods, approved), approved));
        var refusedMod = RelayOf(SaveRelayCaller(Path.Combine(mods, refused), refused));
        var approvedModsLibrary = RelayOf(SaveRelayCaller(Path.Combine(mods, approved, "lib"), "Library" + Guid.NewGuid().ToString("N")));
        // Another mod's own DLL whose assembly takes the approved mod's name, in a context of its own, since the default one has that name.
        string impostor = Path.Combine(mods, other, other + ".dll");
        File.Move(SaveRelayCaller(Path.Combine(mods, other), approved), impostor);
        var namedLikeTheApprovedMod = RelayOf(impostor, new System.Runtime.Loader.AssemblyLoadContext(other));
        BuiltInMods.UseImported([(approved, true), (refused, true), (other, true)]);
        Assert.Null(BuiltInMods.UseRuntimePatching(new Version(2, 4, 2, 0), new Version(2, 4, 2, 0), (_, _) => { }, _ => { }));

        PhoneRelayConnector.Register(inputs, approvals);
        try
        {
            Assert.NotNull(approvedMod());
            Assert.Null(refusedMod());
            Assert.Null(approvedModsLibrary());
            Assert.Null(namedLikeTheApprovedMod());
            Assert.Null(Multiplayer.GetRelay());
            Assert.True(PhoneRelayConnector.IsApprovedHost("relay.example.test"));
        }
        finally
        {
            BuiltInMods.UseImported([]);
            PhoneRelayConnector.Register(inputs, approvals);
        }
        Assert.Null(approvedMod());
        Assert.False(PhoneRelayConnector.IsApprovedHost("relay.example.test"));
    }

    [Fact]
    public void ModThatIsNotWovenStaysOffWhenTheGameUsesAnotherHarmony()
    {
        string mods = Path.Combine(_folder, "mods");
        ModLaunchSettings.Capture(_folder, "1");
        BuiltInMods.WriteManifests(mods);
        string dll = Path.Combine(mods, "Plain", "Plain.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, [0]);
        BuiltInMods.UseImported([("Plain", true)]);
        Assert.Null(BuiltInMods.UseRuntimePatching(new Version(2, 4, 2, 0), new Version(2, 4, 2, 0), (_, _) => { }, _ => { }));
        Assert.True(BuiltInMods.AssemblyFileExists(new object(), dll));

        string? reason = BuiltInMods.UseRuntimePatching(new Version(2, 5, 0, 0), new Version(2, 4, 2, 0), (_, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException());

        Assert.Contains("Harmony 2.5.0.0", reason);
        Assert.Contains("Harmony 2.4.2.0", reason);
        Assert.False(BuiltInMods.AssemblyFileExists(new object(), dll));
        Assert.NotNull(BuiltInMods.UseRuntimePatching(null, new Version(2, 4, 2, 0), (_, _) => { }, _ => { }));
        Assert.False(BuiltInMods.AssemblyFileExists(new object(), dll));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
