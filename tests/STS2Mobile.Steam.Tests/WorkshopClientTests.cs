using ProtoBuf;
using SteamKit2;
using SteamKit2.Internal;
using STS2Mobile.Steam.Workshop;

namespace STS2Mobile.Steam.Tests;

/// <summary>A stand-in for Steam's Workshop service: it answers GetDetails from a catalogue and records every request.</summary>
internal sealed class FakeWorkshop : IWorkshopCalls
{
    public const uint App = 2868840;
    public Dictionary<ulong, PublishedFileDetails> Catalogue { get; } = [];
    public List<(string Method, object Request)> Requests { get; } = [];
    public List<PublishedFileDetails> Listing { get; } = [];
    public ulong SteamId => 76561198000000001;

    public Task<TResult> SendAsync<TRequest, TResult>(string method, TRequest request)
        where TRequest : IExtensible, new()
        where TResult : IExtensible, new()
    {
        Requests.Add((method, request!));
        object response = request switch
        {
            CPublishedFile_GetDetails_Request details => Details(details),
            CPublishedFile_QueryFiles_Request => WithListing(new CPublishedFile_QueryFiles_Response()),
            CPublishedFile_GetUserFiles_Request => WithListing(new CPublishedFile_GetUserFiles_Response()),
            _ => throw new NotSupportedException(method),
        };
        return Task.FromResult((TResult)response);
    }

    public static PublishedFileDetails Item(ulong id, ulong manifest = 0, params ulong[] required)
    {
        var item = new PublishedFileDetails
        {
            result = (uint)EResult.OK, publishedfileid = id, consumer_appid = App, title = "Mod " + id,
            hcontent_file = manifest == 0 ? id * 100 : manifest, time_updated = 1000,
        };
        item.children.AddRange(required.Select((child, index) => new PublishedFileDetails.Child { publishedfileid = child, sortorder = (uint)index }));
        return item;
    }

    private CPublishedFile_GetDetails_Response Details(CPublishedFile_GetDetails_Request request)
    {
        var response = new CPublishedFile_GetDetails_Response();
        response.publishedfiledetails.AddRange(request.publishedfileids.Where(Catalogue.ContainsKey).Select(id => Catalogue[id]));
        return response;
    }

    private CPublishedFile_QueryFiles_Response WithListing(CPublishedFile_QueryFiles_Response response)
    {
        response.publishedfiledetails.AddRange(Listing);
        return response;
    }

    private CPublishedFile_GetUserFiles_Response WithListing(CPublishedFile_GetUserFiles_Response response)
    {
        response.publishedfiledetails.AddRange(Listing);
        return response;
    }
}

public sealed class WorkshopClientTests
{
    private readonly FakeWorkshop _steam = new();
    private WorkshopClient Client => new(_steam, FakeWorkshop.App);

    [Fact]
    public async Task SearchAsksForTheGamesItemsByTextOrByPopularityWhenEmpty()
    {
        _steam.Listing.Add(FakeWorkshop.Item(1));
        var found = await Client.SearchAsync("  relics ");
        await Client.SearchAsync("");
        var requests = _steam.Requests.Select(request => (CPublishedFile_QueryFiles_Request)request.Request).ToList();
        Assert.Equal("relics", requests[0].search_text);
        Assert.Equal(12u, requests[0].query_type);
        Assert.Equal(9u, requests[1].query_type);
        Assert.All(requests, request => Assert.Equal(FakeWorkshop.App, request.appid));
        Assert.All(requests, request => Assert.True(request.return_details && request.return_children));
        Assert.Equal("Mod 1", Assert.Single(found).Title);
    }

    [Fact]
    public async Task SubscribedAsksForTheSignedInAccountsSubscriptions()
    {
        await Client.GetSubscribedAsync();
        var request = (CPublishedFile_GetUserFiles_Request)Assert.Single(_steam.Requests).Request;
        Assert.Equal(("GetUserFiles", "mysubscriptions", _steam.SteamId, FakeWorkshop.App), (_steam.Requests[0].Method, request.type, request.steamid, request.appid));
    }

