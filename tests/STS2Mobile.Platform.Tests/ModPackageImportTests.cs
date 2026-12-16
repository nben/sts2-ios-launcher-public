using System.IO.Compression;
using System.Text;

namespace STS2Mobile.Platform.Tests;

public sealed class ModPackageImportTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("package-import-").FullName;
    private sealed class Permissions : Dictionary<string, string>, IRelayPermissions
    {
        public string? Read(string id) => this.GetValueOrDefault(id);
        public void Write(string id, string decision) => this[id] = decision;
    }
    private readonly Permissions _permissions = new();
    private string Inputs => Path.Combine(_root, "inputs");
    public void Dispose() => Directory.Delete(_root, true);
    private string Zip(params (string Name, byte[] Bytes)[] files)
    {
        string file = Path.Combine(_root, Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (name, bytes) in files) { using var output = zip.CreateEntry(name).Open(); output.Write(bytes); }
        return file;
    }
    private static byte[] Manifest(string id, bool dll = true, bool pack = false) => Encoding.UTF8.GetBytes($"{{\"id\":\"{id}\",\"has_dll\":{dll.ToString().ToLowerInvariant()},\"has_pck\":{pack.ToString().ToLowerInvariant()}}}");
    private ModImportResult Import(string path, bool replace = false) => ModPackageImport.Install(path, Inputs, replace, codeConfirmed: true);
    private string Folder(params (string Name, byte[] Bytes)[] files)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
        foreach (var (name, bytes) in files)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        return folder;
    }
    private ModImportResult ImportFolder(string folder) => ModPackageImport.InstallFromDirectory(folder, Inputs, false, codeConfirmed: true);
    private string Stored(string path) => File.ReadAllText(Path.Combine(Inputs, "Mod", path));

    // The stored (uncompressed) entries keep their real bytes while both headers claim a smaller size.
    private string ForgedZip(uint claimed, (string Name, byte[] Bytes) manifest, params (string Name, byte[] Bytes)[] storedEntries)
    {
        string file = Path.Combine(_root, Guid.NewGuid() + ".zip");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            using (var output = zip.CreateEntry(manifest.Name).Open()) output.Write(manifest.Bytes);
            foreach (var stored in storedEntries)
            {
                using var output = zip.CreateEntry(stored.Name, CompressionLevel.NoCompression).Open();
                output.Write(stored.Bytes);
            }
        }
        byte[] bytes = File.ReadAllBytes(file);
        for (int i = 0; i + 30 <= bytes.Length; i++)
        {
            uint signature = BitConverter.ToUInt32(bytes, i);
            if (signature == 0x04034b50 && BitConverter.ToUInt16(bytes, i + 8) == 0) BitConverter.GetBytes(claimed).CopyTo(bytes, i + 22);
            if (signature == 0x02014b50 && BitConverter.ToUInt16(bytes, i + 10) == 0) BitConverter.GetBytes(claimed).CopyTo(bytes, i + 24);
        }
        File.WriteAllBytes(file, bytes);
        return file;
    }

    [Fact]
    public void CodeNeedsItsOwnConfirmationBeforeAnythingIsStored()
    {
        string code = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]));
        var asked = ModPackageImport.Install(code, Inputs, replaceConfirmed: true, codeConfirmed: false);
        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, asked.Status);
        Assert.Contains("Steam sign-in", asked.Message);
        Assert.DoesNotContain("Its code", asked.Message);
        Assert.False(Directory.Exists(Path.Combine(Inputs, "Mod")));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.Install(code, Inputs, replaceConfirmed: false, codeConfirmed: true).Status);
        string broken = Zip(("Bad.json", Manifest("Bad")));
        Assert.Equal(ModImportStatus.Refused, ModPackageImport.Install(broken, Inputs, false, codeConfirmed: false).Status);
    }

    [Fact]
    public void TheCodeQuestionSaysWhatEachModsAssembliesReach()
    {
        byte[] network = ModCodeScanTests.Assembly([typeof(System.Net.Http.HttpClient)]);
        string package = Zip(("Lib/Lib.json", Manifest("Lib")), ("Lib/Lib.dll", [1]), ("Lib/shared/Net.dll", network),
            ("Plain/Plain.json", Manifest("Plain")), ("Plain/Plain.dll", [2]));
        var asked = ModPackageImport.Install(package, Inputs, replaceConfirmed: false, codeConfirmed: false);
        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, asked.Status);
        Assert.Equal("Lib and Plain contain code. A code mod runs inside the app with the same access the app has, "
            + "as code mods do on a desktop. Lib's code uses the network. The app turns away a mod's connections to sites other than Steam and Mega Crit, "
            + "but it cannot stop code written to get around that. Playing with code mods needs your Steam sign-in behind Face ID or the passcode, "
            + "and the app asks for it only when you press Play with Steam multiplayer on. Any Face ID or passcode prompt after the game has started can only come "
            + "from a mod: cancel it. A code mod that has run can change the app's copy of the game, so it can keep running after you turn it off "
            + "or delete it, also without code mods on: only deleting the app removes it for certain. Only add them if you trust where they came from.",
            asked.Message);
    }

    [Fact]
    public void CodeInputIsStoredWithoutExecutingOrChangingIt()
    {
        byte[] code = [1, 2, 3]; // Metadata validity belongs to preparation, not archive extraction.
        Assert.Equal(ModImportStatus.Installed, Import(Zip(("Mod/Mod.json", Manifest("Mod")), ("Mod/Mod.dll", code))).Status);
        Assert.Equal(code, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
    }

    [Fact]
    public void ReplacementRequiresConfirmationAndRefusalPreservesOldInputs()
    {
        Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1])));
        string update = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [2]));
        Assert.Equal(ModImportStatus.NeedsReplaceConfirmation, Import(update).Status);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
        Assert.Equal(ModImportStatus.Installed, Import(update, true).Status);
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
        string bad = Zip(("Mod.json", Manifest("Mod", pack: true)), ("Mod.dll", [3]), ("Mod.pck", [0]));
        Assert.Equal(ModImportStatus.Refused, Import(bad, true).Status);
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
        Assert.Single(Directory.GetDirectories(Inputs));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelayChoiceFollowsTheInstalledModAndItsHost(bool allow)
    {
        string Package(string id, string host) => Zip((id + ".json", Manifest(id)), (id + ".dll", [1]),
            (id + ".cfg", Encoding.UTF8.GetBytes("relay = wss://" + host)));
        string archive = Package("Mod", "relay.example.test");
        var prompts = new List<string>();
        Task<bool> Ask(ModImportResult question)
        {
            if (question.Status != ModImportStatus.NeedsRelayConfirmation) return Task.FromResult(true);
            prompts.Add(question.RelayHost!);
            Assert.Contains(question.RelayHost!, question.Message);
            return Task.FromResult(allow);
        }
        Assert.Equal(ModImportStatus.Installed, (await PickedModImport.InstallAsync(archive, Inputs, Ask, _permissions))?.Status);
        Assert.Equal(allow ? "relay.example.test" : null, RelaySettings.ApprovedHost(Inputs, "Mod", _permissions));
        await PickedModImport.InstallAsync(archive, Inputs, Ask, _permissions);
        Assert.Single(prompts);
        await PickedModImport.InstallAsync(Package("Other", "relay.example.test"), Inputs, Ask, _permissions);
        await PickedModImport.InstallAsync(Package("Mod", "new.example.test"), Inputs, Ask, _permissions);
        Assert.Equal(new[] { "relay.example.test", "relay.example.test", "new.example.test" }, prompts);
        File.WriteAllText(Path.Combine(Inputs, "Mod", "Mod.cfg"), "relay = wss://another.example.test");
        Assert.Null(RelaySettings.ApprovedHost(Inputs, "Mod", _permissions));
    }

    [Fact]
    public void ImportedFilesCannotGrantRelayApproval()
    {
        var archive = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("Mod.cfg", "relay = wss://relay.example.test"u8.ToArray()),
            (".relay-decision", "+relay.example.test"u8.ToArray()));
        Assert.Equal(ModImportStatus.NeedsRelayConfirmation, ModPackageImport.Install(archive, Inputs, false, true, [], _permissions).Status);
        archive = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("Mod.cfg", "relay = wss://relay.example.test"u8.ToArray()));
        foreach (var decision in new[] { new RelayDecision("Other", "relay.example.test", true), new RelayDecision("Mod", "other.example.test", true) })
            Assert.Equal(ModImportStatus.NeedsRelayConfirmation, ModPackageImport.Install(archive, Inputs, false, true, [decision], _permissions).Status);
        Assert.Null(RelaySettings.ApprovedHost(Inputs, "Mod", _permissions));
    }

    [Fact]
    public void InterruptedReplacementRestoresPreviousInputsAndRemovesAbandonedStaging()
    {
        Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1])));
        Directory.Move(Path.Combine(Inputs, "Mod"), Path.Combine(Inputs, ".previous-Mod"));
        string incoming = Directory.CreateDirectory(Path.Combine(Inputs, ".incoming-abandoned", "nested")).FullName;
        File.WriteAllBytes(Path.Combine(incoming, "partial.dll"), [9]);
        ModPackageImport.Recover(Inputs);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
        Assert.False(Directory.Exists(Path.Combine(Inputs, ".incoming-abandoned")));
        Assert.Single(Directory.GetDirectories(Inputs));
    }

    [Fact]
    public void RemovingResourceInputDoesNotDeleteNewCodeManifest()
    {
        string mods = Path.Combine(_root, "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Art"));
        File.WriteAllText(Path.Combine(mods, ".imported-resources"), "Art\n");
        File.WriteAllText(Path.Combine(mods, "Art", "Art.json"), "new code manifest");
        ModPackageImport.PublishMods(Inputs, mods, ["Art"]);
        Assert.Equal("new code manifest", File.ReadAllText(Path.Combine(mods, "Art", "Art.json")));
    }

    [Fact]
    public void ResourceInputCannotReplacePreparedCodeManifest()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1 }));
        Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack)));
        Assert.Throws<InvalidDataException>(() => ModPackageImport.PublishMods(Inputs, Path.Combine(_root, "mods"), ["Art"]));
    }

    [Theory]
    [InlineData("../Mod.dll")]
    [InlineData("/Mod.dll")]
    [InlineData("sub/../../Mod.dll")]
    [InlineData("C:\\Mod.dll")]
    public void TraversalIsRefused(string name)
    {
        Assert.Equal(ModImportStatus.Refused, Import(Zip(("Mod.json", Manifest("Mod")), (name, [1]))).Status);
    }

    [Fact]
    public void DuplicateEntriesAreRefused() =>
        Assert.Equal(ModImportStatus.Refused, Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("mod.dll", [2]))).Status);

    [Theory]
    [InlineData("sts2")]
    [InlineData("STS2.unmodded")]
    [InlineData("Sentry")]
    [InlineData("sentry.godot")]
    [InlineData("Steamworks.NET")]
    [InlineData("SmartFormat")]
    [InlineData("SmartFormat.ZString")]
    [InlineData("System.Runtime")]
    [InlineData("STS2Mobile.Platform")]
    public void HostAssemblyNamesCannotBeImported(string id) =>
        Assert.Equal(ModImportStatus.Refused, Import(Zip(($"{id}.json", Manifest(id)), ($"{id}.dll", [1]))).Status);

    [Fact]
    public void PackOnlyInputIsPublishedAndDeletionRemovesItsManifest()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1, 2 }));
        Assert.Equal(ModImportStatus.Installed, Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack))).Status);
        string mods = Path.Combine(_root, "mods");
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.Equal(pack, File.ReadAllBytes(Path.Combine(mods, "Art", "Art.pck")));
        Assert.Equal(pack, File.ReadAllBytes(Path.Combine(Inputs, "Art", "Art.pck")));
        ModPackageImport.Delete(Inputs, "Art");
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.False(File.Exists(Path.Combine(mods, "Art", "Art.json")));
    }

    [Fact]
    public void AModWithoutCodeIsStoredAsItsManifestAndPacksOnly()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1, 2 }));
        Assert.Equal(ModImportStatus.Installed, Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack),
            ("scene.gd", "extends Node"u8.ToArray()), ("data/Extra.dll", [1]))).Status);
        string stored = Path.Combine(Inputs, "Art");
        Assert.Equal(["Art.json", "Art.pck", ModPackageImport.PreparedPack], Directory.EnumerateFileSystemEntries(stored)
            .Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AModWithoutCodeIsPublishedAsItsManifestAndPackOnly()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1, 2 }));
        Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack)));
        // A stored folder can hold other files.
        File.WriteAllText(Path.Combine(Inputs, "Art", "scene.gd"), "extends Node");
        Directory.CreateDirectory(Path.Combine(Inputs, "Art", "data"));
        File.WriteAllBytes(Path.Combine(Inputs, "Art", "data", "Extra.dll"), [1]);
        string mods = Path.Combine(_root, "mods"), published = Path.Combine(mods, "Art");
        Directory.CreateDirectory(published);
        File.WriteAllText(Path.Combine(published, "earlier.gd"), "extends Node");

        ModPackageImport.PublishMods(Inputs, mods);

        Assert.Equal(["Art.json", "Art.pck"], Directory.EnumerateFiles(published, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(published, file)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ATurnedOffPackModIsNotPublishedAndAnEarlierCopyIsWithdrawn()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1, 2 }));
        Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack)));
        string mods = Path.Combine(_root, "mods");
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.True(File.Exists(Path.Combine(mods, "Art", "Art.json")));
        ModPackageImport.PublishMods(Inputs, mods, disabledIds: new HashSet<string> { "Art" });
        Assert.False(File.Exists(Path.Combine(mods, "Art", "Art.json")));
        Assert.True(File.Exists(Path.Combine(Inputs, "Art", "prepared.pck")));
    }

    [Fact]
    public void ACodeModThatIsNotWovenIsPublishedAsItsAuthorShippedIt()
    {
        byte[] pack = TestPack.Build(("images/a.png", new byte[] { 1 }));
        Import(Zip(("Lib/Lib.json", Manifest("Lib", pack: true)), ("Lib/Lib.dll", [1]), ("Lib/Lib.pck", pack), ("Lib/shared/Helper.dll", [2]),
            ("Lib/lib-variants.manifest", [3])));
        string mods = Path.Combine(_root, "mods"), published = Path.Combine(mods, "Lib");
        ModPackageImport.PublishMods(Inputs, mods, wovenIds: ["Lib"]);
        Assert.False(Directory.Exists(published));
        ModPackageImport.PublishMods(Inputs, mods);
        string[] Files() => [.. Directory.EnumerateFiles(published, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(published, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        Assert.Equal(["Lib.dll", "Lib.json", "Lib.pck", "lib-variants.manifest", "shared/Helper.dll"], Files());
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(published, "shared", "Helper.dll")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Inputs, "Lib", ModPackageImport.PreparedPack)), File.ReadAllBytes(Path.Combine(published, "Lib.pck")));

        ModPackageImport.PublishMods(Inputs, mods, disabledIds: new HashSet<string> { "Lib" });
        Assert.False(File.Exists(Path.Combine(published, "Lib.json")));
        Assert.True(File.Exists(Path.Combine(published, "shared", "Helper.dll")));
        ModPackageImport.Delete(Inputs, "Lib");
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.False(Directory.Exists(published));
    }

    [Fact]
    public void PublishingNamesOnlyTheModsTheImportRecognisedAndWhetherEachHasAnAssembly()
    {
        Import(Zip(("Code/Code.json", Manifest("Code")), ("Code/Code.dll", [1])));
        Import(Zip(("Nice/Nice.json", Manifest("Nice", dll: false, pack: true)), ("Nice/Nice.pck", TestPack.Build(("images/nice.png", new byte[] { 1, 2 }))),
            ("Nice/data/Hidden Mod.json", Manifest("Hidden Mod")), ("Nice/data/Hidden Mod.dll", [2])));
        // Its pack's script was accepted as code, but its DLL was never read or asked about, so it must not count as an assembly.
        Import(Zip(("Scripted/Scripted.json", Manifest("Scripted", dll: false, pack: true)), ("Scripted/Scripted.pck", TestPack.Build(("Mod/hack.gd", "extends Node"u8.ToArray()))),
            ("Scripted/Scripted.dll", [3])));
        string mods = Path.Combine(_root, "mods");

        Assert.Equal([("Code", true), ("Nice", false), ("Scripted", false)], ModPackageImport.PublishMods(Inputs, mods));
        Assert.Equal([("Code", true)], ModPackageImport.PublishMods(Inputs, mods, disabledIds: new HashSet<string> { "Nice", "Scripted" }));
    }

    [Fact]
    public void WhatAModWritesIntoItsFolderIsKeptUntilTheModIsReplaced()
    {
        Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("settings.json", [2])));
        string mods = Path.Combine(_root, "mods"), settings = Path.Combine(mods, "Mod", "settings.json");
        ModPackageImport.PublishMods(Inputs, mods);
        File.WriteAllBytes(settings, [7]);
        File.WriteAllBytes(Path.Combine(mods, "Mod", "cache.bin"), [8]);
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(settings));
        Assert.True(File.Exists(Path.Combine(mods, "Mod", "cache.bin")));

        Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [4]), ("settings.json", [5])), replace: true);
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.Equal(new byte[] { 5 }, File.ReadAllBytes(settings));
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(Path.Combine(mods, "Mod", "Mod.dll")));
    }

    [Fact]
    public void WhatTheGameLoadsIsTheStoredCopyWhateverWasWrittenIntoTheFolder()
    {
        Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("lib/Helper.dll", [2]), ("lib/Old.dll", [3]), ("notes.txt", [4])));
        string mods = Path.Combine(_root, "mods"), mod = Path.Combine(mods, "Mod");
        ModPackageImport.PublishMods(Inputs, mods);
        string manifest = File.ReadAllText(Path.Combine(mod, "Mod.json"));

        File.WriteAllBytes(Path.Combine(mod, "Mod.dll"), [9]);
        File.WriteAllBytes(Path.Combine(mod, "lib", "Helper.dll"), [9, 9]);
        File.WriteAllText(Path.Combine(mod, "Mod.json"), manifest.Replace("\"Mod\"", "\"Other\""));
        File.WriteAllBytes(Path.Combine(mod, "lib", "Planted.DLL"), [9]);
        File.WriteAllBytes(Path.Combine(mod, "Planted.pck"), [9]);
        File.WriteAllBytes(Path.Combine(mod, "notes.txt"), [7]);
        foreach (string file in Directory.EnumerateFiles(mod, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(1));
        ModPackageImport.PublishMods(Inputs, mods);

        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(mod, "Mod.dll")));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(mod, "lib", "Helper.dll")));
        Assert.Equal(manifest, File.ReadAllText(Path.Combine(mod, "Mod.json")));
        Assert.False(File.Exists(Path.Combine(mod, "lib", "Planted.DLL")));
        Assert.False(File.Exists(Path.Combine(mod, "Planted.pck")));
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(Path.Combine(mod, "notes.txt")));

        Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [5]), ("lib/Helper.dll", [2])), replace: true);
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.Equal(new byte[] { 5 }, File.ReadAllBytes(Path.Combine(mod, "Mod.dll")));
        Assert.False(File.Exists(Path.Combine(mod, "lib", "Old.dll")));
        Assert.True(File.Exists(Path.Combine(mod, "notes.txt")));
    }

    [Fact]
    public void APublishedPackIsThePreparedOneWhateverWasWrittenOverIt()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1, 2 }));
        Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack)));
        string mods = Path.Combine(_root, "mods"), published = Path.Combine(mods, "Art", "Art.pck");
        ModPackageImport.PublishMods(Inputs, mods);
        byte[] prepared = File.ReadAllBytes(published);
        File.WriteAllBytes(published, [9]);
        File.SetLastWriteTimeUtc(published, DateTime.UtcNow.AddDays(1));
        File.WriteAllBytes(Path.Combine(mods, "Art", ModPackageImport.PreparedPack), [9]);

        ModPackageImport.PublishMods(Inputs, mods);

        Assert.Equal(prepared, File.ReadAllBytes(published));
        Assert.False(File.Exists(Path.Combine(mods, "Art", ModPackageImport.PreparedPack)));
    }

    [Fact]
    public void ForgedSizeHeaderCannotStoreMoreThanTheCap()
    {
        string bomb = ForgedZip(10, ("Mod.json", Manifest("Mod")), ("Mod.dll", new byte[10_000]));
        using (var zip = ZipFile.OpenRead(bomb)) Assert.Equal(10, zip.GetEntry("Mod.dll")!.Length);
        var refused = ModPackageImport.Install(bomb, Inputs, false, true, [], _permissions, maxBytes: 1_000);
        Assert.Equal(ModImportStatus.Refused, refused.Status);
        Assert.Contains("larger than", refused.Message);
        Assert.Empty(Directory.GetDirectories(Inputs));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.Install(bomb, Inputs, false, true, [], _permissions, maxBytes: 20_000).Status);
        Assert.Equal(10_000, new FileInfo(Path.Combine(Inputs, "Mod", "Mod.dll")).Length);
    }

    [Fact]
    public void FolderIsStoredWithItsDataFiles()
    {
        string folder = Folder(("Mod/Mod.json", Manifest("Mod")), ("Mod/Mod.dll", [1]), ("Mod/images/icons/icon.png", [2]),
            ("Mod/.DS_Store", [3]), ("__MACOSX/Mod/._Mod.json", [4]));
        Assert.Equal(ModImportStatus.Installed, ImportFolder(folder).Status);
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "images", "icons", "icon.png")));
        Assert.False(File.Exists(Path.Combine(Inputs, "Mod", ".DS_Store")));
        Assert.True(File.Exists(Path.Combine(folder, "Mod", "Mod.dll")));
    }

    [Theory]
    [InlineData("file")]
    [InlineData("folder")]
    [InlineData("outside")]
    public void FolderWithALinkIsRefused(string kind)
    {
        string outside = Folder(("secret.png", [9]));
        string folder = Folder(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]));
        if (kind == "file") File.CreateSymbolicLink(Path.Combine(folder, "icon.png"), Path.Combine(folder, "Mod.dll"));
        else if (kind == "folder") Directory.CreateSymbolicLink(Path.Combine(folder, "images"), outside);
        else File.CreateSymbolicLink(Path.Combine(folder, "secret.png"), Path.Combine(outside, "secret.png"));
        var result = ImportFolder(folder);
        Assert.Equal(ModImportStatus.Refused, result.Status);
        Assert.Contains("link", result.Message);
        Assert.False(Directory.Exists(Path.Combine(Inputs, "Mod")));
    }

    [Fact]
    public void FilesOutsideEveryModsFolderAreNotStored()
    {
        var result = ImportFolder(Folder(("Mod/Mod.json", Manifest("Mod")), ("Mod/Mod.dll", [1]), ("Other/settings.cfg", [2]), ("install.sh", [3])));
        Assert.Equal(ModImportStatus.Installed, result.Status);
        Assert.Equal(["Mod.dll", "Mod.json"], Directory.GetFiles(Path.Combine(Inputs, "Mod")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void DataFilesKeepTheirPathsAndTheStoredLayoutStillReads()
    {
        var result = Import(Zip(("Wrapped/Mod.json", Manifest("Mod", pack: true)), ("Wrapped/Mod.dll", [1]),
            ("Wrapped/Mod.pck", TestPack.Build(("images/a.png", new byte[] { 1 }))), ("Wrapped/localization/eng/strings.json", "{}"u8.ToArray()),
            ("Wrapped/config/options.toml", "a = 1"u8.ToArray()), ("Wrapped/Mod.pdb", [5]), ("README.md", [6])));
        Assert.Equal(ModImportStatus.Installed, result.Status);
        Assert.Equal("{}", Stored("localization/eng/strings.json"));
        Assert.Equal("a = 1", Stored("config/options.toml"));
        Assert.True(File.Exists(Path.Combine(Inputs, "Mod", "prepared.pck")));
        Assert.Equal(new byte[] { 5 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.pdb")));
        Assert.False(Assert.Single(ModLibrary.Read(Inputs, ModSelectionSettings.Empty, enabled: true, prepared: false)).Refused);
    }

    [Theory]
    [InlineData("Helper.dll")]
    [InlineData("lib/1.2/Mod.dll")]
    [InlineData("native/libmod.so")]
    [InlineData("Other.pck")]
    [InlineData("install.sh")]
    [InlineData("assets.zip")]
    [InlineData("mod-variants.manifest")]
    public void EveryFileOfTheModsFolderIsKeptUnderItsName(string name)
    {
        Assert.Equal(ModImportStatus.Installed, Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), (name, [2, 3]))).Status);
        Assert.Equal(new byte[] { 2, 3 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", name)));
    }

    [Fact]
    public void APackModCannotCarryAFileNamedLikeItsPreparedPack()
    {
        var result = Import(Zip(("Mod.json", Manifest("Mod", pack: true)), ("Mod.dll", [1]), ("Mod.pck", TestPack.Build(("images/a.png", new byte[] { 1 }))),
            (ModPackageImport.PreparedPack, [2])));
        Assert.Equal(ModImportStatus.Refused, result.Status);
        Assert.Contains(ModPackageImport.PreparedPack, result.Message);
    }

    [Fact]
    public void ManifestWithAnotherNameIsStoredUnderTheModId()
    {
        Assert.Equal(ModImportStatus.Installed, Import(Zip(("mod_manifest.json", Manifest("Mod")), ("Mod.dll", [1]))).Status);
        Assert.Equal(Encoding.UTF8.GetString(Manifest("Mod")), Stored("Mod.json"));
        Assert.False(File.Exists(Path.Combine(Inputs, "Mod", "mod_manifest.json")));
        var clash = Import(Zip(("manifest.json", Manifest("Other")), ("Other.dll", [1]), ("other.json", "{\"name\":\"x\"}"u8.ToArray())), true);
        Assert.Equal(ModImportStatus.Refused, clash.Status);
        Assert.Contains("other.json", clash.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManifestsSharingAFolderInstallAsSeparateModsWithTheirOwnFiles(bool folder)
    {
        (string, byte[])[] files =
        [
            ("Lib/Lib.json", Manifest("Lib", pack: true)), ("Lib/Lib.dll", [1]), ("Lib/Lib.pck", TestPack.Build(("images/a.png", new byte[] { 1 }))),
            ("Lib/LibHelper.json", Manifest("LibHelper")), ("Lib/LibHelper.dll", [2]), ("Lib/localization/eng.json", "{}"u8.ToArray()),
        ];
        var result = folder ? ImportFolder(Folder(files)) : Import(Zip(files));
        Assert.Equal(ModImportStatus.Installed, result.Status);
        Assert.Equal(["Lib", "LibHelper"], result.Ids);
        string[] Contents(string id) => [.. Directory.EnumerateFiles(Path.Combine(Inputs, id), "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Path.Combine(Inputs, id), file).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        Assert.Equal(["Lib.dll", "Lib.json", "Lib.pck", "localization/eng.json", "prepared.pck"], Contents("Lib"));
        Assert.Equal(["LibHelper.dll", "LibHelper.json", "localization/eng.json"], Contents("LibHelper"));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "LibHelper", "LibHelper.dll")));
        Assert.Equal(["Lib", "LibHelper"], ModLibrary.Read(Inputs, ModSelectionSettings.Empty, enabled: true, prepared: false).Select(item => item.Id));
    }

    [Fact]
    public void AFileBelongsToTheDeepestFolderThatHoldsAManifest()
    {
        var result = Import(Zip(("A/A.json", Manifest("A")), ("A/A.dll", [1]), ("A/icon.png", [2]), ("A/B/B.json", Manifest("B", pack: true)),
            ("A/B/B.dll", [5]), ("A/B/B.pck", TestPack.Build(("images/b.png", new byte[] { 1 }))), ("A/B/icon.png", [3]), ("notes.txt", [4])));
        Assert.Equal(["A", "B"], result.Ids);
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "A", "icon.png")));
        Assert.False(Directory.Exists(Path.Combine(Inputs, "A", "B")));
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(Path.Combine(Inputs, "B", "icon.png")));
        Assert.Equal(ModImportStatus.Installed,
            Import(Zip(("A/A.json", Manifest("A")), ("A/A.dll", [1]), ("A/B/B.json", Manifest("B")), ("A/B/B.dll", [2]), ("A/B/A.dll", [3])), true).Status);
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(Path.Combine(Inputs, "B", "A.dll")));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(Inputs, "A", "A.dll")));
    }

    [Fact]
    public void APackageWithAModThatIsRefusedStoresNothing()
    {
        Import(Zip(("A.json", Manifest("A")), ("A.dll", [1])));
        var result = Import(Zip(("A.json", Manifest("A")), ("A.dll", [2]), ("B.json", Manifest("B", dll: false, pack: true)),
            ("B.pck", TestPack.Build(("override.cfg", "[application]"u8.ToArray())))), true);
        Assert.Equal(ModImportStatus.Refused, result.Status);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(Inputs, "A", "A.dll")));
        Assert.Equal(["A"], Directory.GetDirectories(Inputs).Select(Path.GetFileName));
        Assert.Contains("declares code, but B.dll is missing", Import(Zip(("A.json", Manifest("A")), ("A.dll", [2]), ("B.json", Manifest("B"))), true).Message);
    }

    [Fact]
    public void TwoManifestsWithOneIdAreRefused()
    {
        var result = Import(Zip(("A/Mod.json", Manifest("Mod")), ("A/Mod.dll", [1]), ("B/mod.json", Manifest("MOD")), ("B/MOD.dll", [2])));
        Assert.Equal(ModImportStatus.Refused, result.Status);
        Assert.Contains("Two manifests use the mod id MOD", result.Message);
        Assert.Empty(Directory.Exists(Inputs) ? Directory.GetDirectories(Inputs) : []);
    }

    [Fact]
    public async Task APackageIsAskedAboutOnceForCodeAndReplacingAndOncePerRelay()
    {
        Import(Zip(("A.json", Manifest("A")), ("A.dll", [1])));
        string package = Zip(("A.json", Manifest("A")), ("A.dll", [2]), ("A.cfg", "relay = wss://a.example.test"u8.ToArray()),
            ("B.json", Manifest("B")), ("B.dll", [3]), ("B.cfg", "relay = wss://b.example.test"u8.ToArray()));
        var asked = new List<(ModImportStatus, string)>();
        Task<bool> Ask(ModImportResult question)
        {
            asked.Add((question.Status, string.Join(",", question.Ids)));
            return Task.FromResult(question.Status != ModImportStatus.NeedsRelayConfirmation || question.RelayHost == "a.example.test");
        }
        var result = await PickedModImport.InstallAsync(package, Inputs, Ask, _permissions);
        Assert.Equal(ModImportStatus.Installed, result!.Status);
        Assert.Equal([(ModImportStatus.NeedsCodeConfirmation, "A,B"), (ModImportStatus.NeedsReplaceConfirmation, "A"),
            (ModImportStatus.NeedsRelayConfirmation, "A"), (ModImportStatus.NeedsRelayConfirmation, "B")], asked);
        Assert.Equal("a.example.test", RelaySettings.ApprovedHost(Inputs, "A", _permissions));
        Assert.Null(RelaySettings.ApprovedHost(Inputs, "B", _permissions));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "A", "A.dll")));
        Assert.Contains("A and B were added", result.Message);
    }

    [Fact]
    public void ReplacingKeepsThePlayersConfigFiles()
    {
        var allow = new RelayDecision("Mod", "relay.example.test", true);
        ModImportResult Install(params (string, byte[])[] extra) => ModPackageImport.Install(
            Zip([("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("Mod.cfg", "relay = wss://relay.example.test"u8.ToArray()), .. extra]),
            Inputs, true, true, [allow], _permissions);
        Assert.Equal(ModImportStatus.Installed, Install(("settings/options.cfg", "a = 1"u8.ToArray()), ("old.cfg", "kept"u8.ToArray())).Status);
        File.WriteAllText(Path.Combine(Inputs, "Mod", "settings", "options.cfg"), "a = 2");
        File.WriteAllText(Path.Combine(Inputs, "Mod", "Mod.cfg"), "# mine\nrelay = wss://relay.example.test");
        Assert.Equal(ModImportStatus.Installed, Install(("settings/options.cfg", "a = 3"u8.ToArray())).Status);
        Assert.Equal("a = 2", Stored("settings/options.cfg"));
        Assert.Equal("kept", Stored("old.cfg"));
        Assert.StartsWith("# mine", Stored("Mod.cfg"));
        Assert.Equal("relay.example.test", RelaySettings.ApprovedHost(Inputs, "Mod", _permissions));
    }

    [Fact]
    public void ReplacingTakesTheIncomingRelayConfigWhenItsHostChanges()
    {
        ModImportResult Install(string host, RelayDecision? decision) => ModPackageImport.Install(
            Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]), ("Mod.cfg", Encoding.UTF8.GetBytes("relay = wss://" + host)), ("other.cfg", "new"u8.ToArray())),
            Inputs, true, true, decision == null ? [] : [decision], _permissions);
        Assert.Equal(ModImportStatus.Installed, Install("relay.example.test", new("Mod", "relay.example.test", true)).Status);
        File.WriteAllText(Path.Combine(Inputs, "Mod", "other.cfg"), "edited");
        var asked = Install("new.example.test", null);
        Assert.Equal(ModImportStatus.NeedsRelayConfirmation, asked.Status);
        Assert.Equal("new.example.test", asked.RelayHost);
        Assert.Equal(ModImportStatus.Installed, Install("new.example.test", new("Mod", "new.example.test", true)).Status);
        Assert.Equal("relay = wss://new.example.test", Stored("Mod.cfg"));
        Assert.Equal("edited", Stored("other.cfg"));
        Assert.Equal("new.example.test", RelaySettings.ApprovedHost(Inputs, "Mod", _permissions));
    }

    [Fact]
    public void ReplacingTakesIncomingRelayConfigEvenWhenInstalledConfigDiffersInCase()
    {
        string first = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [1]),
            ("mod.cfg", "relay = wss://relay.example.test"u8.ToArray()), ("other.cfg", "kept"u8.ToArray()));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.Install(
            first, Inputs, true, true, [new RelayDecision("Mod", "relay.example.test", true)], _permissions).Status);
        File.WriteAllText(Path.Combine(Inputs, "Mod", "other.cfg"), "edited");

        string second = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", [2]),
            ("Mod.cfg", "relay = wss://new.example.test"u8.ToArray()), ("other.cfg", "new"u8.ToArray()));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.Install(
            second, Inputs, true, true, [new RelayDecision("Mod", "new.example.test", true)], _permissions).Status);

        Assert.Equal("relay = wss://new.example.test", Stored("Mod.cfg"));
        Assert.Equal("edited", Stored("other.cfg"));
        Assert.Equal("new.example.test", RelaySettings.ApprovedHost(Inputs, "Mod", _permissions));
    }

    [Fact]
    public void FailedPublishDoesNotPersistRelayApproval()
    {
        Directory.CreateDirectory(Inputs);
        // A regular file at the destination blocks Publish's Directory.Move for B after A moves.
        File.WriteAllText(Path.Combine(Inputs, "B"), "blocking file");
        string package = Zip(
            ("A.json", Manifest("A")), ("A.dll", [1]), ("A.cfg", "relay = wss://a.example.test"u8.ToArray()),
            ("B.json", Manifest("B")), ("B.dll", [2]), ("B.cfg", "relay = wss://b.example.test"u8.ToArray()));

        var result = ModPackageImport.Install(
            package,
            Inputs,
            replaceConfirmed: true,
            codeConfirmed: true,
            relayDecisions: [new RelayDecision("A", "a.example.test", true), new RelayDecision("B", "b.example.test", true)],
            permissions: _permissions);

        Assert.Equal(ModImportStatus.Refused, result.Status);
        Assert.Null(_permissions.Read("A"));
        Assert.Null(_permissions.Read("B"));
        Assert.False(Directory.Exists(Path.Combine(Inputs, "A")));
        Assert.Empty(Directory.GetDirectories(Inputs));
    }

    [Fact]
    public void PackCarryingAScriptIsAskedAboutLikeCodeAndOneWithoutIsNot()
    {
        string art = Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", TestPack.Build(("icon.png", [1]))));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.Install(art, Inputs, replaceConfirmed: false, codeConfirmed: false).Status);
        string scripted = Zip(("Script.json", Manifest("Script", dll: false, pack: true)), ("Script.pck", TestPack.Build(("hack.gd", "extends Node"u8.ToArray()))));

        var asked = ModPackageImport.Install(scripted, Inputs, replaceConfirmed: false, codeConfirmed: false);

        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, asked.Status);
        Assert.Equal(["Script"], asked.Ids);
        Assert.Contains("Script contains code", asked.Message);
        Assert.Equal(["Art"], Directory.GetDirectories(Inputs).Select(Path.GetFileName));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.Install(scripted, Inputs, replaceConfirmed: false, codeConfirmed: true).Status);
        Assert.True(File.Exists(Path.Combine(Inputs, "Script", ModPackageImport.PreparedPack)));
    }

    [Fact]
    public void AZipThatReplacesAModIsStillAskedAboutAndNamesWhatItsCodeAdds()
    {
        Assert.Equal(ModImportStatus.Installed, Import(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", ModCodeScanTests.Assembly([])))).Status);
        string update = Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", ModCodeScanTests.Assembly([typeof(System.Net.Http.HttpClient)], nativeImport: true)));

        var asked = ModPackageImport.Install(update, Inputs, replaceConfirmed: false, codeConfirmed: false);

        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, asked.Status);
        Assert.StartsWith("The update of Mod from the zip now uses the network and calls native code, which the copy on this iPhone did not. Mod contains code.",
            asked.Message);
        var same = ModPackageImport.Install(Zip(("Mod.json", Manifest("Mod")), ("Mod.dll", ModCodeScanTests.Assembly([]))), Inputs, false, codeConfirmed: false);
        Assert.StartsWith("Mod contains code.", same.Message);
    }

    [Fact]
    public void AnUpdatedPackIsAskedAboutAgainOnlyWhenItGainsAScript()
    {
        var item = new ModPackageSource("the Steam Workshop item \"Packs\"", new HashSet<string> { "Art", "Script" });
        string Packs(byte[] art, byte[] script) => Folder(("Art/Art.json", Manifest("Art", dll: false, pack: true)), ("Art/Art.pck", art),
            ("Script/Script.json", Manifest("Script", dll: false, pack: true)), ("Script/Script.pck", script));
        byte[] image = TestPack.Build(("icon.png", [1])), script = TestPack.Build(("hack.gd", "extends Node"u8.ToArray()));
        Assert.Equal(ModImportStatus.Installed, ModPackageImport.InstallFromDirectory(Packs(image, script), Inputs, false, codeConfirmed: true).Status);

        var unchanged = ModPackageImport.InstallFromDirectory(Packs(TestPack.Build(("icon.png", [2])), script), Inputs, true, false, [], _permissions, source: item);
        var gained = ModPackageImport.InstallFromDirectory(Packs(script, script), Inputs, true, false, [], _permissions, source: item);

        Assert.Equal(ModImportStatus.Installed, unchanged.Status);
        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, gained.Status);
        Assert.Equal(["Art"], gained.Ids);
        Assert.StartsWith("The update of Art from the Steam Workshop item \"Packs\" now holds scripts in its pack, which the copy on this iPhone did not.", gained.Message);
    }

    [Fact]
    public void ForgedHeaderBombIsRefusedDuringCodeScanBeforeConfirmation()
    {
        string bomb = ForgedZip(10, ("Mod.json", Manifest("Mod")), ("Mod.dll", new byte[10_000]));
        var refused = ModPackageImport.Install(bomb, Inputs, false, codeConfirmed: false, [], _permissions, maxBytes: 4_096);
        Assert.Equal(ModImportStatus.Refused, refused.Status);
        Assert.Contains("larger than", refused.Message);
        Assert.Empty(Directory.GetDirectories(Inputs));
    }

    [Fact]
    public void MultiDllForgedHeaderBombIsRefusedByCumulativeScanBudget()
    {
        string bomb = ForgedZip(
            10,
            ("Mod.json", Manifest("Mod")),
            ("Mod.dll", new byte[4_000]),
            ("a.dll", new byte[4_000]),
            ("b.dll", new byte[4_000]),
            ("c.dll", new byte[4_000]));
        var refused = ModPackageImport.Install(bomb, Inputs, false, codeConfirmed: false, [], _permissions, maxBytes: 10_000);
        Assert.Equal(ModImportStatus.Refused, refused.Status);
        Assert.Contains("larger than", refused.Message);
        Assert.Empty(Directory.GetDirectories(Inputs));
    }

    [Fact]
    public void SharedDllAcrossMultipleManifestsIsScannedOnceAgainstBudget()
    {
        byte[] network = ModCodeScanTests.Assembly([typeof(System.Net.Http.HttpClient)]);
        byte[] paddedNetwork = [.. network, .. new byte[Math.Max(0, 3_500 - network.Length)]];
        string archive = Zip(
            ("Pack/A.json", Manifest("A")), ("Pack/A.dll", [1]),
            ("Pack/B.json", Manifest("B")), ("Pack/B.dll", [2]),
            ("Pack/C.json", Manifest("C")), ("Pack/C.dll", [3]),
            ("Pack/Shared.dll", paddedNetwork));
        var asked = ModPackageImport.Install(archive, Inputs, false, codeConfirmed: false, [], _permissions, maxBytes: 5_000);
        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, asked.Status);
        Assert.Equal(["A", "B", "C"], asked.Ids);
        Assert.Contains("A's code uses the network", asked.Message);
        Assert.Contains("B's code uses the network", asked.Message);
        Assert.Contains("C's code uses the network", asked.Message);
    }

    [Fact]
    public void PublishModsRecordsImportedResources()
    {
        byte[] pack = TestPack.Build(("images/test.png", new byte[] { 1, 2 }));
        Import(Zip(("Art.json", Manifest("Art", dll: false, pack: true)), ("Art.pck", pack)));
        string mods = Path.Combine(_root, "mods");
        ModPackageImport.PublishMods(Inputs, mods);
        ModPackageImport.PublishMods(Inputs, mods);
        Assert.True(File.Exists(Path.Combine(mods, ".imported-resources")));
        Assert.False(File.Exists(Path.Combine(mods, ".imported-resources.partial")));
        Assert.Equal(["Art"], File.ReadAllLines(Path.Combine(mods, ".imported-resources")));
    }
}
