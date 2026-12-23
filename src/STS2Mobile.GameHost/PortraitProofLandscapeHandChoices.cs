using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Simulator touch proofs for landscape choices and rotating with a card reward selected.
/// </summary>
internal static partial class PortraitProof
{
    private static async Task RunLandscapeHandChoicesAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await WaitFramesAsync(tree, 60);
        var results = new List<string>();
        string cs = ScreensNs + "CardSelection.";
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        IList deck = DeckCards(player);

        // The hand: a tap opens the card large, as in portrait, and leaves nothing held; a tap on the backdrop closes it.
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD"]);
        await WaitFramesAsync(tree, 60);
        List<Control> hand = HandHolders(tree);
        if (hand.Count > 2)
        {
            await TapAsync(tree, PointOnCard(hand[2], 0.5f, 0.25f));
            await WaitFramesAsync(tree, 40);
        }
        await TouchStepAsync(tree, "landscape-hand-tap", $"cards={hand.Count} phone-inspects={PhoneTouchCards.InspectsOpened} card-held={InCardPlay(tree)}", results);
        await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.15f, 0.3f));
        await WaitFramesAsync(tree, 40);
        if (Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NPlayerHand") is { } handNode)
            handNode.GetType().GetMethod("CancelAllCardPlay", AnyInstance, null, Type.EmptyTypes, null)?.Invoke(handNode, null);
        await WaitFramesAsync(tree, 30);

        object chooseScreen = CallStatic(GameType(cs + "NChooseACardSelectionScreen"), "ShowScreen",
            TypedList("MegaCrit.Sts2.Core.Models.CardModel", deck.Cast<object>().Skip(4).Take(3)), true)!;
        Task chooseTask = (Task)Call(chooseScreen, "CardsSelected")!;
        await WaitFramesAsync(tree, 70);
        var screen = (Control)chooseScreen;
        List<Control> cards = RowItems(screen, "CardRow");
        await TouchStepAsync(tree, "landscape-choice-card-open", DescribeChoice(screen, cards, chooseTask), results);
        if (cards.Count > 0)
        {
            string expected = CardName(cards[0]);
            await TapAsync(tree, CentreOf(cards[0]));
            await WaitFramesAsync(tree, 60);
            await TouchStepAsync(tree, "landscape-choice-card-tap", $"expected={expected} {DescribeTask(chooseTask)}", results);
        }
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        var relicScreen = (Control)CallStatic(GameType(ScreensNs + "NChooseARelicSelection"), "ShowScreen",
            TypedList("MegaCrit.Sts2.Core.Models.RelicModel", ModelDbList("AllRelics").Skip(10).Take(3).Select(r => Call(r, "ToMutable")!)))!;
        Task relicTask = (Task)Call(relicScreen, "RelicsSelected")!;
        await WaitFramesAsync(tree, 70);
        List<Control> relics = RowItems(relicScreen, "RelicRow");
        await TouchStepAsync(tree, "landscape-choice-relic-open", DescribeChoice(relicScreen, relics, relicTask), results);
        if (relics.Count > 0)
        {
            string expected = RelicName(relics[0]);
            await TapAsync(tree, CentreOf(relics[0]));
            await WaitFramesAsync(tree, 60);
            await TouchStepAsync(tree, "landscape-choice-relic-tap", $"expected={expected} {DescribeTask(relicTask)}", results);
        }
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        Control? rewards = await WaitForRewardsAsync(tree);
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 40);
        await TouchStepAsync(tree, "landscape-rewards-list", $"guarded={PhoneRewardTapGuard.TrackedForProof()} {DescribeRewardScreens(tree)}", results);
        Control? cardScreen = await OpenCardRewardAsync(tree, rewards);
        await TouchStepAsync(tree, "landscape-card-reward-open", DescribeCardScreen(cardScreen, player), results);
        if (cardScreen != null && RewardCards(cardScreen) is { Count: > 0 } rewardCards)
        {
            int deckBefore = DeckCards(player).Count;
            await TapAsync(tree, CentreOf(rewardCards[0]));
            await WaitFramesAsync(tree, 70);
            await TouchStepAsync(tree, "landscape-card-reward-tap", $"deck={deckBefore}->{DeckCards(player).Count} {DescribeRewardScreens(tree)}", results);
        }
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        player.GetType().GetProperty("Gold")!.SetValue(player, 999);
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        object? merchant = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom"), "Instance");
        if (merchant != null) Call(merchant, "OpenInventory");
        await WaitFramesAsync(tree, 70);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        List<Control> slots = ShopSlots(tree);
        await TouchStepAsync(tree, "landscape-shop-open", DescribeShop(player, slots), results);
        if (slots.FirstOrDefault(s => s.GetType().Name == "NMerchantRelic") is { } relicSlot)
        {
            await TapAsync(tree, CentreOf(relicSlot));
            await WaitFramesAsync(tree, 60);
            await TouchStepAsync(tree, "landscape-shop-relic-tap", DescribeShop(player, slots), results);
        }

        await TouchStepAsync(tree, "landscape-touch-helpers", DescribeTouchHelpers(), results);
        GD.Print("Landscape hand and choices results: " + string.Join("; ", results));
    }

    private static async Task RunSwitchMidChoiceAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await WaitFramesAsync(tree, 60);
        var results = new List<string>();

        // Three card rewards: the fight's own and two more.
        object? room = Prop(Prop(player, "RunState")!, "CurrentRoom");
        if (room != null && room.GetType().Name == "CombatRoom")
        {
            object options = CallStatic(GameType("MegaCrit.Sts2.Core.Runs.CardCreationOptions"), "ForRoom", player, Prop(room, "RoomType"))!;
            Type cardReward = GameType("MegaCrit.Sts2.Core.Rewards.CardReward");
            Call(room, "AddExtraReward", player, NewWithDefaults(cardReward, options, 3, player));
            Call(room, "AddExtraReward", player, NewWithDefaults(cardReward, options, 3, player));
        }
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        Control? rewards = await WaitForRewardsAsync(tree);
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 40);

        Rect2[]? landscapeTargets = null;
        Rect2[]? landscapeArtwork = null;
        static float ButtonDrift(Rect2[] initial, Rect2[] current)
        {
            if (current.Length != initial.Length) return float.PositiveInfinity;
            float drift = 0f;
            for (int i = 0; i < current.Length; i++)
            {
                drift = Math.Max(drift, current[i].Position.DistanceTo(initial[i].Position));
                drift = Math.Max(drift, current[i].End.DistanceTo(initial[i].End));
            }
            return drift;
        }

        async Task TakeReward(string name, bool? rotateToPortrait)
        {
            Control offer = await OpenCardRewardAsync(tree, rewards) ?? throw new InvalidOperationException("No pending card reward.");
            List<Control> cards = RewardCards(offer);
            int deckBefore = DeckCards(player).Count;
            if (FindScreen(tree, "NPowerCardFtue") != null)
            {
                await AuditStepAsync(tree, name + "-power-help", null);
                await TapFtueConfirmAsync(tree);
                if (FindScreen(tree, "NPowerCardFtue") != null || !offer.IsVisibleInTree() || DeckCards(player).Count != deckBefore)
                    throw new InvalidOperationException("The Power tutorial did not return to the pending reward.");
            }
            await TapAsync(tree, CentreOf(cards[0]));
            await WaitFramesAsync(tree, 30);
            async Task CheckPending(string step)
            {
                Control? current = FindScreen(tree, "NCardRewardSelectionScreen");
                bool pending = current == offer && PhoneCardRewardChoice.SelectedIndex(offer) == 0 &&
                    cards.SequenceEqual(RewardCards(offer)) && ChooseButton(offer) is { } choose &&
                    choose.IsVisibleInTree() && Prop(choose, "IsEnabled") is true && DeckCards(player).Count == deckBefore;
                string geometry = "";
                if (pending && !SafeAreaCanvas.IsPortrait)
                {
                    Control row = offer.GetNode<Control>("UI/CardRow");
                    Control outline = cards[0].GetNode<Control>("PhoneSelectedOutline");
                    Rect2 border = CanvasRectOf(outline);
                    bool leftmost = cards.Count > 1 && cards.Skip(1).All(c => CentreOf(c).X > border.GetCenter().X);
                    float nativeWidth = outline.Size.X * cards[0].Scale.X * row.GetGlobalTransformWithCanvas().X.Length() / row.Scale.X;
                    var buttons = offer.GetNode<Control>("UI/RewardAlternatives").GetChildren().OfType<Control>()
                        .Where(c => c.GetType().Name == "NCardRewardAlternativeButton" && c.IsVisibleInTree())
                        .ToArray();
                    Rect2[] targets = buttons.Select(TouchRectOf).ToArray();
                    Rect2[] artwork = buttons.Select(CanvasRectOf).ToArray();
                    var safe = LandscapeSafeArea.Measure(tree.Root);
                    bool sizeOk = safe.IsDesktopSized ? Math.Abs(border.Size.X - nativeWidth) <= 1f : border.Size.X > nativeWidth + 1f;
                    float top = targets.Select(b => b.Position.Y).DefaultIfEmpty().Min();
                    landscapeTargets ??= targets;
                    landscapeArtwork ??= artwork;
                    float drift = Math.Max(ButtonDrift(landscapeTargets, targets), ButtonDrift(landscapeArtwork, artwork));
                    bool clear = targets.Length >= 2 && targets.All(b => InsideSafe(b, safe)) &&
                        top >= border.End.Y + 6f && drift <= 0.1f;
                    geometry = $" leftmost={leftmost} width={border.Size.X:F1}/{nativeWidth:F1} buttons-clear={clear} drift={drift} top={top:F1} border={border.End.Y:F1}";
                    pending = leftmost && sizeOk && clear;
                }
                await TouchStepAsync(tree, step, $"pending={pending}{geometry} {DescribeCardScreen(current, player)}", results);
                if (!pending) throw new InvalidOperationException($"Reward selection or geometry changed at {step}.");
            }
            await CheckPending(name + "-selected");
            if (rotateToPortrait is bool portrait)
            {
                await TogglePortraitMidRunAsync(tree, Sts2, portrait);
                await WaitFramesAsync(tree, 60);
                if (SafeAreaCanvas.IsPortrait != portrait) throw new InvalidOperationException("The game orientation did not change.");
                await CheckPending(name + "-rotated");
                if (!portrait)
                {
                    await TapAsync(tree, CentreOf(cards[0]));
                    await WaitFramesAsync(tree, 35);
                    await CheckPending(name + "-preview");
                    if (!Descendants(game).OfType<Control>().Any(c => c.GetType().Name == "NHoverTipSet" &&
                            c.IsVisibleInTree() && Equals(Field(c, "_owner"), cards[0])))
                        throw new InvalidOperationException("The selected Uppercut's keyword descriptions did not reopen.");
                }
            }
            await TapAsync(tree, CentreOf(ChooseButton(offer)!));
            await WaitFramesAsync(tree, 70);
            int deckAfter = DeckCards(player).Count;
            await TouchStepAsync(tree, name + "-chosen", $"deck={deckBefore}->{deckAfter} {DescribeRewardScreens(tree)}", results);
            if (deckAfter != deckBefore + 1 || FindScreen(tree, "NCardRewardSelectionScreen") != null)
                throw new InvalidOperationException("Choose did not take exactly one card and close its offer.");
        }
        await TakeReward("switch-to-landscape", false);
        await TakeReward("switch-stay-landscape", null);
        await TakeReward("switch-to-portrait", true);
        GD.Print("Switch mid choice results: " + string.Join("; ", results));
    }

    /// <summary>
    /// <c>map-acts</c>: in portrait, the map of act 1 and of act 3 (two bosses at ascension 10) scrolled as far up as it
    /// goes, with where each boss point sits against the band under the top bar and relics, and the top bar's own boss
    /// icons. It starts a run.
    /// </summary>
    private static async Task RunMapActsAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, addThreePotions: true, closeRelicHover: true);
        Call(player, "AddToMaxPotionCount", 5 - (int)Prop(player, "MaxPotionCount")!);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        var results = new List<string>();
        var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        if (!map.IsVisibleInTree()) Call(map, "Open", false);
        await WaitFramesAsync(tree, 60);
        await ScrollMapToTopAsync(tree, map);
        await TouchStepAsync(tree, "map-act1-top", DescribeMapTop(tree, map), results);
        await RunConsoleCmdAsync(Sts2, "ActConsoleCmd", player, ["3"]);
        await WaitFramesAsync(tree, 300);
        DismissFtues(tree, Sts2);
        if (!map.IsVisibleInTree()) Call(map, "Open", false);
        await WaitFramesAsync(tree, 120);
        await TouchStepAsync(tree, "map-act3-opened", DescribeMapTop(tree, map), results);
        await ScrollMapToTopAsync(tree, map);
        await TouchStepAsync(tree, "map-act3-top", DescribeMapTop(tree, map), results);
        // A room entered in act 3: the game sets the top bar's boss icon again on every room.
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 240);
        await TouchStepAsync(tree, "map-act3-room", DescribeMapTop(tree, map), results);
        await CheckBossPair("map-act3-bosses");
        await TogglePortraitMidRunAsync(tree, Sts2, portrait: false);
        if (!map.IsVisibleInTree()) Call(map, "Open", false);
        await WaitFramesAsync(tree, 120);
        await TouchStepAsync(tree, "map-act3-landscape", DescribeMapTop(tree, map), results);
        if (!map.IsVisibleInTree()) throw new InvalidOperationException("Landscape map did not open.");
        var pill = map.GetNodeOrNull<Button>("LandscapeLegendPill") ?? throw new InvalidOperationException("Legend button missing.");
        var belt = FindScreen(tree, "NTopBar")!.GetNode<Control>("%PotionContainer");
        await TapAsync(tree, CentreOf(pill));
        await WaitFramesAsync(tree, 35);
        var legend = map.GetNode<Control>("%MapLegend");
        bool opened = legend.IsVisibleInTree() && !CanvasRectOf(pill).Intersects(CanvasRectOf(belt)) &&
            !CanvasRectOf(legend).Intersects(CanvasRectOf(belt)) && !CanvasRectOf(legend).Intersects(CanvasRectOf(pill));
        await TouchStepAsync(tree, "map-act3-legend", $"pass={opened} button={CanvasRect(pill)} belt={CanvasRect(belt)} drawer={CanvasRect(legend)}", results);
        if (!opened) throw new InvalidOperationException("Legend obscured or closed.");
        await TapAsync(tree, CentreOf(pill));
        await WaitFramesAsync(tree, 30);
        await CheckBossPair("map-act3-bosses-landscape");

        async Task CheckBossPair(string step)
        {
            var boss = FindScreen(tree, "NTopBar")!.GetNode<Control>("%BossIcon");
            object act = Prop(Prop(player, "RunState")!, "Act")!;
            string NameOf(string field) => (string)Call(Prop(Prop(act, field)!, "Title")!, "GetFormattedText")!;
            var (_, text) = await TapBarTipAsync(tree, game, boss, boss);
            bool both = text.Contains(NameOf("BossEncounter"), StringComparison.OrdinalIgnoreCase) &&
                text.Contains(NameOf("SecondBossEncounter"), StringComparison.OrdinalIgnoreCase);
            await TouchStepAsync(tree, step, $"pass={both} length={text.Length} {DescribeMapTop(tree, map)}", results);
            if (!both) throw new InvalidOperationException("Expected both boss names.");
        }
    }

    /// <summary>Asks for more scroll than any limit allows and lets the game's and the portrait layout's limits settle it.</summary>
    private static async Task ScrollMapToTopAsync(SceneTree tree, Control map)
    {
        map.GetType().GetField("_targetDragPos", AnyInstance)?.SetValue(map, new Vector2(0f, 5000f));
        await WaitFramesAsync(tree, 150);
    }

    private static string DescribeMapTop(SceneTree tree, Control map)
    {
        (float bandTop, float bandBottom) = PortraitBetweenLayout.VisibleBand(tree.Root);
        string Boss(string field) => map.GetType().GetField(field, AnyInstance)?.GetValue(map) is Control node && GodotObject.IsInstanceValid(node)
            ? $"{(node.IsVisibleInTree() ? "" : "hidden ")}{CanvasRect(node)} scale={node.Scale.X:F2} size={node.Size.X:F0}x{node.Size.Y:F0}"
            : "none";
        Vector2 mapPos = map.GetNodeOrNull<Control>("TheMap")?.Position ?? new Vector2(float.NaN, float.NaN);
        // The outer edges of the room points on the canvas: equal gaps to both screen edges when the map is centred.
        float left = float.MaxValue, right = float.MinValue;
        foreach (Control point in map.GetNodeOrNull<Control>("TheMap/Points")?.GetChildren().OfType<Control>() ?? [])
        {
            if (point.GetType().Name != "NNormalMapPoint") continue;
            Rect2 rect = point.GetGlobalRect();
            left = Math.Min(left, rect.Position.X);
            right = Math.Max(right, rect.End.X);
        }
        float canvasWidth = tree.Root.GetVisibleRect().Size.X;
        string points = left <= right ? $"left-gap={left:F0} right-gap={canvasWidth - right:F0}" : "none";
        Control? topBar = Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NTopBar" && c.IsVisibleInTree());
        string bar = "none";
        if (topBar != null)
        {
            Control? icon = topBar.GetNodeOrNull<Control>("%BossIcon");
            Control? first = icon?.GetNodeOrNull<Control>("Icon");
            Control? second = first?.GetChildren().OfType<Control>().FirstOrDefault(c => c.Name.ToString() != "Outline" && !PhoneHitArea.IsPadNode(c));
            Control? mapButton = topBar.GetNodeOrNull<Control>("%Map");
            Control? leftBox = topBar.GetNodeOrNull<Control>("LeftAlignedStuff");
            string Shown(Control? c) => c == null ? "none" : $"{(c.IsVisibleInTree() ? "" : "hidden ")}{CanvasRect(c)}";
            bool clear = second == null || !second.IsVisibleInTree() || mapButton == null ||
                (!second.GetGlobalRect().Intersects(mapButton.GetGlobalRect()) && second.GetGlobalRect().End.X <= canvasWidth);
            bar = $"boss-icon={Shown(icon)} first={Shown(first)} second={Shown(second)} map-button={Shown(mapButton)} second-clear-of-map-button={clear} left-row={Shown(leftBox)}";
        }
        return $"map-visible={map.IsVisibleInTree()} mapX={mapPos.X:F1} mapY={mapPos.Y:F0} points[{points}] limits={PortraitBetweenLayout.MapScrollLimits(map, tree.Root)} band={bandTop:F0}..{bandBottom:F0} boss[{Boss("_bossPointNode")}] second[{Boss("_secondBossPointNode")}] top-bar[{bar}]";
    }

    private static async Task<Control?> WaitForRewardsAsync(SceneTree tree)
    {
        Control? rewards = null;
        for (int frame = 0; frame < 900 && rewards == null; frame++)
        {
            await WaitFramesAsync(tree, 1);
            rewards = FindScreen(tree, "NRewardsScreen");
        }
        return rewards;
    }

    /// <summary>Taps the first card reward row of the list and returns the card screen it opens.</summary>
    private static async Task<Control?> OpenCardRewardAsync(SceneTree tree, Control? rewards)
    {
        if (rewards != null && RewardButtons(rewards).FirstOrDefault(b => RewardKind(b) == "CardReward") is { } row)
        {
            await TapAsync(tree, CentreOf(row));
            await WaitFramesAsync(tree, 70);
        }
        return FindScreen(tree, "NCardRewardSelectionScreen");
    }

    private static string DescribeTouchHelpers() =>
        $"phone-inspects={PhoneTouchCards.InspectsOpened} card-reward={PhoneCardRewardChoice.TrackedForProof()} tap-guard={PhoneRewardTapGuard.TrackedForProof()} choice-confirm={PhoneChoiceConfirm.TrackedForProof()}";
}