    [Fact]
    public void AnItemThatCannotBeDownloadedSaysWhy()
    {
        var otherGame = FakeWorkshop.Item(1);
        otherGame.consumer_appid = 646570;
        var banned = FakeWorkshop.Item(2);
        banned.banned = true;
        var collection = FakeWorkshop.Item(3);
        collection.file_type = 2;
        var legacy = FakeWorkshop.Item(4);
        legacy.hcontent_file = 0;
        legacy.file_url = "https://steamusercontent-a.akamaihd.net/ugc/4/";
        var hidden = new PublishedFileDetails { publishedfileid = 5, result = (uint)EResult.FileNotFound };
        string?[] problems = [.. new[] { otherGame, banned, collection, legacy, hidden }.Select(item => WorkshopItem.From(item, FakeWorkshop.App).Problem)];
        Assert.Contains("not a Slay the Spire 2 item", problems[0]);
        Assert.Contains("removed", problems[1]);
        Assert.Contains("not a mod", problems[2]);
        Assert.Contains("where this app does not download from", problems[3]);
        Assert.Contains("FileNotFound", problems[4]);
        Assert.Null(WorkshopItem.From(FakeWorkshop.Item(6), FakeWorkshop.App).Problem);
    }

    [Fact]
    public async Task RequiredItemsComeBeforeWhatNeedsThemAndALoopEnds()
    {
        _steam.Catalogue[1] = FakeWorkshop.Item(1, 0, 2, 3);
        _steam.Catalogue[2] = FakeWorkshop.Item(2, 0, 3);
        _steam.Catalogue[3] = FakeWorkshop.Item(3, 0, 1);
        var items = await Client.WithRequiredAsync(1);
        Assert.Equal([3ul, 2, 1], items.Select(item => item.Id));
    }

    [Fact]
    public async Task ARequiredItemSteamDoesNotAnswerForIsKeptWithAProblem()
    {
        _steam.Catalogue[1] = FakeWorkshop.Item(1, 0, 9);
        var items = await Client.WithRequiredAsync(1);
        Assert.Equal([9ul, 1], items.Select(item => item.Id));
        Assert.NotNull(items[0].Problem);
    }

    [Fact]
    public async Task TooManyRequiredItemsAreRefusedBeforeDownloading()
    {
        ulong[] needs = [.. Enumerable.Range(2, WorkshopClient.MaxItemsPerDownload).Select(id => (ulong)id)];
        _steam.Catalogue[1] = FakeWorkshop.Item(1, 0, needs);
        await Assert.ThrowsAsync<InvalidDataException>(() => Client.WithRequiredAsync(1));
    }

    [Fact]
    public void WithoutBranchVersionsTheLatestUploadIsForEveryBranch()
    {
        var item = WorkshopItem.From(FakeWorkshop.Item(1, 555), FakeWorkshop.App);
        Assert.Equal(555ul, item.ManifestFor("public-beta", []));
    }

    [Fact]
    public void TheNewestUploadWhoseRangeHoldsTheBranchIsChosen()
    {
        var details = FakeWorkshop.Item(1, 30);
        details.author_snapshots.Add(new PublishedFileAuthorSnapshot { timestamp = 10, game_branch_min = "", game_branch_max = "public", manifestid = 10 });
        details.author_snapshots.Add(new PublishedFileAuthorSnapshot { timestamp = 20, game_branch_min = "public", game_branch_max = "public", manifestid = 20 });
        details.author_snapshots.Add(new PublishedFileAuthorSnapshot { timestamp = 30, game_branch_min = "public-beta", game_branch_max = "", manifestid = 30 });
        var item = WorkshopItem.From(details, FakeWorkshop.App);
        string[] order = ["legacy", "public", "public-beta"];
        Assert.Equal(20ul, item.ManifestFor("public", order));
        Assert.Equal(30ul, item.ManifestFor("public-beta", order));
        Assert.Equal(10ul, item.ManifestFor("legacy", order));
        Assert.Equal(0ul, item.ManifestFor("unknown", order));
    }

