using System.Diagnostics;
using System.Security.Cryptography;
using SteamKit2;
using STS2Mobile.GamePatcher;
using STS2Mobile.Launcher;
using STS2Mobile.Steam.Depot;

namespace STS2Mobile.Steam.Tests;

public sealed class GameInstallerTests : IDisposable
{
    private const ulong Manifest = 500;
    private const long Peak = 1000;
    private readonly string _root = Directory.CreateTempSubdirectory("game-installer-").FullName;
    private long _free = 2000;
    private readonly List<string> _excluded = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Game => Path.Combine(_root, "game");

    private string Record => Game + GameInstaller.RecordSuffix;

    private static readonly GameProfile Profile = new("1.2.3", new Dictionary<string, string> { ["sts2.dll"] = Hash("dll") },
        new Dictionary<string, string> { ["SmartFormat.dll"] = Hash("other") }, Hash("pack"), [], new SteamGameBuild(7, Manifest, Peak, Hash("info")));

    private GameInstaller Installer() => new(Game, [Profile], () => _free, _excluded.Add);

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    private void WriteGame(long bytes = 100)
    {
        Directory.CreateDirectory(Path.Combine(Game, "original"));
        File.WriteAllBytes(Path.Combine(Game, "FullGame.pck"), new byte[bytes]);
        File.WriteAllText(Path.Combine(Game, "original/sts2.dll"), "old");
    }

    private const string Resources = "SlayTheSpire2.app/Contents/Resources/";
    private const string Assemblies = Resources + "data_sts2_macos_arm64/";

    /// <summary>A manifest with every file of the layout, sized as given, less those named in <paramref name="without"/>.</summary>
    private static DepotManifest ManifestOf(ulong pack = 1000, params string[] without)
    {
        var manifest = new DepotManifest { Files = [] };
        foreach (var (name, size) in new (string, ulong)[]
                 {
                     (Resources + "Slay the Spire 2.pck", pack), (Resources + "release_info.json", 1), (Assemblies + "sts2.dll", 20), (Assemblies + "Sentry.dll", 8),
                     (Assemblies + "Sentry.Godot.dll", 7), (Assemblies + "Steamworks.NET.dll", 6), (Assemblies + "SmartFormat.dll", 10), (Assemblies + "SmartFormat.ZString.dll", 9),
                     (Assemblies + "GodotSharp.dll", 5),
                 })
            if (!without.Any(name.EndsWith)) manifest.Files.Add(new DepotManifest.FileData { FileName = name, TotalSize = size, Chunks = [] });
        return manifest;
    }

    [Fact]
    public void ABuildWithoutAProfileIsOfferedAsUntestedAndNothingHappens()
    {
        WriteGame();
        var check = Installer().Check(new BranchBuild("public-beta", 9, 999));
        Assert.Equal(GameVersionProblem.None, check.Problem);
        Assert.False(check.Tested);
        Assert.Equal(9u, check.Build!.BuildId);
        Assert.True(File.Exists(Path.Combine(Game, "FullGame.pck")));
        Assert.False(File.Exists(Record));
    }

    /// <summary>Stable is offered as Beta is, tested or not: an untested one's code is checked before anything else is fetched.</summary>
    [Fact]
    public void AnUntestedStableIsACandidateLikeAnUntestedBeta()
    {
        var untested = Installer().Check(new BranchBuild(GameInstaller.NormalBranch, 9, 999));
        Assert.Equal(GameVersionProblem.None, untested.Problem);
        Assert.False(untested.Tested);
        Assert.False(untested.CodeChecked);
        var tested = Installer().Check(new BranchBuild(GameInstaller.NormalBranch, 9, Manifest));
        Assert.Equal(GameVersionProblem.None, tested.Problem);
        Assert.True(tested.Tested);
    }

    [Fact]
    public void TheCodePlanIsTheAssembliesThePatchesReadInAFolderBesideTheGame()
    {
        var installer = Installer();
        var plan = installer.Plan(null, ManifestOf());
        var code = installer.CodePlan(999, plan);
        string folder = Path.Combine(Game + GameInstaller.CheckSuffix, "999", "original");
        Assert.Equal(new[] { "Sentry.Godot.dll", "Sentry.dll", "sts2.dll" }.Select(name => Path.Combine(folder, name)), code.Select(file => file.Path).Order(StringComparer.Ordinal));
        Assert.All(code, file => Assert.Same(plan.Single(other => Path.GetFileName(other.Path) == Path.GetFileName(file.Path)).Source, file.Source));
    }

