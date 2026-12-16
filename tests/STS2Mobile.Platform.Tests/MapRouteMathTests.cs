namespace STS2Mobile.Platform.Tests;

public class MapRouteMathTests
{
    // Rows: 0 = start "S", 1 = "A" "B", 2 = "C" "D" "E", 3 = "F". The player walked S -> A and may go to C or D next.
    private static readonly (string, string)[] Legs =
    {
        ("S", "A"), ("S", "B"),
        ("A", "C"), ("A", "D"), ("B", "D"), ("B", "E"),
        ("C", "F"), ("D", "F"), ("E", "F"),
    };

    private static Dictionary<(string From, string To), MapLegKind> Classify(string[] traveled, string[] travelable) =>
        MapRouteMath.ClassifyLegs(Legs, traveled.Contains, travelable.Contains);

    [Fact]
    public void LegsFromTheCurrentRoomAreNextAndRoutesBeyondThemAreOnward()
    {
        var kinds = Classify(new[] { "S", "A" }, new[] { "C", "D" });
        Assert.Equal(MapLegKind.Traveled, kinds[("S", "A")]);
        Assert.Equal(MapLegKind.Next, kinds[("A", "C")]);
        Assert.Equal(MapLegKind.Next, kinds[("A", "D")]);
        Assert.Equal(MapLegKind.Onward, kinds[("C", "F")]);
        Assert.Equal(MapLegKind.Onward, kinds[("D", "F")]);
    }

    [Fact]
    public void BranchesThePlayerLeftBehindAreUnreachableEvenWhereTheyRejoinTheRoute()
    {
        var kinds = Classify(new[] { "S", "A" }, new[] { "C", "D" });
        Assert.Equal(MapLegKind.Unreachable, kinds[("S", "B")]);
        Assert.Equal(MapLegKind.Unreachable, kinds[("B", "D")]);
        Assert.Equal(MapLegKind.Unreachable, kinds[("B", "E")]);
        Assert.Equal(MapLegKind.Unreachable, kinds[("E", "F")]);
    }

    [Fact]
    public void BeforeTheFirstRoomEveryLegIsOnward()
    {
        var kinds = Classify(Array.Empty<string>(), new[] { "S" });
        Assert.All(kinds.Values, kind => Assert.Equal(MapLegKind.Onward, kind));
    }

    [Fact]
    public void RoomsReachableWithoutALegStillOpenTheirRoutes()
    {
        // A travel effect can let the player reach E, which has no leg from the current room A.
        var kinds = Classify(new[] { "S", "A" }, new[] { "C", "E" });
        Assert.Equal(MapLegKind.Next, kinds[("A", "C")]);
        Assert.Equal(MapLegKind.Unreachable, kinds[("A", "D")]);
        Assert.Equal(MapLegKind.Onward, kinds[("E", "F")]);
        Assert.Equal(MapLegKind.Unreachable, kinds[("B", "E")]);
    }
}