    [Fact]
    public void ALatestUploadMissingFromTheVersionsCountsForEveryBranch()
    {
        var details = FakeWorkshop.Item(1, 99);
        details.time_updated = 50;
        details.author_snapshots.Add(new PublishedFileAuthorSnapshot { timestamp = 10, game_branch_min = "public", game_branch_max = "public", manifestid = 10 });
        Assert.Equal(99ul, WorkshopItem.From(details, FakeWorkshop.App).ManifestFor("public", ["public"]));
    }

    [Fact]
    public async Task AnUpdateIsAnotherUploadForTheBranchAndAGoneItemIsLeftOut()
    {
        _steam.Catalogue[1] = FakeWorkshop.Item(1, 11);
        _steam.Catalogue[2] = FakeWorkshop.Item(2, 22);
        var app = new WorkshopAppInfo(FakeWorkshop.App, ["public"]);
        var updates = await Client.CheckUpdatesAsync(new Dictionary<ulong, ulong> { [1] = 10, [2] = 22, [3] = 30 }, "public", app);
        var update = Assert.Single(updates);
        Assert.Equal((1ul, 11ul), (update.Item.Id, update.Manifest));
    }

    [Theory]
    [InlineData("3512345678", 3512345678ul)]
    [InlineData(" https://steamcommunity.com/sharedfiles/filedetails/?id=3512345678 ", 3512345678ul)]
    [InlineData("https://steamcommunity.com/workshop/filedetails/?l=english&id=42", 42ul)]
    [InlineData("https://example.com/sharedfiles/filedetails/?id=42", null)]
    [InlineData("https://steamcommunity.com.example.com/sharedfiles/filedetails/?id=42", null)]
    [InlineData("https://steamcommunity.com/profiles/?id=42", null)]
    [InlineData("0", null)]
    [InlineData("relics", null)]
    public void AnIdIsReadFromTheNumberOrTheItemsCommunityPage(string text, ulong? expected) =>
        Assert.Equal(expected, WorkshopClient.ParseId(text));

    [Fact]
    public void TheWorkshopDepotAndBranchOrderComeFromTheProductInformation()
    {
        var depots = new KeyValue("depots");
        var branches = new KeyValue("branches");
        foreach (var (name, build) in new[] { ("public-beta", "300"), ("public", "200"), ("legacy", "100") })
        {
            var branch = new KeyValue(name);
            branch.Children.Add(new KeyValue("buildid", build));
            branches.Children.Add(branch);
        }
        depots.Children.Add(branches);
        var info = WorkshopAppInfo.Read(depots, FakeWorkshop.App);
        Assert.Equal(FakeWorkshop.App, info.Depot);
        Assert.Equal(["legacy", "public", "public-beta"], info.BranchesOldestFirst);
        depots.Children.Add(new KeyValue("workshopdepot", "2868841"));
        Assert.Equal(2868841u, WorkshopAppInfo.Read(depots, FakeWorkshop.App).Depot);
    }
}

public sealed class WorkshopDownloadPlanTests
{
    private static readonly WorkshopAppInfo App = new(FakeWorkshop.App, ["public", "public-beta"]);

    private static WorkshopItem Item(ulong id, ulong manifest = 0, params ulong[] required) => WorkshopItem.From(FakeWorkshop.Item(id, manifest, required), FakeWorkshop.App);

    [Fact]
    public void RequiredItemsAlreadyHereAreSkippedAndTheChosenOneIsAlwaysDownloaded()
    {
        var plan = WorkshopDownloadPlan.For([Item(3), Item(2), Item(1, 0, 2, 3)], new HashSet<ulong> { 2, 1 }, "public", "Stable", App);
        Assert.Null(plan.Refusal);
        Assert.Equal([(3ul, 300ul), (1ul, 100ul)], plan.Downloads.Select(download => (download.Item.Id, download.Manifest)));
        Assert.Equal(1, plan.RequiredCount);
    }