    /// <summary>A plan whose one file is <c>original/sts2.dll</c>, served by <paramref name="chunks"/>.</summary>
    private DepotFile[] CodeOnlyPlan(FakeChunks chunks)
    {
        var source = chunks.File();
        source.FileHash = SHA1.HashData(chunks.Content);
        return [new DepotFile(source, Path.Combine(Game, "original/sts2.dll"), null)];
    }

    [Fact]
    public async Task AnUntestedBuildWhoseCodeCannotRunIsRefusedWithNothingElseTouched()
    {
        WriteGame();
        var installer = Installer();
        var chunks = new FakeChunks("new code"u8.ToArray(), 4);
        string? checkedFolder = null;
        var check = await installer.CheckCodeAsync(installer.Check(new BranchBuild(GameInstaller.NormalBranch, 23811903, 999)), CodeOnlyPlan(chunks), chunks.Source, folder =>
        {
            checkedFolder = folder;
            Assert.Equal("new code", File.ReadAllText(Path.Combine(folder, "sts2.dll")));
            return Task.FromResult(new CodeCheck("it lacks Game.Thing::Count System.Int32, which the app's code uses", []));
        }, CancellationToken.None);

        Assert.Equal(GameVersionProblem.CannotRun, check.Problem);
        Assert.True(check.CodeChecked);
        Assert.Equal(Path.Combine(Game + GameInstaller.CheckSuffix, "999", "original"), checkedFolder);
        Assert.False(Directory.Exists(Path.GetDirectoryName(checkedFolder)));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Game, "original/sts2.dll")));
        Assert.False(File.Exists(Record));
        string message = GameInstallMessages.Problem(check, "Stable");
        Assert.Contains("Steam's Stable version (build 23811903, untested) cannot run with this app: it lacks Game.Thing::Count System.Int32, which the app's code uses.", message);
        Assert.Contains("nothing else was downloaded or deleted", message);
    }

    [Fact]
    public async Task CodeThatRunsIsTakenIntoTheDownloadAndNotFetchedAgain()
    {
        WriteGame();
        var installer = Installer();
        var chunks = new FakeChunks("new code"u8.ToArray(), 4);
        var plan = CodeOnlyPlan(chunks);
        var check = await installer.CheckCodeAsync(installer.Check(new BranchBuild(GameInstaller.BetaBranch, 26660232, 999)), plan, chunks.Source,
            _ => Task.FromResult(new CodeCheck(null, ["Smaller fonts"], [new ModLeftOut("Opt", "Optional Mod", "it does not fit")])), CancellationToken.None);
        Assert.Equal(GameVersionProblem.None, check.Problem);
        Assert.Equal(["Smaller fonts"], check.Skipped);
        Assert.Equal("Optional Mod", Assert.Single(check.LeftOut!).Name);
        Assert.Contains("plays without: Smaller fonts", GameInstallMessages.UntestedNote(check));
        int fetched = chunks.Reads.Count;

        installer.Begin(GameInstaller.BetaBranch, 999, 26660232);
        installer.TakeCheckedCode(999, plan);
        Assert.False(Directory.Exists(Game + GameInstaller.CheckSuffix));
        var result = await installer.DownloadAsync(plan, chunks.Source, null, CancellationToken.None);
        Assert.Equal(1, result.ReusedFiles);
        Assert.Equal(fetched, chunks.Reads.Count);
        Assert.Equal("new code", File.ReadAllText(Path.Combine(Game, "original/sts2.dll")));
    }

    [Fact]
    public async Task ATestedBuildsCodeIsNotFetchedToCheck()
    {
        var installer = Installer();
        var chunks = new FakeChunks("code"u8.ToArray(), 4);
        var check = await installer.CheckCodeAsync(installer.Check(new BranchBuild(GameInstaller.NormalBranch, 9, Manifest)), CodeOnlyPlan(chunks), chunks.Source,
            _ => throw new InvalidOperationException("checked"), CancellationToken.None);
        Assert.Equal(GameVersionProblem.None, check.Problem);
        Assert.False(check.CodeChecked);
        Assert.Empty(chunks.Reads);
        Assert.False(Directory.Exists(Game + GameInstaller.CheckSuffix));
    }

    [Fact]
    public void DeletingTheGameDeletesCheckedCodeToo()
    {
        WriteGame();
        Directory.CreateDirectory(Path.Combine(Game + GameInstaller.CheckSuffix, "999", "original"));
        Installer().Delete();
        Assert.False(Directory.Exists(Game));
        Assert.False(Directory.Exists(Game + GameInstaller.CheckSuffix));
    }

    [Fact]
    public void AVersionSteamDoesNotOfferIsSaidSo() =>
        Assert.Equal(GameVersionProblem.NotOnSteam, Installer().Check(null).Problem);

    [Fact]
    public void ABuildWithTheProfilesManifestIsTestedWhateverItsBuildNumber()
    {
        var check = Installer().Check(new BranchBuild("public-beta", 12345, Manifest));
        Assert.Equal(GameVersionProblem.None, check.Problem);
        Assert.Same(Profile, check.Profile);
    }

    [Fact]
    public void TooLittleSpaceIsSaidBeforeAnythingIsDeleted()
    {
        WriteGame(100);
        _free = 500;
        var installer = Installer();
        var check = installer.Check(new BranchBuild("public-beta", 1, Manifest));
        check = installer.CheckSpace(check, installer.Plan(Profile, ManifestOf(pack: 10)));
        Assert.Equal(GameVersionProblem.NotEnoughSpace, check.Problem);
        Assert.Equal(Peak, check.RequiredBytes);
        Assert.Equal(603, check.AvailableBytes);
        Assert.True(File.Exists(Path.Combine(Game, "FullGame.pck")));
    }

    [Fact]
    public void TheCurrentGameCountsAsSpaceBecauseItGoesFirst()
    {
        WriteGame(600);
        _free = 500;
        var installer = Installer();
        var check = installer.CheckSpace(installer.Check(new BranchBuild("public-beta", 1, Manifest)), installer.Plan(Profile, ManifestOf(pack: 10)));
        Assert.Equal(GameVersionProblem.None, check.Problem);
    }

    [Fact]
    public void PeakDiskIsEstimatedFromTheManifestAndNeverBelowTheProfilesFigure()
    {
        var installer = Installer();
        var untested = installer.Plan(null, ManifestOf(pack: 10_000));
        // The files, then the converted textures and the game's pack beside Steam's pack.
        long files = untested.Sum(file => (long)file.Source.TotalSize);
        Assert.Equal(files + 15_000, GameInstaller.PeakDiskBytes(null, untested));
        Assert.Equal(Peak, GameInstaller.PeakDiskBytes(Profile, installer.Plan(Profile, ManifestOf(pack: 10))));
        Assert.Equal(files + 15_000, GameInstaller.PeakDiskBytes(Profile, installer.Plan(Profile, ManifestOf(pack: 10_000))));
    }

    [Fact]
    public void BeginDeletesOnlyTheGameFolderAndRecordsTheDownload()
    {
        WriteGame();
        File.WriteAllText(Path.Combine(_root, "profile.save"), "save");
        Directory.CreateDirectory(Path.Combine(_root, "launcher"));
        File.WriteAllText(Path.Combine(_root, "launcher/credentials"), "sign-in");

        var installer = Installer();
        installer.Begin("public-beta", Manifest, 77);

        Assert.Empty(Directory.EnumerateFileSystemEntries(Game));
        Assert.Equal("save", File.ReadAllText(Path.Combine(_root, "profile.save")));
        Assert.Equal("sign-in", File.ReadAllText(Path.Combine(_root, "launcher/credentials")));
        Assert.Equal(new PendingGameDownload("public-beta", Manifest, true, 77), installer.Pending);
        Assert.Equal([Game], _excluded);
    }

    [Fact]
    public void BeginOfADownloadUnderWayKeepsWhatItFetched()
    {
        var installer = Installer();
        installer.Begin("public-beta", Manifest);
        File.WriteAllText(Path.Combine(Game, "file.partial"), "fetched");
        installer.Begin("public-beta", Manifest);
        Assert.True(File.Exists(Path.Combine(Game, "file.partial")));
    }

    [Fact]
    public void AnInterruptedDeleteIsFinished()
    {
        WriteGame();
        File.WriteAllText(Record, """{"branch":"public-beta","manifest":"500","cleared":false}""");
        Installer().Begin("public-beta", Manifest);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Game));
    }

    [Fact]
    public void ADownloadOfAnotherVersionStartsAgain()
    {
        var installer = Installer();
        installer.Begin("public-beta", Manifest);
        File.WriteAllText(Path.Combine(Game, "file.partial"), "fetched");
        installer.Begin("public", Manifest);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Game));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"branch":"public-beta"}""")]
    [InlineData("""{"branch":"","manifest":"0","cleared":false}""")]
    public void ARecordThisAppCannotUseCountsAsNone(string record)
    {
        File.WriteAllText(Record, record);
        Assert.Null(Installer().Pending);
    }

    [Fact]
    public void AnUntestedDownloadUnderWayCarriesOn()
    {
        File.WriteAllText(Record, """{"branch":"public","manifest":"12","cleared":true}""");
        var pending = Installer().Pending!;
        Assert.Equal(new PendingGameDownload("public", 12, true), pending);
        Assert.False(Installer().CheckPending(pending).Tested);
    }

    [Fact]
    public void ACheckOfADownloadUnderWayKeepsItsBuild()
    {
        var installer = Installer();
        installer.Begin("public-beta", Manifest, 31);
        var check = installer.CheckPending(installer.Pending!);
        Assert.Equal(GameVersionProblem.None, check.Problem);
        Assert.Equal(new BranchBuild("public-beta", 31, Manifest), check.Build);
    }

    [Fact]
    public async Task TheRecordEndsOnlyWithTheLastFileAndTheGameIsRecorded()
    {
        var installer = Installer();
        installer.Begin("public-beta", Manifest, 24724944);
        var content = "the game"u8.ToArray();
        var chunks = new FakeChunks(content, 4);
        var plan = new[] { new DepotFile(chunks.File(), Path.Combine(Game, "original/sts2.dll"), new string('0', 64)) };
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.DownloadAsync(plan, chunks.Source, null, CancellationToken.None));
        Assert.NotNull(installer.Pending);
        Assert.Null(InstalledBuild.Read(Game));

        plan = [plan[0] with { Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)) }];
        await installer.DownloadAsync(plan, chunks.Source, null, CancellationToken.None);
        Assert.Null(installer.Pending);
        Assert.Equal(content, File.ReadAllBytes(plan[0].Path));
        Assert.Equal(new InstalledBuild("public-beta", Manifest, 24724944, "1.2.3", Tested: true), InstalledBuild.Read(Game));
    }

    [Fact]
    public async Task AnUntestedBuildIsCheckedBySteamsHashAndRecordedWithItsOwnVersion()
    {
        var installer = Installer();
        installer.Begin("public", 999, 23811903);
        var info = """{"version":"v0.103.2"}"""u8.ToArray();
        var chunks = new FakeChunks(info, 8);
        var source = chunks.File();
        source.FileHash = SHA1.HashData("something else"u8);
        var plan = new[] { new DepotFile(source, Path.Combine(Game, "release_info.json"), null) };
        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => installer.DownloadAsync(plan, chunks.Source, null, CancellationToken.None));
        Assert.Contains("Steam's hash", refused.Message);
        Assert.False(File.Exists(plan[0].Path));

        source.FileHash = SHA1.HashData(info);
        await installer.DownloadAsync(plan, chunks.Source, null, CancellationToken.None);
        Assert.Equal(new InstalledBuild("public", 999, 23811903, "0.103.2", Tested: false), InstalledBuild.Read(Game));
    }

    [Fact]
    public void APlanNamesWhereEachFileGoesSmallestFirst()
    {
        var plan = Installer().Plan(Profile, ManifestOf());

        Assert.Equal(new[] { "release_info.json", "Steamworks.NET.dll", "original/Sentry.Godot.dll", "original/Sentry.dll", "SmartFormat.ZString.dll", "SmartFormat.dll", "original/sts2.dll", "original/Slay the Spire 2.pck" },
            plan.Select(file => Path.GetRelativePath(Game, file.Path)));
        Assert.Equal(Hash("info"), plan[0].Sha256);
        Assert.Equal(Hash("dll"), plan[6].Sha256);
        Assert.Equal(Hash("pack"), plan[7].Sha256);
        // The profile pins no Sentry: Steam's hash alone checks it.
        Assert.Null(plan[3].Sha256);
    }

    [Fact]
    public void AnUntestedPlanIsCheckedBySteamsHashesAlone() =>
        Assert.All(Installer().Plan(null, ManifestOf()), file => Assert.Null(file.Sha256));

    [Fact]
    public void AManifestWithoutAFileEveryBuildNeedsIsRefused()
    {
        var refused = Assert.Throws<InvalidDataException>(() => Installer().Plan(null, ManifestOf(1000, "SmartFormat.dll")));
        Assert.Contains("SmartFormat.dll", refused.Message);
    }

    [Fact]
    public void AnUntestedBuildMissingAReportingAssemblyIsAllowedUnlessTheProfilePinsIt()
    {
        var plan = Installer().Plan(null, ManifestOf(1000, "Sentry.Godot.dll"));
        Assert.Equal(7, plan.Count);
        Assert.DoesNotContain(plan, file => file.Path.EndsWith("Sentry.Godot.dll"));

        var pinning = Profile with { Inputs = new Dictionary<string, string> { ["sts2.dll"] = Hash("dll"), ["Sentry.Godot.dll"] = Hash("godot") } };
        Assert.Throws<InvalidDataException>(() => Installer().Plan(pinning, ManifestOf(1000, "Sentry.Godot.dll")));
    }
}

/// <summary>
/// The real manifest of the installed tested version, from Steam's cache on this Mac, with the real pack. Skipped where the install is
/// not a tested version (its <c>release_info.json</c> is no profile's, as after a Steam update) or its manifest is not cached.
/// </summary>
public sealed class InstalledManifestFactAttribute : FactAttribute
{
    public InstalledManifestFactAttribute()
    {
        if (InstalledManifest.Profile == null) Skip = "No install of a tested version on this Mac.";
        else if (!File.Exists(InstalledManifest.Path)) Skip = "No Steam manifest of the installed version on this Mac.";
    }
}

internal static class InstalledManifest
{
    private static readonly string Steam = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Application Support/Steam");

    /// <summary>The game Steam installed, or with <c>STS2_GAME_DATA</c> the folder that data folder is in, such as Steam's <c>download_depot</c> output.</summary>
    public static readonly string Game = Environment.GetEnvironmentVariable("STS2_GAME_DATA") is { } data
        ? System.IO.Path.GetFullPath(System.IO.Path.Combine(data, "../../../.."))
        : System.IO.Path.Combine(Steam, "steamapps/common/Slay the Spire 2");

    private static readonly string ReleaseInfo = System.IO.Path.Combine(Game, "SlayTheSpire2.app/Contents/Resources", GameLayout.ReleaseInfo);

    /// <summary>The tested version in <see cref="Game"/>.</summary>
    public static readonly GameProfile? Profile = File.Exists(ReleaseInfo) ? GameProfile.ForReleaseInfo(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(ReleaseInfo)))) : null;

    public static string Path => PathOf(Profile!.Steam!.Manifest);
    public static string PathOf(ulong manifest) => System.IO.Path.Combine(Steam, "depotcache", $"{GameLayout.Depot}_{manifest}.manifest");
}

public sealed class RealManifestTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("real-manifest-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [InstalledManifestFact]
    public void TheProfilesFilesAreAllInTheManifestWithTheirInstalledSizes()
    {
        var profile = InstalledManifest.Profile!;
        var manifest = DepotManifest.LoadFromFile(InstalledManifest.Path)!;
        Assert.Equal(profile.Steam!.Manifest, manifest.ManifestGID);
        var installer = new GameInstaller(_folder, GameProfile.Known, () => 0);
        var plan = installer.Plan(profile, manifest);
        Assert.Equal(8, plan.Count);
        Assert.All(plan, file => Assert.NotNull(file.Sha256));
        Assert.All(plan, file => Assert.NotNull(file.SteamSha1));
        foreach (var file in plan)
        {
            string installed = Path.Combine(InstalledManifest.Game, file.Source.FileName);
            Assert.Equal(new FileInfo(installed).Length, (long)file.Source.TotalSize);
        }
        Assert.InRange(GameInstaller.DownloadBytes(plan), 1_100_000_000, 1_300_000_000);
        // The estimate from the manifest covers what the version needs at its fullest: Steam's files, the converted textures and the game's pack.
        Assert.InRange(GameInstaller.PeakDiskBytes(null, plan), profile.Steam.PeakDiskBytes, 5_500_000_000);
    }

    [InstalledManifestFact]
    public async Task EveryFileOfTheRealGameCheckedAsAResumeIsFoundWhole()
    {
        var manifest = DepotManifest.LoadFromFile(InstalledManifest.Path)!;
        var installer = new GameInstaller(_folder, GameProfile.Known, () => 0);
        var plan = installer.Plan(InstalledManifest.Profile, manifest);
        foreach (var file in plan)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
            // A clone: it takes no space and no time, and the installed game is only read.
            using var copy = Process.Start("cp", ["-c", Path.Combine(InstalledManifest.Game, file.Source.FileName), file.Path + DepotDownload.PartialSuffix]);
            await copy.WaitForExitAsync();
            Assert.Equal(0, copy.ExitCode);
        }
        // Both hashes are checked as each file is finished: Steam's SHA-1 and the profile's SHA-256.
        var result = await new DepotDownload(new NoServer(), plan).RunAsync(CancellationToken.None);
        Assert.Equal(0, result.DownloadedChunks);
        Assert.Equal(plan.Sum(file => file.Source.Chunks.Count), result.ReusedChunks);
        Assert.All(plan, file => Assert.True(File.Exists(file.Path)));
    }

    private sealed class NoServer : IDepotChunkSource
    {
        public Task<int> ReadAsync(DepotManifest.ChunkData chunk, byte[] destination, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Everything was already there.");
    }
}
