using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunHudAsync(SceneTree tree, NGame game, string proof)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        await EnsureSafeAreaAsync(tree, game);
        bool opening = proof == "hud-start";
        string mode = opening ? "Standard" : char.ToUpperInvariant(proof[4]) + proof[5..];
        bool blitz = mode == "Blitz";
        bool custom = mode == "Custom";
        var failures = new List<string>();
        var results = new List<string>();
        object prefs = Prop(SaveManager.Instance, "PrefsSave")!;
        var timerSetting = prefs.GetType().GetProperty("ShowRunTimer")!;
        object? originalTimer = timerSetting.GetValue(prefs);
        try
        {
            timerSetting.SetValue(prefs, !opening);
            Array? modifiers = mode is "Daily" or "Custom" ? HudModifiers(custom) : null;
            object player = await StartProofRunAsync(tree, game, 0, false, mode == "Standard" && !opening, false,
                closeRelicHover: true, mode: mode, modifiers: modifiers, startingLoadout: opening);
            object run = Prop(player, "RunState")!;
            if (custom)
                Call(player, "AddToMaxPotionCount", 5 - (int)Prop(player, "MaxPotionCount")!);
            var bar = FindScreen(tree, "NTopBar") ?? throw new InvalidOperationException("Missing top bar.");
            DismissFtues(tree, Sts2);
            async Task AdvanceBlitz()
            {
                object start = Prop(Prop(run, "Map")!, "StartingMapPoint")!;
                object next = ((IEnumerable)Prop(start, "Children")!).Cast<object>().First();
                await (Task)Call(bar.GetNode<Control>("%BlitzMap"), "TravelToMapCoord", Prop(next, "coord"))!;
            }
            if (blitz) await AdvanceBlitz();
            else
            {
                var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
                await EnterFirstRewardFightAsync(tree, map, run);
            }
            await WaitFramesAsync(tree, 120);
            DismissFtues(tree, Sts2);
            await WaitFramesAsync(tree, 45);
            Control timer = bar.GetNode<Control>("%TimerContainer");
            if (opening)
            {
                await CheckStartingInventoryAsync(tree, player, bar, enabled => timerSetting.SetValue(prefs, enabled), Check);
                if (failures.Count > 0) throw new InvalidOperationException(string.Join(", ", failures));
                return;
            }
            Control save = Descendants(bar).OfType<Control>().First(n => n.Name == "SaveIndicator");
            object? floor = Prop(run, "CurrentMapCoord");
            var baseline = new Dictionary<Control, Rect2>();
            Vector2 baselineSize = tree.Root.GetVisibleRect().Size;
            string[] steps = blitz ? ["landscape", "portrait", "restored", "act3", "act3-portrait", "act3-full"] :
                custom ? ["landscape", "portrait", "restored", "long-belt", "long-belt-portrait"] : ["landscape", "portrait", "restored"];
            foreach (string step in steps)
            {
                bool portrait = step is "portrait" or "act3-portrait" or "long-belt-portrait";
                if (step == "act3")
                {
                    await RunConsoleCmdAsync(Sts2, "ActConsoleCmd", player, ["3"]);
                    await WaitFramesAsync(tree, 240);
                    DismissFtues(tree, Sts2);
                    if ((int)Prop(run, "CurrentActIndex")! != 2) throw new InvalidOperationException("Act 3 did not load.");
                    Call(player, "AddToMaxPotionCount", 11 - (int)Prop(player, "MaxPotionCount")!);
                    await AdvanceBlitz();
                    await WaitFramesAsync(tree, 150);
                    DismissFtues(tree, Sts2);
                    await WaitFramesAsync(tree, 45);
                    floor = Prop(run, "CurrentMapCoord");
                }
                else if (step == "long-belt")
                {
                    Call(player, "AddToMaxPotionCount", 10 - (int)Prop(player, "MaxPotionCount")!);
                    await WaitFramesAsync(tree, 45);
                }
                else if (step != "landscape")
                {
                    await OpenInRunGraphicsAsync(tree);
                    await StepPaginatorAsync(tree, "PhonePortraitMode", portrait ? 1 : 0, portrait);
                    if (step == "act3-full") await StepPaginatorAsync(tree, "PhoneScreenFit", 1, null);
                    await WaitFramesAsync(tree, 45);
                    if (!portrait && mode == "Standard")
                    {
                        Control relics = FindScreen(tree, "NRelicInventory")!;
                        bool hidden = CanvasRectOf(bar.GetNode<Control>("LeftAlignedStuff")).End.Y <= 0 &&
                            relics.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).All(c => CanvasRectOf(c).End.Y <= 0);
                        await Check("landscape-settings", hidden, $"bar={CanvasRect(bar)} relics={CanvasRect(relics)}");
                    }
                    CloseCapstone(Sts2);
                    await WaitFramesAsync(tree, 80);
                }

                object encounter = Prop(Prop(run, "Act")!, "BossEncounter")!;
                string bossName = (string)Call(Prop(encounter, "Title")!, "GetFormattedText")!;
                var points = Descendants(bar).OfType<Control>().Where(c => c.GetType().Name == "NBlitzTopBarMapPoint" && !c.IsQueuedForDeletion()).ToArray();
                Control boss = blitz ? points.Last() : bar.GetNode<Control>("%BossIcon");
                Control[] icons = bar.GetNode<Control>("%Modifiers").GetChildren().OfType<Control>().ToArray();
                var controls = new List<Control> { bar.GetNode<Control>("%TopBarHp"), timer,
                    bar.GetNode<Control>("%Deck"), bar.GetNode<Control>("%PauseButton") };
                controls.AddRange(Descendants(bar).OfType<Control>().Where(c => c.GetType().Name == "NPotionHolder"));
                if (blitz) controls.AddRange(points);
                else controls.AddRange([bar.GetNode<Control>("%TopBarGold"), bar.GetNode<Control>("%RoomIcon"),
                    bar.GetNode<Control>("%FloorIcon"), boss, bar.GetNode<Control>("%Map")]);
                var canvas = tree.Root.GetVisibleRect();
                var safe = LandscapeSafeArea.Measure(tree.Root);
                float top = portrait ? PortraitLayout.ComputeCapHeight(tree.Root) : 0;
                float left = portrait ? 0 : safe.Left;
                float right = portrait ? canvas.End.X : safe.Right;
                controls.AddRange(icons);
                bool fits = controls.Append(save).All(c => c.IsVisibleInTree() && CanvasRectOf(c).Position.X >= left - 1 &&
                    CanvasRectOf(c).End.X <= right + 1 && CanvasRectOf(c).End.Y > top && CanvasRectOf(c).Position.Y >= top - 32);
                bool clear = controls.All(a => controls.All(b => a == b || !CanvasRectOf(a).Grow(-1).Intersects(CanvasRectOf(b)))) &&
                    controls.All(c => !CanvasRectOf(save).Intersects(CanvasRectOf(c))) &&
                    TimerOnTop(bar, timer);
                if (!portrait && safe.IsDesktopSized)
                {
                    Rect2[] hits = controls.Append(bar.GetNode<Control>("%TopBarPortraitTip")).Select(TouchRectOf).ToArray();
                    clear &= hits.All(r => Math.Min(r.Size.X, r.Size.Y) >= safe.TouchTarget - 0.5f) &&
                        Separate(hits.Select(r => r.Grow(-0.5f)).ToArray());
                }
                if (!blitz)
                {
                    Rect2 floorHit = TouchRectOf(bar.GetNode<Control>("%FloorIcon")).Grow(-0.5f);
                    clear &= !floorHit.Intersects(TouchRectOf(boss)) &&
                        !floorHit.Intersects(TouchRectOf(bar.GetNode<Control>("%RoomIcon")));
                }
                if (custom)
                {
                    var relics = FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree());
                    clear &= relics.All(r => icons.All(c => !CanvasRectOf(PhoneHitArea.Of(r) ?? r).Intersects(CanvasRectOf(c))));
                }
                var row = controls.Append(save);
                if (mode == "Standard" && !portrait)
                    row = row.Concat(FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>()
                        .Where(c => c.GetType().Name == "NRelicInventoryHolder" && c.IsVisibleInTree()));
                bool restored = step != "restored" || (tree.Root.GetVisibleRect().Size.IsEqualApprox(baselineSize) &&
                    row.Count() == baseline.Count && row.All(c => baseline.TryGetValue(c, out var rect) &&
                        rect.Position.DistanceTo(CanvasRectOf(c).Position) < 2 && rect.Size.DistanceTo(CanvasRectOf(c).Size) < 2));
                if (step == "landscape")
                    foreach (Control control in row) baseline[control] = CanvasRectOf(control);
                bool modeOk = blitz ? RouteMatchesRun(bar, run, points) :
                    bar.GetNode<Label>("%FloorNumLabel").Text == Prop(run, "TotalFloor")!.ToString();
                float minWidth = icons.Length == 0 ? 0 : icons.Min(c => CanvasRectOf(c).Size.X);
                int rows = icons.Select(c => CanvasRectOf(c).Position.Y).Distinct().Count();
                bool longBelt = step is "long-belt" or "long-belt-portrait";
                bool shown = icons.Length == (modifiers?.Length ?? 0) && icons.All(c => c.IsVisibleInTree()) &&
                    (!custom || icons.Length > 12 && minWidth >= (portrait && !longBelt ? 80f : 64f) &&
                        (!longBelt || rows == 2 && controls.Count(c => c.GetType().Name == "NPotionHolder") == 10));
                await Check(step, SafeAreaCanvas.IsPortrait == portrait && fits && restored && modeOk && shown && clear &&
                    save.IsVisibleInTree() && Equals(floor, Prop(run, "CurrentMapCoord")),
                    $"fit={fits} clear={clear} restored={restored} route={modeOk} modifiers={icons.Length} rows={rows} minWidth={minWidth} timer={timer.Visible} save={save.Visible} points={points.Length} " +
                    string.Join(" ", controls.Append(save).Select(c => $"{c.Name}{CanvasRect(c)}")));
                if (step == "restored") continue;
                await Inspect(step + "-boss", boss, boss, bossName);
                if (blitz)
                {
                    if (step is "landscape" or "portrait")
                    {
                        await Inspect(step + "-next", points[2], points[2], "");
                        await Inspect(step + "-penultimate", points[^2], points[^2], "");
                    }
                    var history = ((IEnumerable)Prop(run, "MapPointHistory")!).Cast<ICollection>();
                    int firstFloor = 1 + history.Take((int)Prop(run, "CurrentActIndex")!).Sum(act => act.Count);
                    await Inspect(step + "-history", points[0], points[0], firstFloor.ToString(), history: true);
                }
                else
                {
                    var room = bar.GetNode<Control>("%RoomIcon");
                    await Inspect(step + "-room", room, room.GetNode<Control>("Icon"), "");
                }
                if (icons.Length > 0) await Inspect(step + "-modifier", icons[0], icons[0], "");
                if (icons.Length > 2)
                {
                    var middle = icons[icons.Length / 2];
                    await Inspect(step + "-modifier-middle", middle, middle, "");
                }
                if (icons.Length > 1) await Inspect(step + "-modifier-last", icons[^1], icons[^1], "");
                await TapAsync(tree, canvas.GetCenter());
                await WaitFramesAsync(tree, 15);
                if (mode == "Standard")
                    await CheckRelicStripAsync(tree, controls, portrait, Check);
            }
            if (mode is "Dread" or "Standard")
            {
                if (mode == "Standard")
                {
                    var inventory = FindScreen(tree, "NRelicInventory")!;
                    var holders = inventory.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToArray();
                    float top = holders.Min(c => CanvasRectOf(c).Position.Y);
                    Call(player, "AddToMaxPotionCount", 3 - (int)Prop(player, "MaxPotionCount")!);
                    await WaitFramesAsync(tree, 35);
                    Control boss = bar.GetNode<Control>("%BossIcon");
                    bool clear = holders.Length == 30 && Math.Abs(holders.Min(c => CanvasRectOf(c).Position.Y) - top) < 1 &&
                        holders.Select(c => Mathf.RoundToInt(CanvasRectOf(c).Position.Y)).Distinct().Count() <= 2 &&
                        holders.All(c => !TouchRectOf(c).Intersects(CanvasRectOf(save)));
                    await Check("extra-slot", clear && !CanvasRectOf(boss).Intersects(CanvasRectOf(save)) &&
                        !CanvasRectOf(boss).Intersects(CanvasRectOf(timer)), $"relics={CanvasRect(inventory)} boss={CanvasRect(boss)} save={CanvasRect(save)}");
                    await OpenInRunGraphicsAsync(tree);
                    await WaitFramesAsync(tree, 45);
                    await Check("extra-slot-settings", CanvasRectOf(save).End.Y <= 0, $"save={CanvasRect(save)}");
                    CloseCapstone(Sts2);
                    await WaitFramesAsync(tree, 60);
                }
                timerSetting.SetValue(prefs, false);
                int count = mode == "Dread" ? 9 : 10;
                Call(player, "AddToMaxPotionCount", count - (int)Prop(player, "MaxPotionCount")!);
                await TogglePortraitMidRunAsync(tree, Sts2, portrait: true);
                await WaitFramesAsync(tree, 70);
                var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
                Control open = bar.GetNode<Control>("%Map");
                await CheckBelt("portrait-belt");
                async Task<bool> TapMap()
                {
                    bool openingMap = !map.IsVisibleInTree();
                    await TapAsync(tree, CentreOf(open));
                    await WaitFramesAsync(tree, 60);
                    return map.IsVisibleInTree() == openingMap && Equals(Prop(map, "IsOpen"), openingMap) &&
                        Prop(map, "IsTraveling") is false && Equals(floor, Prop(run, "CurrentMapCoord"));
                }
                bool stayed = await TapMap();
                bool aligned = RoomMarkerAligned(map, Prop(run, "CurrentMapPoint")!, out string markerDetail);
                bool strayTip = Descendants(game).OfType<Control>().Any(c => c.GetType().Name == "NHoverTipSet" &&
                    c.IsVisibleInTree() && Field(c, "_owner")?.GetType().Name == "NPotionHolder");
                await Check("portrait-map", MapShareFits(tree, map, out string share) && map.IsVisibleInTree() && TimerOnTop(bar, timer) &&
                    stayed && aligned && !strayTip && !CanvasRectOf(timer).Intersects(CanvasRectOf(bar.GetNode<Control>("%RoomIcon"))),
                    $"{share} map={map.IsVisibleInTree()} timer={timer.IsVisibleInTree()} stayed={stayed} {markerDetail} potionTip={strayTip}");
                await TapFtueConfirmAsync(tree);
                if (!await TapMap()) throw new InvalidOperationException("The map did not close on the same floor.");
                Control slot = Descendants(bar).OfType<Control>().Last(c => c.GetType().Name == "NPotionHolder");
                var (slotTip, slotText) = await TapBarTipAsync(tree, game, slot, slot);
                if (slotTip == null || slotText.Length == 0) throw new InvalidOperationException("The last potion slot did not show its description.");
                await TapAsync(tree, tree.Root.GetVisibleRect().GetCenter());
                await WaitFramesAsync(tree, 15);
                await TogglePortraitMidRunAsync(tree, Sts2, portrait: false);
                await WaitFramesAsync(tree, 70);
                await CheckBelt("landscape-belt");
                if (!await TapMap()) throw new InvalidOperationException("The map did not open on the same floor in landscape.");
                var pill = map.GetNodeOrNull<Button>("LandscapeLegendPill");
                Control drawer = map.GetNode<Control>("%MapLegend");
                Rect2 legendHit = default;
                if (LandscapeSafeArea.Measure(tree.Root).IsDesktopSized)
                {
                    if (!drawer.IsVisibleInTree() || pill is { Visible: true })
                        throw new InvalidOperationException("Expected a permanent map legend.");
                }
                else
                {
                    if (pill == null || !pill.IsVisibleInTree()) throw new InvalidOperationException("Legend missing.");
                    legendHit = TouchRectOf(pill);
                    await TapAsync(tree, CentreOf(pill));
                    await WaitFramesAsync(tree, 35);
                }
                bool uncovered = FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree())
                    .Select(c => CanvasRectOf(PhoneHitArea.Of(c) ?? c)).All(r => !r.Intersects(legendHit) && !r.Intersects(CanvasRectOf(drawer)));
                var mapRooms = (Control)bar.GetNode<Control>("%FloorIcon").GetParent();
                bool clockClear = TimerOnTop(bar, timer) && !CanvasRectOf(timer).Intersects(CanvasRectOf(mapRooms));
                await Check("landscape-legend", MapShareFits(tree, map, out share) && map.IsVisibleInTree() && drawer.IsVisibleInTree() && uncovered &&
                    clockClear && Equals(floor, Prop(run, "CurrentMapCoord")),
                    $"{share} clear={uncovered} pill={legendHit} drawer={CanvasRect(drawer)} timer={CanvasRect(timer)} rooms={CanvasRect(mapRooms)}");
                if (!await TapMap()) throw new InvalidOperationException("The map did not close on the same floor in landscape.");
                await CheckBelt("landscape-return");

                async Task CheckBelt(string step)
                {
                    var slots = Descendants(bar).OfType<Control>().Where(c => c.GetType().Name == "NPotionHolder").ToArray();
                    var rooms = (Control)bar.GetNode<Control>("%FloorIcon").GetParent();
                    Rect2 area = tree.Root.GetVisibleRect();
                    bool fits = slots.Length == count && slots.All(c => area.Encloses(CanvasRectOf(c)) &&
                        !CanvasRectOf(c).Intersects(CanvasRectOf(rooms)) && !CanvasRectOf(c).Intersects(CanvasRectOf(save)));
                    var relics = FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>()
                        .Where(c => c.IsVisibleInTree()).Select(CanvasRectOf).ToArray();
                    bool separated = relics.All(r => slots.All(c => !r.Intersects(CanvasRectOf(c))));
                    int rows = relics.Select(r => Mathf.RoundToInt(r.Position.Y)).Distinct().Count();
                    LandscapeSafeBounds beltSafe = LandscapeSafeArea.Measure(tree.Root);
                    float relicSize = LandscapeLayoutMath.ComputeTopBar(beltSafe, potionCount: 3, hasTimer: false).RelicSize;
                    int columns = Math.Max(1, (int)((beltSafe.Width - 32f) / relicSize));
                    int maxRows = SafeAreaCanvas.IsPortrait ? 2 : Math.Max(2, (relics.Length + columns - 1) / columns);
                    string hand = "";
                    bool handClear = !SafeAreaCanvas.IsPortrait || PortraitHandClear(tree, out hand);
                    await Check(step, fits && separated && rows <= maxRows && handClear && !timer.IsVisibleInTree() &&
                        !map.IsVisibleInTree() && Equals(floor, Prop(run, "CurrentMapCoord")),
                        $"slots={slots.Length} fit={fits} relicRows={rows} separated={separated} timer={timer.IsVisibleInTree()} rooms={CanvasRect(rooms)} {hand}");
                }
            }
            if (blitz && SafeAreaCanvas.ScreenFit == ScreenFit.FullScreen)
            {
                await OpenInRunGraphicsAsync(tree);
                await StepPaginatorAsync(tree, "PhoneScreenFit", 0, null);
                CloseCapstone(Sts2);
            }
            if (custom || blitz)
            {
                if (blitz) await TogglePortraitMidRunAsync(tree, Sts2, portrait: true);
                await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
                await WaitFramesAsync(tree, 180);
                DismissFtues(tree, Sts2);
                Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
                await WaitFramesAsync(tree, 25);
                await EnterEncounterAsync(Sts2, tree, player, "THE_KIN_BOSS", 42UL);
                await FillRelicInventoryAsync(tree, player, 30);
                await TrimHandToAsync(Sts2, player, Enumerable.Repeat("STRIKE_IRONCLAD", 8).ToArray());
                await WaitFramesAsync(tree, 70);
                var bars = GetLivingEnemyNodes(tree).Select(BarAndBadge).ToArray();
                var inventory = FindScreen(tree, "NRelicInventory")!;
                var relics = inventory.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).Select(TouchRectOf).ToArray();
                var intents = Descendants(tree.Root).OfType<Control>().Where(c => c.GetType().Name == "NIntent" && c.IsVisibleInTree())
                    .Select(CanvasRectOf).Where(r => r.HasArea()).ToArray();
                var icons = bar.GetNode<Control>("%Modifiers").GetChildren().OfType<Control>().Select(TouchRectOf).ToArray();
                var rooms = TouchRectOf((Control)bar.GetNode<Control>("%FloorIcon").GetParent());
                bool clear = bars.Length == 3 && Separate(bars) &&
                    intents.Length > 0 && intents.All(r => !relics.Concat(bars).Any(b => r.Intersects(b))) &&
                    icons.All(r => !r.Intersects(rooms) && !r.Intersects(CanvasRectOf(save)) && !relics.Any(b => r.Intersects(b)));
                bool handClear = PortraitHandClear(tree, out string hand);
                await Check("portrait-full-inventory", clear && handClear && HandHolders(tree).Count == 8,
                    $"bars={string.Join(",", bars)} intents={string.Join(",", intents)} rooms={rooms} save={CanvasRect(save)} {hand}");
                await CheckRelicStripAsync(tree, [timer, save], true, Check, perPage: 9);
                await TogglePortraitMidRunAsync(tree, Sts2, portrait: false);
                await WaitFramesAsync(tree, 60);
                var holders = inventory.GetChildren().OfType<Control>()
                    .Where(c => c.GetType().Name == "NRelicInventoryHolder" && c.IsVisibleInTree()).Select(TouchRectOf).ToArray();
                await Check("restored-full-inventory", !SafeAreaCanvas.IsPortrait && holders.Length == 30 &&
                    Separate(holders) && !inventory.GetNode<Button>("PortraitRelicPager").IsVisibleInTree() &&
                    GetLivingEnemyNodes(tree).Count == 3 && HandHolders(tree).Count == 8 && TimerOnTop(bar, timer),
                    $"visible={holders.Length} portrait={SafeAreaCanvas.IsPortrait} timer={CanvasRect(timer)}");
                var endTurn = FindScreen(tree, "NEndTurnButton") ?? throw new InvalidOperationException("Missing End Turn.");
                int round = await TapEndTurnAsync(tree, endTurn, CentreOf(endTurn));
                await Check("full-inventory-next-turn", HandHolders(tree).Count > 0, $"round={round} cards={HandHolders(tree).Count}");
            }
            if (failures.Count > 0) throw new InvalidOperationException(string.Join(", ", failures));

            async Task Inspect(string step, Control target, Control owner, string expected, bool history = false)
            {
                var (tip, text) = await TapBarTipAsync(tree, game, target, owner);
                bool hasHistory = tip != null && Descendants(tip).Any(c => c.GetType().Name == "NMapPointHistoryHoverTip");
                bool clear = true;
                if (tip != null && BlitzMapLayout.TryGetBounds(owner, out Rect2 route))
                {
                    var labels = Descendants(tip).OfType<Control>().Where(c => c is Label or RichTextLabel &&
                        c.IsVisibleInTree() && TextOf(c).Length > 0).Select(CanvasRectOf).ToArray();
                    clear = labels.Length > 0 && labels.All(r => r.Position.Y >= route.End.Y - 1f);
                }
                await Check(step, text.Length > 0 && text.Contains(expected, StringComparison.OrdinalIgnoreCase) &&
                    clear && (!history || hasHistory) && Equals(floor, Prop(run, "CurrentMapCoord")),
                    $"tip={tip != null} length={text.Length} owner={owner.Name} history={hasHistory} clear={clear}");
            }
        }
        finally
        {
            timerSetting.SetValue(prefs, originalTimer);
        }

        async Task Check(string step, bool passed, string detail)
        {
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
        }
    }

    private static bool RoomMarkerAligned(Control map, object current, out string detail)
    {
        Control room = Descendants(map).OfType<Control>().Single(c => c.GetType().BaseType?.Name == "NMapPoint" &&
            Equals(Prop(c, "Point"), current));
        var marker = map.GetNode<Control>("TheMap/MapMarker");
        Rect2 node = CanvasRectOf(room);
        Rect2 arrow = CanvasRectOf(marker);
        detail = $"room={node} marker={arrow}";
        return marker.IsVisibleInTree() && Math.Abs(arrow.GetCenter().X - node.GetCenter().X) <= 4f &&
            Math.Abs(arrow.End.Y - node.Position.Y) < node.Size.Y;
    }

    private static async Task CheckStartingInventoryAsync(SceneTree tree, object player, Control bar, Action<bool> showTimer,
        Func<string, bool, string, Task> check)
    {
        var timer = bar.GetNode<Control>("%TimerContainer");
        var inventory = FindScreen(tree, "NRelicInventory")!;
        var gold = Prop(player, "Gold");
        await Compare("start", 1);
        foreach (string name in new[] { "PenNib", "RegalPillow", "MealTicket", "LetterOpener", "Pantograph" })
        {
            var relic = Call(ModelDbList("AllRelics").Single(m => m.GetType().Name == name), "ToMutable");
            await (Task)CallStatic(GameType("MegaCrit.Sts2.Core.Commands.RelicCmd"), "Obtain", relic, player)!;
        }
        foreach (string name in new[] { "FirePotion", "BlockPotion" })
            Call(player, "AddPotionInternal", Call(ModelDbList("AllPotions").Single(m => m.GetType().Name == name), "ToMutable"), -1, false);
        await Compare("six-relics", 6);

        async Task Compare(string stage, int count)
        {
            foreach (bool portrait in new[] { false, true })
            {
                if (portrait) await TogglePortraitMidRunAsync(tree, Sts2, true);
                foreach (bool timed in new[] { false, true })
                {
                    showTimer(timed);
                    Vector2 resting = tree.Root.GetVisibleRect().Size * new Vector2(0.48f, 0.32f);
                    SendMouseMotion(tree.Root.GetFinalTransform() * resting, Vector2.One, false);
                    await WaitFramesAsync(tree, 85);
                    var holders = inventory.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToArray();
                    var hits = holders.Select(TouchRectOf).ToArray();
                    bool visible = holders.All(c => VisibleRelicIcon(c) != null);
                    var slots = Descendants(bar).OfType<Control>().Where(c => c.GetType().Name == "NPotionHolder" && c.IsVisibleInTree()).ToArray();
                    int filled = slots.Count(c => Prop(c, "HasPotion") is true);
                    var controls = new[] { "%TopBarHp", "%TopBarGold", "%RoomIcon", "%FloorIcon", "%BossIcon", "%Map", "%Deck", "%PauseButton" }
                        .Select(path => bar.GetNode<Control>(path)).Concat(slots).Append(timer).Where(c => c.IsVisibleInTree()).Select(CanvasRectOf);
                    var rects = controls.Concat(hits).Select(r => r.Grow(-0.5f)).ToArray();
                    bool desktopLandscape = !portrait && LandscapeSafeArea.Measure(tree.Root).IsDesktopSized;
                    float target = portrait ? PortraitBands.MinTarget : LandscapeSafeArea.Measure(tree.Root).TouchTarget;
                    bool reachable = hits.All(r => Math.Min(r.Size.X, r.Size.Y) >= target - 1f);
                    Rect2 canvasBounds = tree.Root.GetVisibleRect().Grow(desktopLandscape ? 4f : 0f);
                    bool clear = Separate(rects) && rects.All(r => canvasBounds.Encloses(r)) &&
                        (portrait ? PortraitHandClear(tree, out _) : hits.All(r => InsideSafe(r, LandscapeSafeArea.Measure(tree.Root))));
                    await check($"{stage}-{(portrait ? "portrait" : "landscape")}{(timed ? "-timer" : "")}",
                        SafeAreaCanvas.IsPortrait == portrait && clear && reachable && visible && holders.Length == count && RelicCount(player) == count &&
                        slots.Length == 3 && filled == (count == 1 ? 0 : 2) && Equals(gold, Prop(player, "Gold")) &&
                        EnergyOf(player) == 3 && HandHolders(tree).Count == 5 && (timed ? TimerOnTop(bar, timer) : !timer.IsVisibleInTree()),
                        $"clear={clear} visible={visible} relics={string.Join(",", hits)} potions={filled}/{slots.Length} gold={gold} timer={timer.Visible} hand={HandHolders(tree).Count} energy={EnergyOf(player)}");
                    if (count == 1 && timed)
                    {
                        var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
                        object run = Prop(player, "RunState")!;
                        object current = Prop(run, "CurrentMapPoint")!;
                        for (int pass = 1; pass <= 2; pass++)
                        {
                            await TapAsync(tree, CentreOf(bar.GetNode<Control>("%Map")));
                            await WaitFramesAsync(tree, 75);
                            DismissFtues(tree, Sts2);
                            bool aligned = RoomMarkerAligned(map, current, out string detail);
                            await check($"map-{(portrait ? "portrait" : "landscape")}-{pass}",
                                aligned && Equals(current, Prop(run, "CurrentMapPoint")), detail);
                            await TapAsync(tree, CentreOf(bar.GetNode<Control>("%Map")));
                            await WaitFramesAsync(tree, 45);
                        }
                    }
                    if (count == 6 && timed)
                    {
                        const string type = "NObtainPotionFtue";
                        if (!portrait && FindScreen(tree, type) == null) ShowFtue(type);
                        await WaitFramesAsync(tree, 60);
                        var tutorial = FindScreen(tree, type) ?? throw new InvalidOperationException("Missing potion tutorial.");
                        var arrow = tutorial.GetNode<Control>("Arrow");
                        Vector2 tip = arrow.GetGlobalTransformWithCanvas() * PhoneFtueLayout.ItemArrowTip(arrow);
                        Rect2 belt = CanvasRectOf(bar.GetNode<Control>("%PotionContainer/MarginContainer/PotionHolders"));
                        Rect2 panel = CanvasRectOf(tutorial.GetNode<Control>("FtuePopup"));
                        bool aimed = desktopLandscape
                            ? tip.X >= belt.Position.X && tip.X <= belt.End.X && tip.Y >= belt.End.Y &&
                                tip.Y <= belt.End.Y + belt.Size.Y + 16f && tip.Y < panel.Position.Y
                            : belt.Grow(16f).HasPoint(tip);
                        await check(portrait ? "potion-help-portrait" : "potion-help-landscape",
                            arrow.IsVisibleInTree() && aimed &&
                            canvasBounds.Encloses(panel) && !panel.Intersects(belt), $"belt={belt} tip={tip} popup={panel}");
                        if (portrait)
                        {
                            await TapFtueConfirmAsync(tree);
                            if (FindScreen(tree, type) != null) throw new InvalidOperationException("Potion tutorial did not close.");
                        }
                    }
                }
            }
            await TogglePortraitMidRunAsync(tree, Sts2, false);
            await WaitFramesAsync(tree, 45);
        }
    }

    private static TextureRect? VisibleRelicIcon(Control holder) => Descendants(holder).OfType<TextureRect>().FirstOrDefault(icon =>
        icon.Name == "Icon" && icon.Texture != null && icon.IsVisibleInTree() && icon.Modulate.A > 0.95f);

    private static bool TimerOnTop(Control bar, Control timer)
    {
        Rect2 row = CanvasRectOf(bar.GetNode<Control>("%Deck"));
        Rect2 time = CanvasRectOf(timer);
        return timer.IsVisibleInTree() && time.Position.Y >= row.Position.Y - 1f && time.End.Y <= row.End.Y + 1f;
    }

    private static async Task CheckRelicStripAsync(SceneTree tree, List<Control> controls, bool portrait, Func<string, bool, string, Task> check,
        int perPage = 20)
    {
        var inventory = FindScreen(tree, "NRelicInventory")!;
        Control[] VisibleHolders() => inventory.GetChildren().OfType<Control>()
            .Where(c => c.GetType().Name == "NRelicInventoryHolder" && c.IsVisibleInTree()).ToArray();
        Control[] holders = VisibleHolders();
        var hits = holders.Select(TouchRectOf).ToArray();
        int rows = hits.Select(r => Mathf.RoundToInt(r.Position.Y)).Distinct().Count();
        bool clear = hits.Length == (portrait ? perPage : 30) && rows <= (perPage == 9 ? 1 : 2) &&
            hits.All(r => controls.All(c => !r.Grow(-0.5f).Intersects(TouchRectOf(c)))) &&
            hits.Select((r, i) => hits.Skip(i + 1).All(other => !r.Grow(-0.5f).Intersects(other))).All(ok => ok);
        // The uppercase seed has no descenders. Its line box extends past the last visible pixel.
        var labels = Descendants(tree.Root).OfType<Label>()
            .Where(l => l.IsVisibleInTree() && (l.Name == "ReleaseInfo" || l.Name == "DebugSeed"))
            .Select(l => LabelLine(l, toBaseline: l.Name == "DebugSeed")).ToArray();
        var pictures = holders.Select(VisibleRelicIcon).OfType<TextureRect>().Select(CanvasRectOf).ToArray();
        var overlaps = pictures.Where(r => labels.Any(label => r.Intersects(label))).ToArray();
        bool textClear = pictures.Length == holders.Length && overlaps.Length == 0;
        var inspected = new List<string>();
        async Task Inspect(Control holder)
        {
            string expected = RelicName(holder);
            await TapAsync(tree, CentreOf(holder));
            await WaitFramesAsync(tree, 45);
            Control? inspect = FindScreen(tree, "NInspectRelicScreen");
            object? model = inspect != null && Field(inspect, "_relics") is IEnumerable relics
                ? relics.Cast<object>().ElementAtOrDefault(Convert.ToInt32(Field(inspect, "_index"))) : null;
            inspected.Add($"{expected}={model?.GetType().Name}");
            if (model?.GetType().Name != expected)
                throw new InvalidOperationException($"Expected {expected}, inspected {model?.GetType().Name ?? "nothing"}.");
            var backstop = inspect!.GetNode<Control>("Backstop");
            Rect2 visible = ScreenBounds(tree).Intersection(CanvasRectOf(backstop));
            Control? popup = inspect.GetNodeOrNull<Control>("Popup") ??
                Descendants(inspect).OfType<Control>().FirstOrDefault(c => c.Name == "Popup" && c.IsVisibleInTree());
            Rect2 popupRect = popup != null ? CanvasRectOf(popup).Grow(4f) : default;
            Vector2[] candidates = [
                portrait ? new Vector2(0.5f, 0.08f) : new Vector2(0.15f, 0.3f),
                new Vector2(0.5f, 0.03f),
                new Vector2(0.04f, 0.5f),
                new Vector2(0.96f, 0.5f),
                new Vector2(0.5f, 0.97f),
            ];
            Vector2 dismiss = candidates
                .Select(f => visible.Position + visible.Size * f)
                .FirstOrDefault(pt => !popupRect.HasArea() || !popupRect.HasPoint(pt),
                    visible.Position + visible.Size * candidates[^1]);
            SendTouch(tree, dismiss, pressed: true);
            await WaitFramesAsync(tree, 4);
            Control? hit = tree.Root.GuiGetHoveredControl();
            SendTouch(tree, dismiss, pressed: false);
            await WaitFramesAsync(tree, 45);
            if (hit != backstop || FindScreen(tree, "NInspectRelicScreen") != null)
                throw new InvalidOperationException($"Could not dismiss {expected} at {dismiss}. Tapped {hit?.Name}.");
        }
        foreach (Control holder in holders.Skip(1).Take(2)) await Inspect(holder);
        if (portrait)
        {
            Button pager = inventory.GetNode<Button>("PortraitRelicPager");
            clear &= pager.IsVisibleInTree() && hits.All(r => !r.Intersects(CanvasRectOf(pager)));
            var seen = holders.ToHashSet();
            for (int i = perPage; i < 30; i += perPage)
            {
                await TapAsync(tree, CentreOf(pager));
                await WaitFramesAsync(tree, 20);
                Control[] next = VisibleHolders();
                clear &= next.Length == Math.Min(perPage, 30 - i) && next.All(c => seen.Add(c) &&
                    ScreenBounds(tree).Encloses(TouchRectOf(c)) && !TouchRectOf(c).Intersects(CanvasRectOf(pager)));
                inspected.Add($"next={next.Length}");
                if (next.Length != 0 && i + perPage >= 30) await Inspect(next[^1]);
            }
            await TapAsync(tree, CentreOf(pager));
            await WaitFramesAsync(tree, 20);
            clear &= holders.SequenceEqual(VisibleHolders());
        }
        await check(portrait ? "portrait-relics" : "landscape-relics", clear && textClear,
            $"rows={rows} visible={hits.Length} top={hits.Min(r => r.Position.Y)} bottom={hits.Max(r => r.End.Y)} " +
            $"icons={pictures.Length} labels={string.Join(", ", labels)} overlaps={string.Join(", ", overlaps)} {string.Join(" ", inspected)}");
    }

    private static async Task<(Control? Tip, string Text)> TapBarTipAsync(SceneTree tree, NGame game, Control target, Control owner)
    {
        if (target.IsVisibleInTree()) await TapAsync(tree, CentreOf(target));
        await WaitFramesAsync(tree, 35);
        Control? tip = Descendants(game).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NHoverTipSet" &&
            c.IsVisibleInTree() && Equals(Field(c, "_owner"), owner));
        string text = tip == null ? "" : string.Join(" ", Descendants(tip).OfType<Control>()
            .Where(c => c.IsVisibleInTree()).Select(TextOf).Where(s => s.Length > 0));
        return (tip, text);
    }

    private static bool RouteMatchesRun(Control bar, object run, Control[] points)
    {
        var route = ((IEnumerable)Call(Prop(run, "Map")!, "GetMapPoints")!).Cast<object>();
        if (!route.SequenceEqual(points.Select(p => Prop(p, "Point"))) || bar.GetNode<Control>("%Map").IsVisibleInTree()) return false;
        var current = points.FirstOrDefault(p => Equals(Prop(Prop(p, "Point")!, "coord"), Prop(run, "CurrentMapCoord")));
        var marker = bar.GetNode<Control>("%BlitzMapMarker");
        Rect2[] hits = points.Select(TouchRectOf).ToArray();
        Rect2 screen = bar.GetWindow().GetVisibleRect().Grow(1f);
        float minimum = points.Length <= 8 ? PortraitBands.MinTarget - 1f : 86f;
        if (!SafeAreaCanvas.IsPortrait && LandscapeSafeArea.Measure(bar.GetWindow()) is { IsDesktopSized: true } safe)
        {
            minimum = safe.TouchTarget - 1f;
            var slots = Descendants(bar).OfType<Control>().Where(c => c.GetType().Name == "NPotionHolder" && c.IsVisibleInTree());
            if (slots.Any(slot => hits.Any(hit => hit.Intersects(TouchRectOf(slot))))) return false;
        }
        return current != null && marker.IsVisibleInTree() &&
            Math.Abs(CanvasRectOf(marker).GetCenter().X - CanvasRectOf(current).GetCenter().X) < 2 &&
            Separate(hits.Select(r => r.Grow(-0.5f)).ToArray()) &&
            hits.All(r => screen.Encloses(r) && r.Size.X >= minimum && r.Size.Y >= minimum) &&
            points.All(p => screen.Encloses(CanvasRectOf(p.GetNode<Control>("IconContainer/Icon"))));
    }

    private static Array HudModifiers(bool custom)
    {
        var good = ModelDbList("GoodModifiers");
        var bad = ModelDbList("BadModifiers");
        var choices = custom ? good.Where(m => m.GetType().Name is not ("Draft" or "SealedDeck")).Concat(bad) :
            good.Where(m => m.GetType().Name is "Flight" or "Vintage").Concat(bad.Take(1));
        var selected = new List<object>();
        foreach (var choice in choices)
        {
            if (choice.GetType().Name != "CharacterCards")
            {
                selected.Add(Call(choice, "ToMutable")!);
                continue;
            }
            foreach (var character in ModelDbList("AllCharacters"))
            {
                var cards = Call(choice, "ToMutable")!;
                cards.GetType().GetProperty("CharacterModel")!.SetValue(cards, Prop(character, "Id"));
                selected.Add(cards);
            }
        }
        var modifiers = Array.CreateInstance(GameType("MegaCrit.Sts2.Core.Models.ModifierModel"), selected.Count);
        for (int i = 0; i < selected.Count; i++) modifiers.SetValue(selected[i], i);
        return modifiers;
    }
}
