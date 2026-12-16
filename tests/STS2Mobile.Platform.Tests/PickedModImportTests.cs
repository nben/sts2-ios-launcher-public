using System.IO.Compression;
using System.Text;

namespace STS2Mobile.Platform.Tests;

public sealed class PickedModImportTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("picked-import-").FullName;
    private string Inputs => Path.Combine(_root, "inputs");
    public void Dispose() => Directory.Delete(_root, true);

    private string CodeMod(byte dll)
    {
        string file = Path.Combine(_root, Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        using (var manifest = zip.CreateEntry("Mod.json").Open()) manifest.Write(Encoding.UTF8.GetBytes("{\"id\":\"Mod\",\"has_dll\":true,\"has_pck\":false}"));
        using (var code = zip.CreateEntry("Mod.dll").Open()) code.WriteByte(dll);
        return file;
    }

    [Fact]
    public async Task EachConfirmationIsAskedOnceAndThenTheModIsInstalled()
    {
        var asked = new List<ModImportStatus>();
        Task<bool> Yes(ModImportResult question) { asked.Add(question.Status); return Task.FromResult(true); }
        var first = await PickedModImport.InstallAsync(CodeMod(1), Inputs, Yes);
        var second = await PickedModImport.InstallAsync(CodeMod(2), Inputs, Yes);
        Assert.Equal(ModImportStatus.Installed, first!.Status);
        Assert.Equal(ModImportStatus.Installed, second!.Status);
        Assert.Equal([ModImportStatus.NeedsCodeConfirmation, ModImportStatus.NeedsCodeConfirmation, ModImportStatus.NeedsReplaceConfirmation], asked);
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
    }

    [Fact]
    public async Task ANoStopsTheImportWithNothingStored()
    {
        var result = await PickedModImport.InstallAsync(CodeMod(1), Inputs, _ => Task.FromResult(false));
        Assert.Null(result);
        Assert.False(Directory.Exists(Path.Combine(Inputs, "Mod")));
    }

    private string CodeModFolder(byte[] dll)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString())).FullName;
        File.WriteAllText(Path.Combine(folder, "Mod.json"), "{\"id\":\"Mod\",\"has_dll\":true,\"has_pck\":false}");
        File.WriteAllBytes(Path.Combine(folder, "Mod.dll"), dll);
        return folder;
    }

    private static readonly ModPackageSource Item = new("the Steam Workshop item \"Mod\" by Author", new HashSet<string> { "Mod" });

    [Fact]
    public async Task AWorkshopUpdateIsAskedAboutAgainOnlyWhenItsCodeReachesMore()
    {
        var asked = new List<ModImportResult>();
        Task<bool> Yes(ModImportResult question) { asked.Add(question); return Task.FromResult(true); }
        byte[] plain = ModCodeScanTests.Assembly([]), network = ModCodeScanTests.Assembly([typeof(System.Net.Http.HttpClient)]);

        Assert.Equal(ModImportStatus.Installed, (await PickedModImport.InstallFolderAsync(CodeModFolder(plain), Inputs, Yes, ModPackageSource.Folder))!.Status);
        Assert.Equal([ModImportStatus.NeedsCodeConfirmation], asked.Select(question => question.Status));
        Assert.Equal(ModImportStatus.Installed, (await PickedModImport.InstallFolderAsync(CodeModFolder([.. plain, 0]), Inputs, Yes, Item))!.Status);
        Assert.Single(asked);
        Assert.Equal(plain.Length + 1, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")).Length);

        Assert.Equal(ModImportStatus.Installed, (await PickedModImport.InstallFolderAsync(CodeModFolder(network), Inputs, Yes, Item))!.Status);
        Assert.Equal(2, asked.Count);
        Assert.Equal(ModImportStatus.NeedsCodeConfirmation, asked[1].Status);
        Assert.StartsWith("The update of Mod from the Steam Workshop item \"Mod\" by Author now uses the network, which the copy on this iPhone did not. "
            + "Mod contains code.", asked[1].Message);
        Assert.Equal(ModImportStatus.Installed, (await PickedModImport.InstallFolderAsync(CodeModFolder(plain), Inputs, Yes, Item))!.Status);
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public async Task NoToAChangedUpdateKeepsTheInstalledCopy()
    {
        byte[] plain = ModCodeScanTests.Assembly([]);
        await PickedModImport.InstallFolderAsync(CodeModFolder(plain), Inputs, _ => Task.FromResult(true), ModPackageSource.Folder);
        var update = CodeModFolder(ModCodeScanTests.Assembly([], nativeImport: true));
        Assert.Null(await PickedModImport.InstallFolderAsync(update, Inputs, _ => Task.FromResult(false), Item));
        Assert.Equal(plain, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
    }

    [Fact]
    public async Task AnUpdateThatBringsAnotherInstalledModIsAskedAboutAsNewAndAsAReplacement()
    {
        var asked = new List<ModImportStatus>();
        Task<bool> Yes(ModImportResult question) { asked.Add(question.Status); return Task.FromResult(true); }
        byte[] plain = ModCodeScanTests.Assembly([]);
        await PickedModImport.InstallFolderAsync(CodeModFolder(plain), Inputs, Yes, ModPackageSource.Folder);
        var other = new ModPackageSource("the Steam Workshop item \"Other\"", new HashSet<string> { "Other" });
        Assert.Equal(ModImportStatus.Installed, (await PickedModImport.InstallFolderAsync(CodeModFolder(plain), Inputs, Yes, other))!.Status);
        Assert.Equal([ModImportStatus.NeedsCodeConfirmation, ModImportStatus.NeedsCodeConfirmation, ModImportStatus.NeedsReplaceConfirmation], asked);
    }

    [Fact]
    public async Task NoToReplacingAnotherInstalledModKeepsIt()
    {
        byte[] plain = ModCodeScanTests.Assembly([]);
        await PickedModImport.InstallFolderAsync(CodeModFolder(plain), Inputs, _ => Task.FromResult(true), ModPackageSource.Folder);
        var other = new ModPackageSource("the Steam Workshop item \"Other\"", new HashSet<string> { "Other" });
        Task<bool> NoToReplacing(ModImportResult question) => Task.FromResult(question.Status != ModImportStatus.NeedsReplaceConfirmation);
        Assert.Null(await PickedModImport.InstallFolderAsync(CodeModFolder([.. plain, 0]), Inputs, NoToReplacing, other));
        Assert.Equal(plain, File.ReadAllBytes(Path.Combine(Inputs, "Mod", "Mod.dll")));
    }

    [Fact]
    public void OnlyTheCopyInTheTemporaryFolderIsDeleted()
    {
        string temporary = Directory.CreateDirectory(Path.Combine(_root, "tmp")).FullName;
        string sibling = Directory.CreateDirectory(Path.Combine(_root, "tmp-other")).FullName;
        string copy = Path.Combine(temporary, "mod.zip"), elsewhere = Path.Combine(sibling, "mod.zip");
        File.WriteAllText(copy, "x");
        File.WriteAllText(elsewhere, "x");
        Assert.Null(PickedModImport.Discard(copy, temporary + Path.DirectorySeparatorChar));
        Assert.Null(PickedModImport.Discard(elsewhere, temporary));
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(elsewhere));
        Assert.Null(PickedModImport.Discard(copy, temporary));
    }
}
