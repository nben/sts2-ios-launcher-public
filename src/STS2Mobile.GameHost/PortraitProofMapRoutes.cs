using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private sealed record MapLeg(object From, object To, MapLegKind Kind, IReadOnlyList<TextureRect> Dots);

    private static async Task TravelByMapAsync(SceneTree tree, Control map, object run, object destination)
    {
        // The first travel prompt appears after the act's opening pan finishes.
        for (int frame = 0; frame < 360 && Field(map, "_actAnimTween") != null; frame += 10)
            await WaitFramesAsync(tree, 10);
        await WaitFramesAsync(tree, 70);
        if (FindScreen(tree, "NMapSelectFtue") != null)
        {
            await TapFtueConfirmAsync(tree);
            if (FindScreen(tree, "NMapSelectFtue") != null)
                throw new InvalidOperationException("The map tutorial stayed open before travel.");
        }
        Control point = Descendants(map).OfType<Control>().First(c => c.GetType().BaseType?.Name == "NMapPoint" &&
            Equals(Prop(c, "Point"), destination) && Prop(c, "State")?.ToString() == "Travelable");
        if (!map.IsVisibleInTree() || !tree.Root.GetVisibleRect().HasPoint(CentreOf(point)))
            throw new InvalidOperationException($"The destination {destination} is outside the visible map.");
        await TapAsync(tree, CentreOf(point));
        for (int frame = 0; frame < 300 && (map.IsVisibleInTree() || !Equals(Prop(run, "CurrentMapPoint"), destination)); frame += 10)
            await WaitFramesAsync(tree, 10);
        if (map.IsVisibleInTree() || !Equals(Prop(run, "CurrentMapPoint"), destination))
            throw new InvalidOperationException($"Map travel did not arrive at {destination} at {CentreOf(point)}. " +
                $"Current={Prop(run, "CurrentMapPoint")} open={Prop(map, "IsOpen")} traveling={Prop(map, "IsTraveling")} " +
                $"tutorial={FindScreen(tree, "NMapSelectFtue") != null} hover={tree.Root.GuiGetHoveredControl()?.Name}");
        await WaitFramesAsync(tree, 90);
    }

    private static bool MapShareFits(SceneTree tree, Control map, out string detail)
    {
        Control share = map.GetNode<Control>("%ShareButton");
        Rect2 hit = TouchRectOf(share);
        Control legend = map.GetNode<Control>("%MapLegend");
        Control tools = map.GetNode<Control>("%DrawingTools");
        float minTarget = SafeAreaCanvas.IsPortrait ? PortraitBands.MinTarget : LandscapeSafeArea.Measure(tree.Root).TouchTarget;
        detail = $"share={hit} tools={CanvasRect(tools)}";
        return share.IsVisibleInTree() && hit.Size.Y >= minTarget - 1f &&
            ScreenBounds(tree).Grow(1f).Encloses(hit) &&
            (!legend.IsVisibleInTree() || !CanvasRectOf(legend).Intersects(hit)) &&
            (!tools.IsVisibleInTree() || !CanvasRectOf(tools).Intersects(hit));
    }

    /// <summary>
    /// The travel map after the first fight: the routes still open stand out against the map with the legend closed
    /// and open, a fork several floors ahead can be traced, the current room and its next rooms are marked and clear
    /// of the legend, and panning from a room or holding a room type in the legend does not travel.
    /// </summary>
    private static async Task RunMapRoutesAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, closeRelicHover: true);
        var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        object run = Prop(player, "RunState")!;
        if (Prop(run, "CurrentRoom")?.GetType().Name == "EventRoom")
        {
            DismissFtues(tree, Sts2);
            await (Task)CallStatic(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom"), "Proceed")!;
            await WaitFramesAsync(tree, 100);
            object currentPoint = Prop(run, "CurrentMapPoint")!;
            object fight = ((IEnumerable)Prop(currentPoint, "Children")!).Cast<object>()
                .First(p => Prop(p, "PointType")?.ToString() == "Monster");
            await TravelByMapAsync(tree, map, run, fight);
        }
        else
        {
            // With the Ancient locked, the first fight is the starting point itself.
            await EnterFirstRewardFightAsync(tree, map, run);
        }
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        await WaitFramesAsync(tree, 180);
        DismissFtues(tree, Sts2);
        Control rewards = FindScreen(tree, "NRewardsScreen") ?? throw new InvalidOperationException("The loot screen did not open.");
        Control leave = rewards.GetNode<Control>("ProceedButton");
        await TapAsync(tree, CentreOf(leave));
        await WaitFramesAsync(tree, 45);
        if (FindScreen(tree, "NCombatRewardFtue") is { } reminder)
        {
            await TapAsync(tree, CentreOf(reminder.GetNode<Control>("FtuePopup/FtueConfirmButton")));
            await WaitFramesAsync(tree, 30);
            await TapAsync(tree, CentreOf(leave));
        }
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        if (!map.IsVisibleInTree() || Prop(map, "IsTravelEnabled") is not true)
            throw new InvalidOperationException("The travel map did not open after the loot.");

        var results = new List<string>();
        var failures = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
            if (!passed) failures.Add(step);
        }
        Rect2 canvas = tree.Root.GetVisibleRect();
        var pointNodes = (IDictionary)Field(map, "_mapPointDictionary")!;
        object current = Prop(Prop(run, "CurrentMapPoint")!, "coord")!;
        int visited = ((ICollection)Prop(run, "VisitedMapCoords")!).Count;
        Control currentNode = (Control)pointNodes[current]!;
        Control[] nextNodes = pointNodes.Values.Cast<Control>().Where(p => Prop(p, "State")?.ToString() == "Travelable").ToArray();
        bool permanent = !portrait && LandscapeSafeArea.Measure(tree.Root).IsDesktopSized;
        Button? Pill() => portrait ? PortraitBetweenLayout.LegendPill(map) : map.GetNodeOrNull<Button>("LandscapeLegendPill");
        Control legend = map.GetNode<Control>("%MapLegend");
        bool Stayed() => map.IsVisibleInTree() && Prop(map, "IsTraveling") is not true &&
            Equals(Prop(Prop(run, "CurrentMapPoint")!, "coord"), current) && ((ICollection)Prop(run, "VisitedMapCoords")!).Count == visited;
        bool ClearOfLegend(Control point)
        {
            Rect2 rect = TouchRectOf(point);
            return canvas.Encloses(rect) && (Pill() is not { Visible: true } pill || !TouchRectOf(pill).Intersects(rect)) &&
                (!legend.IsVisibleInTree() || !CanvasRectOf(legend).Intersects(rect));
        }
        string Here()
        {
            var marker = (Control)Field(map, "_marker")!;
            bool marked = marker.IsVisibleInTree() && CanvasRectOf(marker).Intersects(CanvasRectOf(currentNode));
            bool clear = ClearOfLegend(currentNode) && nextNodes.Length > 0 && nextNodes.All(ClearOfLegend);
            return marked && clear ? "" : $"marked={marked} clear={clear} next={nextNodes.Length}";
        }

        await WaitFramesAsync(tree, 12);
        object start = Prop(Prop(run, "Map")!, "StartingMapPoint")!;
        Control room = (Control)pointNodes[Prop(start, "coord")!]!;
        ShowFtue("NMapSelectFtue", room);
        await WaitFramesAsync(tree, 70);
        Control intro = FindScreen(tree, "NMapSelectFtue") ?? throw new InvalidOperationException("Map tutorial missing.");
        Rect2 safe = ScreenBounds(tree).Grow(1f);
        Rect2 title = CanvasRectOf(intro.GetNode<Control>("%Header"));
        Rect2 text = CanvasRectOf(intro.GetNode<Control>("%Description"));
        Rect2 button = TouchRectOf(intro.GetNode<Control>("%FtueConfirmButton"));
        Rect2 content = title.Merge(text).Merge(button);
        Control arrow = intro.GetNode<Control>("%Positioner/FtuePopup/Arrow");
        Vector2 tip = arrow.GetGlobalTransformWithCanvas() * (arrow.Size * new Vector2(0.08f, 0.94f));
        Vector2 target = CentreOf(room);
        float minTarget = portrait ? PortraitBands.MinTarget : LandscapeSafeArea.Measure(tree.Root).TouchTarget;
        await Check("routes-intro", safe.Encloses(content) && button.Size.Y >= minTarget - 1f &&
            !content.Intersects(CanvasRectOf(room)) && Math.Abs(tip.X - target.X) < 30f && target.Y - tip.Y is > 0f and < 125f,
            $"title={title} text={text} button={button} tip={tip} room={CanvasRect(room)}");
        await TapFtueConfirmAsync(tree);
        if (FindScreen(tree, "NMapSelectFtue") != null || !Stayed())
            throw new InvalidOperationException("The travel map did not stay open after the tutorial.");

        List<MapLeg> legs = MapLegs(map);
        Color background = (Color)Prop(Prop(run, "Act")!, "MapBgColor")!;
        string contrast = "";
        string Styling(List<MapLeg> routes)
        {
            if (!permanent) return RouteStyling(routes, background, out contrast);
            bool missing = routes.Where(l => l.Kind is MapLegKind.Next or MapLegKind.Onward)
                .Any(l => l.Dots.Count == 0 || l.Dots.Any(d => !d.IsVisibleInTree() || d.Modulate.A <= 0f));
            return missing ? "missing route dots" : "";
        }
        string styling = Styling(legs);
        int currentRow = Row(current);
        var ahead = legs.Where(l => l.Kind == MapLegKind.Onward && Row(l.From) >= currentRow + 3).ToList();
        // The lowest room three or more floors ahead where an open route splits: the fork the pan must bring into view.
        MapLeg[] fork = ahead.GroupBy(l => l.From).Where(g => g.Count() > 1).OrderBy(g => Row(g.Key)).FirstOrDefault()?.ToArray() ?? [];
        bool ForkOnScreen() => fork.Length > 0 && ClearOfLegend((Control)pointNodes[fork[0].From]!) &&
            fork.All(l => l.Dots.All(d => canvas.Encloses(CanvasRectOf(d))));
        string here = Here();
        Rect2 shareClosed = TouchRectOf(map.GetNode<Control>("%ShareButton"));
        var tools = map.GetNode<Control>("%DrawingTools/HBoxContainer").GetChildren().OfType<Control>()
            .Where(c => c.IsVisibleInTree()).Select(TouchRectOf).ToArray();
        bool toolsFit = tools.Length == 3 && Separate(tools.Select(t => t.Grow(-0.5f)).ToArray()) &&
            tools.All(t => safe.Encloses(t) && Math.Min(t.Size.X, t.Size.Y) >= minTarget - 1f);
        await Check(permanent ? "routes-legend" : "routes-legend-closed", MapShareFits(tree, map, out string share) &&
            styling.Length == 0 && here.Length == 0 && fork.Length > 0 && legend.IsVisibleInTree() == permanent,
            $"{share} {contrast} {styling} {here} ahead={ahead.Count} fork-row={(fork.Length > 0 ? Row(fork[0].From) : -1)} current-row={currentRow} legs={string.Join(",", legs.GroupBy(l => l.Kind).Select(g => $"{g.Key}:{g.Count()}"))}");

        if (!permanent)
        {
            await TapAsync(tree, CentreOf(Pill()!));
            await WaitFramesAsync(tree, 25);
        }
        Control merchant = legend.GetNode<Control>("LegendItems/MerchantLegendItem");
        Rect2[] rows = legend.GetNode<Control>("LegendItems").GetChildren().OfType<Control>()
            .Where(c => c.IsVisibleInTree()).Select(TouchRectOf).ToArray();
        bool rowsFit = rows.Length > 0 && Separate(rows.Select(r => r.Grow(-0.5f)).ToArray()) &&
            rows.All(r => safe.Encloses(r) && (!permanent || r.Size.Y >= minTarget - 1f));
        var shopIcons = pointNodes.Values.Cast<Control>().Where(p => Prop(Prop(p, "Point")!, "PointType")?.ToString() == "Shop")
            .Select(p => p.GetNode<Control>("%Icon")).ToDictionary(icon => icon, icon => icon.Scale.X);
        Vector2 at = CentreOf(merchant);
        SendTouch(tree, at, pressed: true);
        bool highlighted;
        try
        {
            await WaitFramesAsync(tree, 12);
            highlighted = shopIcons.Count > 0 && shopIcons.All(pair => pair.Key.Scale.X > pair.Value + 0.05f);
        }
        finally
        {
            SendTouch(tree, at, pressed: false);
        }
        await WaitFramesAsync(tree, 20);
        here = Here();
        styling = Styling(MapLegs(map));
        Rect2 shareOpen = TouchRectOf(map.GetNode<Control>("%ShareButton"));
        bool fixedShare = shareClosed.Position.DistanceTo(shareOpen.Position) < 1f && shareClosed.Size.DistanceTo(shareOpen.Size) < 1f;
        await Check("routes-legend-open", MapShareFits(tree, map, out share) && fixedShare && toolsFit && rowsFit &&
            legend.IsVisibleInTree() && highlighted && Stayed() && here.Length == 0 && styling.Length == 0,
            $"{share} fixed={fixedShare} toolsFit={toolsFit} targets={string.Join(", ", tools)} rowsFit={rowsFit} rows={string.Join(", ", rows)} legend={legend.IsVisibleInTree()} shop-icons={shopIcons.Count} highlighted={highlighted} stayed={Stayed()} {here} {styling}");

        // A pan that starts on a room the player could travel to, as a thumb would, carries the map down to show the routes ahead.
        Vector2 from = CentreOf(nextNodes[0]);
        int pans = 0;
        for (; pans == 0 || pans < 4 && !ForkOnScreen(); pans++)
        {
            await DragAsync(tree, from, from + new Vector2(0f, canvas.Size.Y * 0.3f), 16);
            await WaitFramesAsync(tree, 60);
            from = canvas.GetCenter() - new Vector2(0f, canvas.Size.Y * 0.2f);
        }
        await Check("routes-ahead-legend-open", Stayed() && ForkOnScreen() && legend.IsVisibleInTree(),
            $"stayed={Stayed()} fork-on-screen={ForkOnScreen()} pans={pans}");

        if (!permanent)
        {
            await TapAsync(tree, CentreOf(Pill()!));
            await WaitFramesAsync(tree, 25);
            styling = RouteStyling(MapLegs(map), background, out _);
            await Check("routes-ahead-legend-closed", Stayed() && ForkOnScreen() && !legend.IsVisibleInTree() && styling.Length == 0,
                $"stayed={Stayed()} fork-on-screen={ForkOnScreen()} {styling}");
        }

        GD.Print("Map route results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Map routes failed: " + string.Join(", ", failures));
    }

    private static int Row(object coord) => Convert.ToInt32(Field(coord, "row"));

    private static List<MapLeg> MapLegs(Control map)
    {
        var paths = (IDictionary)Field(map, "_paths")!;
        var points = (IDictionary)Field(map, "_mapPointDictionary")!;
        bool InState(object coord, string state) => points.Contains(coord) && Prop(points[coord]!, "State")?.ToString() == state;
        var pairs = paths.Keys.Cast<ITuple>().Select(t => (From: t[0]!, To: t[1]!)).ToList();
        Dictionary<(object From, object To), MapLegKind> kinds =
            MapRouteMath.ClassifyLegs(pairs, c => InState(c, "Traveled"), c => InState(c, "Travelable"));
        return paths.Keys.Cast<ITuple>()
            .Select(t =>new MapLeg(t[0]!, t[1]!, kinds[(t[0]!, t[1]!)], (IReadOnlyList<TextureRect>)paths[t]!)).ToList();
    }

    /// <summary>
    /// What is wrong with the dots' look, or nothing: next legs the largest, onward legs larger and dark enough to read
    /// against the map (contrast 2.5 or more), unreachable legs faded. Contrast is the WCAG ratio of relative luminance.
    /// </summary>
    private static string RouteStyling(List<MapLeg> legs, Color background, out string contrast)
    {
        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(float v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        double Ratio(Color c)
        {
            Color seen = background.Lerp(new Color(c.R, c.G, c.B), c.A);
            double a = Luminance(seen) + 0.05, b = Luminance(background) + 0.05;
            return Math.Max(a, b) / Math.Min(a, b);
        }
        TextureRect[] Dots(MapLegKind kind) => legs.Where(l => l.Kind == kind).SelectMany(l => l.Dots).ToArray();
        TextureRect[] next = Dots(MapLegKind.Next), onward = Dots(MapLegKind.Onward), unreachable = Dots(MapLegKind.Unreachable);
        double onwardRatio = onward.Length > 0 ? onward.Min(d => Ratio(d.Modulate)) : 0;
        double fadedRatio = unreachable.Length > 0 ? unreachable.Max(d => Ratio(d.Modulate)) : 0;
        contrast = $"onward-contrast={onwardRatio:F2} unreachable-contrast={fadedRatio:F2}";
        var problems = new List<string>();
        if (next.Length == 0 || next.Any(d => d.Scale.X < 1.5f)) problems.Add($"next={next.Length}");
        if (onward.Length == 0 || onward.Any(d => d.Scale.X < 1.25f) || onwardRatio < 2.5) problems.Add($"onward={onward.Length}");
        if (unreachable.Length == 0 || unreachable.Any(d => d.Modulate.A > 0.5f) || fadedRatio >= onwardRatio) problems.Add($"unreachable={unreachable.Length}");
        return string.Join(" ", problems);
    }
}