    [Fact]
    public void ARequiredItemThatCannotBeDownloadedRefusesTheWholePlan()
    {
        var gone = WorkshopItem.From(new SteamKit2.Internal.PublishedFileDetails { publishedfileid = 2, result = (uint)EResult.FileNotFound }, FakeWorkshop.App);
        var plan = WorkshopDownloadPlan.For([gone, Item(1, 0, 2)], new HashSet<ulong>(), "public", "Stable", App);
        Assert.Empty(plan.Downloads);
        Assert.StartsWith("Mod 1 needs Workshop item 2, which cannot be downloaded", plan.Refusal);
    }

    [Fact]
    public void AnItemWithNoUploadForTheBranchIsRefusedByName()
    {
        var details = FakeWorkshop.Item(1, 10);
        details.author_snapshots.Add(new PublishedFileAuthorSnapshot { timestamp = 1000, game_branch_min = "public", game_branch_max = "public", manifestid = 10 });
        var plan = WorkshopDownloadPlan.For([WorkshopItem.From(details, FakeWorkshop.App)], new HashSet<ulong>(), "public-beta", "Beta", App);
        Assert.Equal("Mod 1 has no upload for the Beta game.", plan.Refusal);
    }
}

public sealed class WorkshopDownloaderTests
{
    private const string Folder = "/downloads/item";

    private static DepotManifest Manifest(params DepotManifest.FileData[] files) => new() { Files = [.. files] };

    private static DepotManifest.FileData File(string name, ulong size = 10, EDepotFileFlag flags = 0, string? link = null) =>
        new() { FileName = name, TotalSize = size, Flags = flags, LinkTarget = link!, Chunks = [] };

    [Fact]
    public void FilesGoUnderTheFolderWithFoldersSkipped()
    {
        var files = WorkshopDownloader.Files(Manifest(File(@"QuickRestart\QuickRestart.json"), File("QuickRestart", 0, EDepotFileFlag.Directory)), Folder);
        Assert.Equal(Path.Combine(Folder, "QuickRestart/QuickRestart.json"), Assert.Single(files).Path);
    }

    [Theory]
    [InlineData("../escape.dll")]
    [InlineData("/etc/hosts")]
    [InlineData("mod/./x.json")]
    [InlineData(@"C:\mod.dll")]
    public void APathOutsideTheFolderIsRefused(string name) =>
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(Manifest(File(name)), Folder));

    [Fact]
    public void ALinkIsRefused()
    {
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(Manifest(File("mod.json", flags: EDepotFileFlag.Symlink)), Folder));
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(Manifest(File("mod.json", link: "/private")), Folder));
    }

    [Fact]
    public void AnUploadOverTheSizeLimitIsRefusedBeforeDownloading() =>
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(
            Manifest(File("a.pck", WorkshopDownloader.MaxBytes / 2 + 1), File("b.pck", WorkshopDownloader.MaxBytes / 2)), Folder));

    [Fact]
    public void AnUploadAtExactLimitPassesAndOverflowSizesAreRefused()
    {
        var exact = WorkshopDownloader.Files(Manifest(File("a.pck", (ulong)WorkshopDownloader.MaxBytes)), Folder);
        Assert.Single(exact);

        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(
            Manifest(File("a.pck", (ulong)WorkshopDownloader.MaxBytes + 1)), Folder));
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(
            Manifest(File("a.pck", (ulong)long.MaxValue + 1)), Folder));
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(
            Manifest(File("a.pck", ulong.MaxValue)), Folder));
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(
            Manifest(File("a.pck", (ulong)long.MaxValue), File("b.pck", (ulong)long.MaxValue)), Folder));
        Assert.Throws<InvalidDataException>(() => WorkshopDownloader.Files(
            Manifest(File("a.pck", 10), File("b.pck", ulong.MaxValue - 5)), Folder));
    }
}
