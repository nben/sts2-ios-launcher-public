using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task<object> EnterFirstRewardFightAsync(SceneTree tree, Control map, object run)
    {
        Call(map, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);
        object start = Prop(Prop(run, "Map")!, "StartingMapPoint")!;
        object firstRoom = ((IEnumerable)Prop(start, "Children")!).Cast<object>().First();
        // EnterMapCoord alone would leave the map marker on the starting room.
        await (Task)Call(map, "TravelToMapCoord", Prop(firstRoom, "coord"))!;
        await WaitFramesAsync(tree, 120);
        object room = Prop(run, "CurrentRoom")!;
        if (room.GetType().Name != "CombatRoom" || Convert.ToInt32(Prop(run, "ActFloor")) < 1)
            throw new InvalidOperationException("The first map room must be a fight on a visited floor.");
        return room;
    }

    private static async Task<(bool Passed, string Detail)> CheckLandscapeMapLegendAsync(SceneTree tree, Control map, object run)
    {
        Control legend = map.GetNode<Control>("%MapLegend");
        Button? pill = map.GetNodeOrNull<Button>("LandscapeLegendPill");
        Rect2 canvas = tree.Root.GetVisibleRect();
        bool startsCollapsed = !legend.IsVisibleInTree() && pill != null && pill.IsVisibleInTree() &&
            canvas.Encloses(CanvasRectOf(pill));
        if (pill != null && !legend.IsVisibleInTree())
        {
            await TapAsync(tree, CentreOf(pill));
            await WaitFramesAsync(tree, 25);
        }

        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        Control[] rows = legend.GetNode<Control>("LegendItems").GetChildren().OfType<Control>()
            .Where(row => row.GetType().Name == "NMapLegendItem").ToArray();
        bool rowsFit = legend.IsVisibleInTree() && rows.Length > 0 && rows.All(row => row.GetNodeOrNull<Label>("MegaLabel") is { } label &&
            row.IsVisibleInTree() && label.IsVisibleInTree() && label.Text.Length > 0 &&
            canvas.Encloses(CanvasRectOf(row)) && canvas.Encloses(CanvasRectOf(label)) &&
            (safe.IsDesktopSized || CanvasRectOf(row).Size.Y >= 1.15f * row.Size.Y));

        Control[] points = map.GetNode<Control>("TheMap/Points").GetChildren().OfType<Control>()
            .Where(point => point.GetType().Name == "NNormalMapPoint").ToArray();
        float expectedPointScale = safe.IsDesktopSized ? 1.0f : LandscapeLayoutMath.MapPointScaleFor(safe);
        bool pointsEnlarged = points.Length > 0 && points.All(p => p.Scale.X >= expectedPointScale - 0.02f);
        object current = Prop(run, "CurrentMapPoint")!;
        var route = ((IEnumerable)Prop(current, "Children")!).Cast<object>().Append(current).ToArray();
        Rect2 panel = CanvasRectOf(legend);
        var save = FindScreen(tree, "NTopBar")!.GetNodeOrNull<Control>("SaveIndicator");
        bool saveClear = save == null || pill != null && !panel.Intersects(CanvasRectOf(save)) &&
            !CanvasRectOf(PhoneHitArea.Of(pill) ?? pill).Intersects(CanvasRectOf(save));
        bool routeClear = route.Length > 1 && route.All(model => points.Any(point => Equals(Prop(point, "Point"), model) &&
            point.IsVisibleInTree() && canvas.Encloses(CanvasRectOf(point)) && !panel.Intersects(CanvasRectOf(point))));

        Control merchant = legend.GetNode<Control>("LegendItems/MerchantLegendItem");
        var shopIcons = points.Where(point => Prop(Prop(point, "Point")!, "PointType")?.ToString() == "Shop")
            .Select(point => point.GetNode<Control>("%Icon")).ToDictionary(icon => icon, icon => icon.Scale.X);
        Vector2 at = CanvasRectOf(merchant).GetCenter();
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
        await WaitFramesAsync(tree, 4);
        bool sameFloor = Equals(current, Prop(run, "CurrentMapPoint"));
        return (startsCollapsed && rowsFit && saveClear && pointsEnlarged && routeClear && highlighted && sameFloor,
            $"collapsed={startsCollapsed} rows={rows.Length} fit={rowsFit} save-clear={saveClear} nodes={pointsEnlarged} route-clear={routeClear} shop-icons={shopIcons.Count} highlighted={highlighted} same-floor={sameFloor}");
    }

    private static async Task RunRewardInspectionAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, addThreePotions: true, closeRelicHover: true);
        var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        object run = Prop(player, "RunState")!;
        object room = await EnterFirstRewardFightAsync(tree, map, run);
        for (int i = 0; i < 8; i++)
            Call(room, "AddExtraReward", player, NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.PotionReward"), player));
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        await WaitFramesAsync(tree, 180);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 60);

        var results = new List<string>();
        Control rewards = FindScreen(tree, "NRewardsScreen") ?? throw new InvalidOperationException("The loot screen did not open.");
        Control list = rewards.GetNode<Control>("%RewardsContainer");
        Rect2 mask = CanvasRectOf(rewards.GetNode<Control>("%RewardContainerMask"));
        Control topBar = FindScreen(tree, "NTopBar")!;
        List<Control> slots = Descendants(topBar).OfType<Control>().Where(c => c.GetType().Name == "NPotionHolder" && c.IsVisibleInTree()).ToList();
        object?[] Belt() => slots.Select(c => Prop(c, "Potion")).ToArray();
        object?[] Rows() => RewardButtons(rewards).Select(c => Prop(c, "Reward")).ToArray();
        bool Tips(Control owner) => Descendants(game).OfType<Control>().Any(c => c.GetType().Name == "NHoverTipSet" &&
            c.IsVisibleInTree() && Equals(Field(c, "_owner"), owner) && Descendants(c).OfType<RichTextLabel>()
                .Any(l => l.Name == "Description" && l.IsVisibleInTree() && l.GetParsedText().Length > 0));
        async Task Tap(Control control)
        {
            await TapAsync(tree, CentreOf(control));
            await WaitFramesAsync(tree, 45);
        }
        var failures = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
            if (!passed) failures.Add(step);
        }

        object?[] belt = Belt();
        object?[] rows = Rows();
        bool full = belt.Length == Convert.ToInt32(Prop(player, "MaxPotionCount")) && belt.All(p => p != null);
        float initialY = list.Position.Y;
        Control offered = RewardButtons(rewards).First(c => RewardKind(c) == "PotionReward" && mask.HasPoint(CentreOf(c)));
        await Tap(offered);
        await Check("inspect-offered-potion", full && Tips(offered) && belt.SequenceEqual(Belt()) && rows.SequenceEqual(Rows()),
            $"full={full} tips={Tips(offered)} rows={rows.Length}");
        await Tap(slots[0]);
        Control? popup = FindScreen(tree, "NPotionPopup");
        bool ownedTips = popup?.GetNodeOrNull<Control>("%HoverTipBounds") is { } bounds && Tips(bounds);
        await Check("inspect-owned-potion", ownedTips, $"tips={ownedTips}");
        Control gold = RewardButtons(rewards).First(c => RewardKind(c) == "GoldReward");
        int goldBefore = Convert.ToInt32(Prop(player, "Gold"));
        if (!mask.HasPoint(CentreOf(gold)) || popup != null && CanvasRectOf(popup).HasPoint(CentreOf(gold)))
            throw new InvalidOperationException("The gold row must be visible outside the potion popup.");
        await Tap(gold);
        await Check("inspect-potion-back", FindScreen(tree, "NPotionPopup") == null && rows.SequenceEqual(Rows()) && belt.SequenceEqual(Belt()) &&
            Convert.ToInt32(Prop(player, "Gold")) == goldBefore, $"gold={goldBefore}->{Prop(player, "Gold")} rows={Rows().Length}");
        Control scrollbar = rewards.GetNode<Control>("%Scrollbar");
        Vector2 OnTrack(float fraction) => scrollbar.GetGlobalTransformWithCanvas() * (scrollbar.Size * new Vector2(0.5f, fraction));
        await DragAsync(tree, OnTrack(0.04f), OnTrack(0.55f), 14);
        await WaitFramesAsync(tree, 50);
        float scrollY = list.Position.Y;
        await Tap(topBar.GetNode<Control>("%Map"));
        bool mapOpen = map.IsVisibleInTree();
        (bool Passed, string Detail) legend = !portrait && mapOpen
            ? await CheckLandscapeMapLegendAsync(tree, map, run) : (true, "");
        await Check("inspect-reward-map", mapOpen && legend.Passed, $"map={mapOpen} {legend.Detail}");
        if (portrait && mapOpen && slots.Count > 0)
        {
            await Tap(slots[^1]);
            Control? mapPopup = FindScreen(tree, "NPotionPopup");
            Button? pill = PortraitBetweenLayout.LegendPill(map);
            Rect2 pillRect = pill != null && pill.IsVisibleInTree() ? CanvasRectOf(pill) : default;
            Rect2 popupRect = mapPopup != null && mapPopup.IsVisibleInTree() ? CanvasRectOf(mapPopup) : default;
            Control? mapTipBounds = mapPopup?.GetNodeOrNull<Control>("%HoverTipBounds");
            Rect2[] potionTips = mapTipBounds == null ? [] : Descendants(game).OfType<Control>()
                .Where(c => c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree() && Equals(Field(c, "_owner"), mapTipBounds))
                .SelectMany(set => set.GetChildren().OfType<Control>())
                .SelectMany(column => column.GetChildren().OfType<Control>()).Where(t => t.IsVisibleInTree())
                .Select(CanvasRectOf).Where(r => r.HasArea()).ToArray();
            bool clearOfLegend = pillRect.HasArea() && popupRect.HasArea() && potionTips.Length > 0 &&
                !popupRect.Intersects(pillRect) &&
                potionTips.All(t => !t.Intersects(pillRect) && !t.Intersects(popupRect));
            await Check("inspect-map-potion-legend", clearOfLegend,
                $"pill={pillRect} popup={popupRect} tips=[{string.Join(", ", potionTips)}]");
            await TapAsync(tree, new Vector2(tree.Root.GetVisibleRect().Size.X * 0.5f, tree.Root.GetVisibleRect().Size.Y * 0.8f));
            await WaitFramesAsync(tree, 30);
        }
        Control back = map.GetNode<Control>("Back");
        if (!Equals(Prop(back, "IsEnabled"), true) || !back.IsVisibleInTree())
            throw new InvalidOperationException($"Map Back is unavailable at floor {Prop(run, "ActFloor")}.");
        await Tap(back);
        bool sameList = FindScreen(tree, "NRewardsScreen") == rewards && rows.SequenceEqual(Rows()) && belt.SequenceEqual(Belt());
        await Check("inspect-map-back", !map.IsVisibleInTree() && sameList && Math.Abs(initialY - scrollY) > 1 &&
            Math.Abs(list.Position.Y - scrollY) < 1, $"same={sameList} initial={initialY:F1} before={scrollY:F1} after={list.Position.Y:F1}");

        Control cardRow = RewardButtons(rewards).First(c => RewardKind(c) == "CardReward");
        if (!mask.HasPoint(CentreOf(cardRow)))
        {
            float end = CentreOf(cardRow).Y > mask.End.Y ? 0.99f : 0.01f;
            await DragAsync(tree, OnTrack(0.55f), OnTrack(end), 14);
            await WaitFramesAsync(tree, 50);
        }
        await Tap(cardRow);
        Control screen = FindScreen(tree, "NCardRewardSelectionScreen") ??
            throw new InvalidOperationException($"The tapped card reward did not open: row={CanvasRect(cardRow)} mask={mask} map={map.IsVisibleInTree()}.");
        List<Control> cards = RewardCards(screen);
        int deckSize = DeckCards(player).Count;
        await Tap(cards[1]);
        int selected = PhoneCardRewardChoice.SelectedIndex(screen);
        await Tap(topBar.GetNode<Control>("%Deck"));
        Control deck = FindScreen(tree, "NDeckViewScreen") ?? throw new InvalidOperationException("The deck did not open over the offer.");
        await TouchStepAsync(tree, "inspect-reward-deck", $"deck={deckSize}", results);
        await Tap(Descendants(deck).OfType<Control>().First(c => c.GetType().Name == "NBackButton" && c.IsVisibleInTree()));
        bool sameCards = FindScreen(tree, "NCardRewardSelectionScreen") == screen && cards.SequenceEqual(RewardCards(screen));
        await Check("inspect-deck-back", sameCards && selected == 1 && PhoneCardRewardChoice.SelectedIndex(screen) == selected &&
            deckSize == DeckCards(player).Count && belt.SequenceEqual(Belt()), $"same={sameCards} {DescribeCardScreen(screen, player)}");
        Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
        await RunConsoleCmdAsync(Sts2, "AncientConsoleCmd", player, ["OROBAS", "TOUCH_OF_OROBAS"]);
        await WaitFramesAsync(tree, 150);
        DismissFtues(tree, Sts2);
        for (int i = 0; i < 8 && OptionButtons(tree).Count == 0; i++)
        {
            await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.5f, 0.44f));
            await WaitFramesAsync(tree, 60);
        }
        var options = OptionButtons(tree);
        bool replacement = options.Any(o => OptionRelicName(o) == "TouchOfOrobas");
        Control starter = Descendants(tree.Root).OfType<Control>().First(c => c.GetType().Name == "NRelicInventoryHolder" &&
            c.IsVisibleInTree() && RelicName(c) == "BurningBlood");
        await Tap(starter);
        Control? inspect = FindScreen(tree, "NInspectRelicScreen");
        object? inspected = inspect != null && Field(inspect, "_relics") is IEnumerable relics
            ? relics.Cast<object>().ElementAtOrDefault(Convert.ToInt32(Field(inspect, "_index"))) : null;
        await Check("inspect-owned-relic", replacement && inspected?.GetType().Name == "BurningBlood",
            $"replacement={replacement} inspected={inspected?.GetType().Name}");
        await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.15f, 0.30f));
        await WaitFramesAsync(tree, 45);
        await Check("inspect-relic-back", FindScreen(tree, "NInspectRelicScreen") == null && options.SequenceEqual(OptionButtons(tree)) &&
            RelicName(starter) == "BurningBlood", $"options={string.Join(",", OptionButtons(tree).Select(OptionRelicName))}");
        GD.Print("Reward inspection results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Reward inspection failed: " + string.Join(", ", failures));
    }
}
