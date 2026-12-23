using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// <c>touch-suite</c> (portrait) and <c>touch-suite-landscape</c>: a fight played with touch events, not mouse events. Each gesture goes through
/// <c>Input.ParseInputEvent</c> as <c>InputEventScreenTouch</c> and <c>InputEventScreenDrag</c>, which the engine turns into
/// mouse events the way it does for a finger on the phone (no hover before the press, the pointer jumps to the touch). Steps:
/// the hand at the edges, a tap and a long press that open the card large, a tap on its neighbour, a drag on the large card that
/// plays nothing, a short drag and an aim released off every target that put the card back, an unplayable Wound tapped and
/// dragged, a drag from the visible strip of each card onto every enemy, two identical Strikes played one after the other, the
/// same from a crowded hand (two rows in portrait), and hover tips at the edges.
/// Each step logs <c>result=</c> with what the game did, then the usual audit text, and waits for the host's screenshot.
/// </summary>
internal static partial class PortraitProof
{
    private const string HandHolderType = "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder";

    private static async Task RunTouchSuiteAsync(SceneTree tree, NGame game, bool landscape)
    {
        ClearNextStepFile();
        if (landscape) await EnsureLandscapeAsync(tree, game);
        else await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "STRIKE_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 60);
        var results = new List<string>();
        Vector2 backdrop = Spot(tree, new Vector2(540f, 420f), new Vector2(0.88f, 0.22f));
        Vector2 offTarget = Spot(tree, new Vector2(540f, 520f), new Vector2(0.5f, 0.3f));
        Vector2 playZone = Spot(tree, new Vector2(540f, 1000f), new Vector2(0.5f, 0.4f));
        Vector2 aboveCards = Spot(tree, new Vector2(540f, 300f), new Vector2(0.5f, 0.2f));
        string State() => $"energy={EnergyOf(player)} hand={HandHolders(tree).Count} cardplay={InCardPlay(tree)} inspects={PhoneTouchCards.InspectsOpened}";

        await TouchStepAsync(tree, "touch-hand", "five cards", results);
        LogHandGeometry(tree, "five");

        // A tap on the leftmost card's visible strip raises it upright in place in the hand without opening the full inspect screen;
        // a tap outside lowers it without spending energy or playing the card.
        Control first = HandHolders(tree)[0];
        int energyStart = EnergyOf(player), handStart = HandHolders(tree).Count;
        await TapAsync(tree, PointOnCard(first, 0.12f, 0.4f));
        await WaitFramesAsync(tree, 30);
        bool tapRaised = PhoneTouchCards.RaisedHolder == first;
        bool fullBlocked = FullInspectOpen(game);
        await TouchStepAsync(tree, "touch-tap", $"raised={(tapRaised ? "open" : "closed")} full={(fullBlocked ? "open" : "closed")} {State()}", results);
        if (!tapRaised || fullBlocked || EnergyOf(player) != energyStart || HandHolders(tree).Count != handStart)
            throw new InvalidOperationException($"Expected in-hand card raise on Strike tap with no full inspect; raised={tapRaised} full={fullBlocked} {State()}.");
        await TapAsync(tree, backdrop);
        await WaitFramesAsync(tree, 30);
        if (PhoneTouchCards.RaisedHolder != null || EnergyOf(player) != energyStart || HandHolders(tree).Count != handStart)
            throw new InvalidOperationException($"Backdrop tap did not safely lower Strike; raised={PhoneTouchCards.RaisedHolder != null} {State()}.");
        results.Add($"tap-close raised={(PhoneTouchCards.RaisedHolder != null ? "open" : "closed")}");

        // Tapping directly on End Turn while a hand card is raised lowers the card and consumes the tap without ending the turn.
        Control? endTurn = Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NEndTurnButton" && c.IsVisibleInTree());
        if (endTurn != null)
        {
            await TapAsync(tree, PointOnCard(HandHolders(tree)[0], 0.12f, 0.4f));
            await WaitFramesAsync(tree, 25);
            if (PhoneTouchCards.RaisedHolder != HandHolders(tree)[0])
                throw new InvalidOperationException($"Expected Strike to raise before outside-button dismiss test; {State()}.");
            await TapAsync(tree, CentreOf(endTurn));
            await WaitFramesAsync(tree, 35);
            bool endTurnStillEnabled = Prop(endTurn, "IsEnabled") is true;
            bool consumed = PhoneTouchCards.RaisedHolder == null && endTurnStillEnabled &&
                EnergyOf(player) == energyStart && HandHolders(tree).Count == handStart;
            await TouchStepAsync(tree, "touch-outside-consume", $"consumed={consumed} endTurnEnabled={endTurnStillEnabled} raised={(PhoneTouchCards.RaisedHolder != null ? "open" : "closed")} {State()}", results);
            if (!consumed)
                throw new InvalidOperationException($"Outside tap over End Turn passed through or failed to lower card; endTurnEnabled={endTurnStillEnabled} raised={PhoneTouchCards.RaisedHolder != null} {State()}.");
        }

        // Tapping one card then its neighbour (Bash) moves the in-hand raise to it with the game's keyword tips, and tapping
        // the raised card again lowers it without spending anything.
        await TapAsync(tree, PointOnCard(HandHolders(tree)[0], 0.12f, 0.4f));
        await WaitFramesAsync(tree, 20);
        Control neighbour = HandHolders(tree)[1];
        string neighbourId = CardId(neighbour);
        await TapAsync(tree, PointOnCard(neighbour, 0.12f, 0.4f));
        await WaitFramesAsync(tree, 30);
        bool neighbourRaised = PhoneTouchCards.RaisedHolder == neighbour;
        await TouchStepAsync(tree, "touch-tap-neighbour", $"card={neighbourId} raised={(neighbourRaised ? "open" : "closed")} {DescribeTipSets(game)} {State()}", results);
        if (!neighbourRaised || FullInspectOpen(game) || EnergyOf(player) != energyStart || HandHolders(tree).Count != handStart)
            throw new InvalidOperationException($"Expected tap switch to neighbour {neighbourId}; raised={neighbourRaised} full={FullInspectOpen(game)} {State()}.");
        await TapAsync(tree, PointOnCard(neighbour, 0.12f, 0.4f));
        await WaitFramesAsync(tree, 30);
        if (PhoneTouchCards.RaisedHolder != null || EnergyOf(player) != energyStart || HandHolders(tree).Count != handStart)
            throw new InvalidOperationException($"Second tap on raised {neighbourId} did not lower it; raised={PhoneTouchCards.RaisedHolder != null} {State()}.");

        // A long press on the middle card: still down after 0.8 s, opens the game's full inspect screen and returns the card.
        Control middle = HandHolders(tree)[2];
        Vector2 pressAt = PointOnCard(middle, 0.15f, 0.35f);
        SendTouch(tree, pressAt, pressed: true);
        await WaitMsecAsync(tree, 800);
        bool longOpened = FullInspectOpen(game);
        string whileDown = $"inspect={(longOpened ? "open" : "closed")} cardplay={InCardPlay(tree)}";
        SendTouch(tree, pressAt, pressed: false);
        await WaitFramesAsync(tree, 20);
        await TouchStepAsync(tree, "touch-long-press", $"{whileDown} after-release={(FullInspectOpen(game) ? "open" : "closed")} hand={HandHolders(tree).Count} {DescribeTipSets(game)}", results);
        await TapAsync(tree, backdrop);
        await WaitFramesAsync(tree, 40);

        // A short sideways drag that never reaches the play zone: the card goes back to the hand, nothing opens.
        Control second = HandHolders(tree)[1];
        Vector2 start = PointOnCard(second, 0.12f, 0.4f);
        await DragAsync(tree, start, start + new Vector2(90f, -20f), steps: 6);
        await WaitFramesAsync(tree, 30);
        await TouchStepAsync(tree, "touch-short-drag", $"cardplay={InCardPlay(tree)} inspect={(FullInspectOpen(game) ? "open" : "closed")} hand={HandHolders(tree).Count}", results);

        // A drag that is let go above the enemies but off every target: the card goes back too.
        Control third = HandHolders(tree)[0];
        start = PointOnCard(third, 0.12f, 0.4f);
        await DragAsync(tree, start, offTarget, steps: 10);
        await WaitFramesAsync(tree, 30);
        await TouchStepAsync(tree, "touch-drag-off-target", $"cardplay={InCardPlay(tree)} hand={HandHolders(tree).Count}", results);

        // Aiming a Strike: the finger rests on an enemy (the target preview and its intent show), then goes back down to the
        // hand and lets go. Nothing is spent.
        if (GetLivingEnemyNodes(tree) is { Count: > 0 } aimEnemies)
        {
            string beforeAim = State();
            var values = IntentReadouts(tree);
            int hpBeforeAim = CreatureHp(aimEnemies[0]);
            Control strike = HandHolders(tree)[0];
            Vector2 slot = strike.GetGlobalTransformWithCanvas().Origin;
            Vector2 from = PointOnCard(strike, 0.12f, 0.4f);
            Vector2 over = EnemyCentre(aimEnemies[0]);
            SendTouch(tree, from, pressed: true);
            await WaitFramesAsync(tree, 3);
            Vector2 inHand = from + new Vector2(0f, landscape ? -36f : -60f);
            for (int s = 1; s <= 4; s++)
            {
                SendTouchDrag(tree, from.Lerp(inHand, s / 4f), from.Lerp(inHand, (s - 1) / 4f));
                await WaitFramesAsync(tree, 2);
            }
            await WaitFramesAsync(tree, 30);
            string lift = await DrawnLiftAsync(tree, landscape ? inHand : slot, followsFinger: landscape);
            await TouchStepAsync(tree, "touch-lift-attack", $"targeting={IsTargeting()} {lift}", results);
            for (int s = 1; s <= 14; s++)
            {
                SendTouchDrag(tree, inHand.Lerp(over, s / 14f), inHand.Lerp(over, (s - 1) / 14f));
                await WaitFramesAsync(tree, 2);
            }
            await WaitFramesAsync(tree, 20);
            string aim = await DrawnLiftAsync(tree, landscape ? over : slot, followsFinger: false);
            await TouchStepAsync(tree, "touch-aiming", $"card={CardId(strike)} targeting={IsTargeting()} {aim} {State()} {CheckAimReadouts(tree, values)}", results);
            for (int s = 1; s <= 10; s++)
            {
                SendTouchDrag(tree, over.Lerp(from, s / 10f), over.Lerp(from, (s - 1) / 10f));
                await WaitFramesAsync(tree, 2);
            }
            SendTouch(tree, from, pressed: false);
            await WaitFramesAsync(tree, 30);
            CheckReadoutsRestored(values);
            await TouchStepAsync(tree, "touch-aim-cancel", $"before=[{beforeAim}] after=[{State()}] hp={hpBeforeAim}->{CreatureHp(aimEnemies[0])}", results);
        }

        // An unplayable status: a tap raises it in hand without a popup, and a drag into the play zone spends nothing.
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "WOUND", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 45);
        Control wound = HandHolders(tree)[1];
        string woundId = CardId(wound);
        await TapAsync(tree, PointOnCard(wound, 0.12f, 0.4f));
        await WaitFramesAsync(tree, 30);
        bool woundRaised = PhoneTouchCards.RaisedHolder == wound && !FullInspectOpen(game);
        await TouchStepAsync(tree, "touch-tap-status", $"card={woundId} raised={(woundRaised ? "open" : "closed")} {State()}", results);
        if (!woundRaised)
            throw new InvalidOperationException($"Expected in-hand raise on Wound tap; raised={PhoneTouchCards.RaisedHolder != null} full={FullInspectOpen(game)}.");
        await TapAsync(tree, backdrop);
        await WaitFramesAsync(tree, 30);
        string beforeStatus = State();
        await DragAsync(tree, PointOnCard(HandHolders(tree)[1], 0.12f, 0.4f), playZone, steps: 14, holdFrames: 8);
        await WaitFramesAsync(tree, 60);
        await TouchStepAsync(tree, "touch-drag-status", $"card={CardId(HandHolders(tree)[1])} before=[{beforeStatus}] after=[{State()}]", results);

        // A skill follows the finger the whole way, and plays where it is let go.
        if (HandHolders(tree).FindIndex(h => CardId(h) == "DEFEND_IRONCLAD") is int defendIndex and >= 0)
        {
            string beforeSkill = State();
            Vector2 from = PointOnCard(HandHolders(tree)[defendIndex], 0.12f, 0.4f);
            Vector2 low = new(from.X, Spot(tree, new Vector2(0f, 1900f), new Vector2(0f, 0.85f)).Y);
            SendTouch(tree, from, pressed: true);
            await WaitFramesAsync(tree, 3);
            for (int s = 1; s <= 4; s++)
            {
                SendTouchDrag(tree, from.Lerp(low, s / 4f), from.Lerp(low, (s - 1) / 4f));
                await WaitFramesAsync(tree, 2);
            }
            await WaitFramesAsync(tree, 30);
            await TouchStepAsync(tree, "touch-lift-skill", $"at=hand {await DrawnLiftAsync(tree, low)}", results);
            for (int s = 1; s <= 10; s++)
            {
                SendTouchDrag(tree, low.Lerp(playZone, s / 10f), low.Lerp(playZone, (s - 1) / 10f));
                await WaitFramesAsync(tree, 2);
            }
            await WaitFramesAsync(tree, 30);
            string high = await DrawnLiftAsync(tree, playZone);
            SendTouch(tree, playZone, pressed: false);
            await WaitFramesAsync(tree, 60);
            await TouchStepAsync(tree, "touch-lift-skill-play", $"at=play-zone {high} before=[{beforeSkill}] after=[{State()}]", results);
        }

        // A Strike dragged from its visible strip onto each living enemy plays on that enemy.
        int enemyCount = GetLivingEnemyNodes(tree).Count;
        for (int e = 0; e < enemyCount; e++)
        {
            await TrimHandToAsync(Sts2, player, ["DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
            await SetPlayerEnergyAsync(Sts2, player, 9m);
            await WaitFramesAsync(tree, 45);
            int cardIdx = e == 0 ? 1 : 3;
            int energyBefore = EnergyOf(player);
            (string outcome, string motion) = await MeasureCardPlayMotionAsync(tree, cardIdx, () => DragStrikeOntoEnemyAsync(tree, e, cardIndex: cardIdx));
            await TouchStepAsync(tree, $"touch-drag-enemy-{e}", $"{outcome} energy={energyBefore}->{EnergyOf(player)} motion[{motion}]", results);
        }

        // Identical copies: each drag plays the Strike it started on, once, and the next copy plays with one more drag.
        await TrimHandToAsync(Sts2, player, ["DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "STRIKE_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 45);
        for (int copy = 1; copy <= 2; copy++)
        {
            int energyBefore = EnergyOf(player);
            string outcome = await DragStrikeOntoEnemyAsync(tree, 0, cardIndex: 2);
            int strikesLeft = HandHolders(tree).Count(h => CardId(h) == "STRIKE_IRONCLAD");
            await TouchStepAsync(tree, $"touch-drag-copy-{copy}", $"{outcome} energy={energyBefore}->{EnergyOf(player)} strikes-left={strikesLeft}", results);
            await WaitFramesAsync(tree, 30);
        }

        // Five-card non-targeted card play: remaining cards must glide without desktop-target jolts or reversals.
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 45);
        (string defendFive, string defendFiveMotion) = await MeasureCardPlayMotionAsync(tree, 1, () => DragNonTargetedCardAsync(tree, playZone, cardIndex: 1, fy: 0.4f));
        await TouchStepAsync(tree, "touch-drag-defend-five", $"{defendFive} motion[{defendFiveMotion}]", results);

        // Eight cards in two rows: a back-row Strike and a back-row Defend dragged from their top strip.
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD",
            "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 60);
        await TouchStepAsync(tree, "touch-hand-two-rows", "eight cards", results);
        LogHandGeometry(tree, "eight");
        (string backRow, string backRowMotion) = await MeasureCardPlayMotionAsync(tree, 0, () => DragStrikeOntoEnemyAsync(tree, 0, cardIndex: 0, fy: 0.12f));
        await TouchStepAsync(tree, "touch-drag-back-row", $"{backRow} motion[{backRowMotion}]", results);

        await TrimHandToAsync(Sts2, player, ["DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD",
            "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 60);
        (string defendEight, string defendEightMotion) = await MeasureCardPlayMotionAsync(tree, 0, () => DragNonTargetedCardAsync(tree, playZone, cardIndex: 0, fy: 0.12f));
        await TouchStepAsync(tree, "touch-drag-defend-eight", $"{defendEight} motion[{defendEightMotion}]", results);

        // Hover tips at the edges: the leftmost hand card held, then Bash in the middle of a card choice (its Vulnerable tip is wide; a Defend has no tips, and the left slot sits under the screen's peek button in portrait).
        List<Control> heldHand = HandHolders(tree);
        Control left = heldHand[0];
        var restingAt = heldHand.Skip(1).ToDictionary(h => h.GetInstanceId(), h => h.GetGlobalTransformWithCanvas().Origin);
        Vector2 hold = PointOnCard(left, 0.12f, 0.3f);
        SendTouch(tree, hold, pressed: true);
        await WaitFramesAsync(tree, 12);
        float othersMoved = HandHolders(tree).Where(h => restingAt.ContainsKey(h.GetInstanceId()))
            .Select(h => h.GetGlobalTransformWithCanvas().Origin.DistanceTo(restingAt[h.GetInstanceId()])).DefaultIfEmpty(0f).Max();
        await TouchStepAsync(tree, "touch-held-card", $"cardplay={InCardPlay(tree)} others-moved={othersMoved:F1}", results);
        SendTouch(tree, hold, pressed: false);
        await WaitFramesAsync(tree, 30);
        if (FullInspectOpen(game)) { await TapAsync(tree, backdrop); await WaitFramesAsync(tree, 40); }

        IList deck = DeckCards(player);
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        CallStatic(GameType(ScreensNs + "CardSelection.NChooseACardSelectionScreen"), "ShowScreen",
            TypedList("MegaCrit.Sts2.Core.Models.CardModel", deck.Cast<object>()
                .OrderBy(c => c.GetType().Name == "Bash" ? 0 : 1).Take(3).OrderBy(c => c.GetType().Name == "Bash" ? 1 : 0)), true);
        await WaitFramesAsync(tree, 60);
        Control? rewardCard = Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name.EndsWith("CardHolder", StringComparison.Ordinal) && c.GetType().Name != "NHandCardHolder" && c.IsVisibleInTree()
                && c.GetType().GetProperty("CardModel")?.GetValue(c)?.GetType().Name == "Bash")
            .FirstOrDefault();
        string how = "no reward card";
        Vector2 press = Vector2.Zero;
        bool pressed = false;
        if (rewardCard != null)
        {
            // Aim with the canvas transform: the overlay screens sit on their own canvas layer.
            Control hit = rewardCard.GetNodeOrNull<Control>("%Hitbox") ?? rewardCard.GetNodeOrNull<Control>("Hitbox") ?? rewardCard;
            Vector2 centre = hit.GetGlobalTransformWithCanvas() * (hit.Size * 0.5f);
            SendMouseMotion(tree.Root.GetFinalTransform() * centre, Vector2.Zero, leftMask: false);
            await WaitFramesAsync(tree, 40);
            Control? under = tree.Root.GuiGetHoveredControl();
            how = $"hovered {rewardCard.Name} at=({centre.X:F0},{centre.Y:F0}) focused={Field(rewardCard, "_isHovered")} block={TipsBlocked()} tips={TipSetCount(game)}"
                + $" hitbox={hit.GetType().Name} enabled={Field(hit, "_isEnabled")} filter={hit.MouseFilter} under={(under == null ? "none" : under.GetType().Name + ":" + under.GetPath().ToString().Split('/').TakeLast(3).Aggregate((a, b) => a + "/" + b) + " filter=" + under.MouseFilter)}";
            if (TipSetCount(game) == 0)
            {
                // A phone shows the tip while the finger is down on the card: press and hold, then slide off before letting go.
                press = centre;
                SendTouch(tree, press, pressed: true);
                pressed = true;
                await WaitFramesAsync(tree, 40);
                Control? underPress = tree.Root.GuiGetHoveredControl();
                how += $" pressed: focused={Field(rewardCard, "_isHovered")} under={(underPress == null ? "none" : underPress.GetType().Name + ":" + underPress.Name)}";
            }
        }
        await TouchStepAsync(tree, "touch-reward-tip", how + " " + DescribeTipSets(game), results);
        if (pressed)
        {
            for (int i = 1; i <= 8; i++)
            {
                SendTouchDrag(tree, press.Lerp(aboveCards, i / 8f), press.Lerp(aboveCards, (i - 1) / 8f));
                await WaitFramesAsync(tree, 2);
            }
            SendTouch(tree, aboveCards, pressed: false);
            await WaitFramesAsync(tree, 10);
        }
        SendMouseMotion(tree.Root.GetFinalTransform() * aboveCards, Vector2.Zero, leftMask: false);
        if (FullInspectOpen(game))
        {
            await TapAsync(tree, backdrop);
            await WaitFramesAsync(tree, 30);
        }
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        if (landscape) await CheckStatusTipAsync(tree, player, results);
        GD.Print("Touch proof results: " + string.Join("; ", results));
    }

    /// <summary>Portrait Mode off from the main menu, for the proofs that start in landscape.</summary>
    private static async Task EnsureLandscapeAsync(SceneTree tree, NGame game)
    {
        if (!STS2Mobile.Platform.SafeAreaCanvas.IsPortrait) return;
        await OpenGraphicsSettingsAsync(tree, game);
        await StepPaginatorAsync(tree, "PhonePortraitMode", 0, expectPortrait: false);
        PopAll(Prop(game.MainMenu!, "SubmenuStack")!);
        await WaitFramesAsync(tree, 25);
    }

    private static async Task<string> DragStrikeOntoEnemyAsync(SceneTree tree, int enemyIndex, int cardIndex, float fy = 0.4f)
    {
        List<Control> enemies = GetLivingEnemyNodes(tree);
        if (enemyIndex >= enemies.Count) return "no such enemy";
        Control enemy = enemies[enemyIndex];
        Vector2 target = EnemyCentre(enemy);
        int hpBefore = CreatureHp(enemy);
        List<Control> holders = HandHolders(tree);
        int handBefore = holders.Count;
        Control holder = holders[Math.Clamp(cardIndex, 0, holders.Count - 1)];
        string card = CardId(holder);
        Vector2 start = PointOnCard(holder, 0.12f, fy);
        var values = IntentReadouts(tree);
        await DragAsync(tree, start, target, steps: 14, holdFrames: 8);
        await WaitFramesAsync(tree, 70);
        CheckReadoutsRestored(values);
        int hpAfter = CreatureHp(enemy);
        int handAfter = HandHolders(tree).Count;
        bool played = handAfter == handBefore - 1 && hpAfter < hpBefore;
        return $"card={card} from=({start.X:F0},{start.Y:F0}) to=({target.X:F0},{target.Y:F0}) played={played} hp={hpBefore}->{hpAfter} hand={handBefore}->{handAfter} cardplay={InCardPlay(tree)}";
    }

    private static async Task<string> DragNonTargetedCardAsync(SceneTree tree, Vector2 target, int cardIndex, float fy = 0.4f)
    {
        List<Control> holders = HandHolders(tree);
        if (holders.Count == 0) return "no hand";
        int handBefore = holders.Count;
        Control holder = holders[Math.Clamp(cardIndex, 0, holders.Count - 1)];
        string card = CardId(holder);
        Vector2 start = PointOnCard(holder, 0.12f, fy);
        await DragAsync(tree, start, target, steps: 14, holdFrames: 8);
        await WaitFramesAsync(tree, 70);
        int handAfter = HandHolders(tree).Count;
        bool played = handAfter == handBefore - 1;
        return $"card={card} from=({start.X:F0},{start.Y:F0}) to=({target.X:F0},{target.Y:F0}) played={played} hand={handBefore}->{handAfter} cardplay={InCardPlay(tree)}";
    }

    /// <summary>
    /// Samples every rendered frame (<see cref="RenderingServer.FramePreDraw"/>) of the remaining hand cards during and
    /// after a card play, measuring desktop-target leaks, direction reversals, and largest single-frame jumps.
    /// </summary>
    private static async Task<(string Outcome, string Motion)> MeasureCardPlayMotionAsync(
        SceneTree tree,
        int playedCardIndex,
        Func<Task<string>> playAction)
    {
        // In landscape the game's targets are the layout, so only portrait counts frames with a desktop target.
        bool portrait = STS2Mobile.Platform.SafeAreaCanvas.IsPortrait;
        List<Control> initial = HandHolders(tree);
        ulong playedId = initial.Count > 0 ? initial[Math.Clamp(playedCardIndex, 0, initial.Count - 1)].GetInstanceId() : 0UL;
        var prevCanvas = new Dictionary<ulong, Vector2>();
        var prevRot = new Dictionary<ulong, float>();
        var prevDeltaX = new Dictionary<ulong, float>();
        var prevDeltaY = new Dictionary<ulong, float>();
        int revX = 0, revY = 0, deskFrames = 0;
        float maxJump = 0f, maxDownY = 0f, maxRotJump = 0f;

        void OnPreDraw()
        {
            bool sawDesktop = false;
            foreach (Control h in HandHolders(tree))
            {
                ulong id = h.GetInstanceId();
                if (id == playedId) continue;
                Vector2 canvas = h.GetGlobalTransformWithCanvas().Origin;
                if (portrait && Field(h, "_targetPosition") is Vector2 target && target.Y > -200f)
                    sawDesktop = true;
                if (prevCanvas.TryGetValue(id, out Vector2 pc))
                {
                    float dx = canvas.X - pc.X;
                    float dy = canvas.Y - pc.Y;
                    maxJump = Math.Max(maxJump, canvas.DistanceTo(pc));
                    maxDownY = Math.Max(maxDownY, dy);
                    if (prevDeltaX.TryGetValue(id, out float pdx) && Math.Abs(dx) > 1.5f && Math.Abs(pdx) > 1.5f && Math.Sign(dx) != Math.Sign(pdx))
                        revX++;
                    if (prevDeltaY.TryGetValue(id, out float pdy) && Math.Abs(dy) > 1.5f && Math.Abs(pdy) > 1.5f && Math.Sign(dy) != Math.Sign(pdy))
                        revY++;
                    if (Math.Abs(dx) > 1.5f) prevDeltaX[id] = dx;
                    if (Math.Abs(dy) > 1.5f) prevDeltaY[id] = dy;
                }
                if (prevRot.TryGetValue(id, out float pr))
                    maxRotJump = Math.Max(maxRotJump, Math.Abs(h.RotationDegrees - pr));
                prevCanvas[id] = canvas;
                prevRot[id] = h.RotationDegrees;
            }
            if (sawDesktop) deskFrames++;
        }

        RenderingServer.FramePreDraw += OnPreDraw;
        string outcome;
        try
        {
            outcome = await playAction();
            await WaitFramesAsync(tree, 20);
        }
        finally
        {
            RenderingServer.FramePreDraw -= OnPreDraw;
        }

        string motion = $"deskFrames={(portrait ? deskFrames.ToString() : "n/a")} revX={revX} revY={revY} maxDownY={maxDownY:F1} maxJump={maxJump:F1} maxRot={maxRotJump:F1}";
        return (outcome, motion);
    }

    /// <summary>Where each card's hitbox and drawn card are, and the point a drag starts from on each.</summary>
    private static void LogHandGeometry(SceneTree tree, string label)
    {
        List<Control> holders = HandHolders(tree);
        for (int i = 0; i < holders.Count; i++)
        {
            Control h = holders[i];
            Control? hit = h.GetNodeOrNull<Control>("%Hitbox") ?? h.GetNodeOrNull<Control>("Hitbox");
            Control? card = h.GetType().GetProperty("CardNode")?.GetValue(h) as Control;
            string hitText = hit == null ? "none" : $"pos={hit.Position} size={hit.Size} filter={hit.MouseFilter} enabled={hit.GetType().GetProperty("IsEnabled")?.GetValue(hit)} rect={CanvasRect(hit)}";
            string cardText = card == null ? "none" : $"pos={card.Position} size={card.Size} pivot={card.PivotOffset} rect={CanvasRect(card)}";
            Vector2 probe = PointOnCard(h, 0.12f, 0.4f);
            GD.Print($"Touch geometry {label} {i} {CardId(h)} holder={h.Position} rot={h.RotationDegrees:F1} scale={h.Scale.X:F2} z={h.ZIndex} hitbox[{hitText}] card[{cardText}] probe=({probe.X:F0},{probe.Y:F0})");
        }
    }

    private static int TipSetCount(NGame game) =>
        game.GetType().GetProperty("HoverTipsContainer", AnyInstance)?.GetValue(game) is Node container ? container.GetChildCount() : -1;

    private static string TipsBlocked() =>
        GameType("MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet").GetField("shouldBlockHoverTips", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)?.ToString() ?? "?";

    private static string DescribeTipSets(NGame game)
    {
        if (game.GetType().GetProperty("HoverTipsContainer", AnyInstance)?.GetValue(game) is not Node container) return "tips=?";
        var parts = new List<string>();
        foreach (Node set in container.GetChildren())
        {
            if (set is not Control c) continue;
            var cols = c.GetChildren().OfType<Control>().Select(col => $"{col.Name}:{(col.Visible ? "" : "hidden ")}{CanvasRect(col)} x{col.Scale.X:F2} n={col.GetChildCount()}");
            parts.Add($"{c.GetType().Name}{(c.Visible ? "" : "(hidden)")}[{string.Join(" ", cols)}]");
        }
        return $"tips={parts.Count} {string.Join("; ", parts)}";
    }

    private static string CanvasRect(Control c)
    {
        Transform2D x = c.GetGlobalTransformWithCanvas();
        Vector2 a = x * Vector2.Zero, b = x * c.Size;
        return $"({a.X:F0},{a.Y:F0})-({b.X:F0},{b.Y:F0})";
    }

    private static async Task TouchStepAsync(SceneTree tree, string step, string result, List<string> results)
    {
        results.Add($"{step} {result}");
        Vector2I win = DisplayServer.WindowGetSize();
        GD.Print($"Portrait proof step: {step} window={win.X}x{win.Y} portrait={STS2Mobile.Platform.SafeAreaCanvas.IsPortrait} result=[{result}] {PortraitAudit.Describe(tree.Root)}");
        GD.Print($"Portrait small: {step} {PortraitAudit.DescribeSmall(tree.Root)}");
        await WaitForHostStepAckAsync(tree, step);
    }

    private static List<Control> HandHolders(SceneTree tree) =>
        Descendants(tree.Root).OfType<Control>()
            .Where(n => n.GetType().FullName == HandHolderType && n.GetParent()?.Name == "CardHolderContainer" && n.IsVisibleInTree())
            .ToList();

    /// <summary>A point on the card's hitbox, as a fraction of its width and height (0.12 is inside the strip a neighbour leaves visible).</summary>
    private static Vector2 PointOnCard(Control holder, float fx, float fy)
    {
        Control hitbox = holder.GetNodeOrNull<Control>("%Hitbox") ?? holder.GetNodeOrNull<Control>("Hitbox") ?? holder;
        return hitbox.GetGlobalTransformWithCanvas() * new Vector2(hitbox.Size.X * fx, hitbox.Size.Y * fy);
    }

    private static string CardId(Control holder)
    {
        object? model = holder.GetType().GetProperty("CardModel")?.GetValue(holder);
        object? id = model?.GetType().GetProperty("Id")?.GetValue(model);
        return id?.GetType().GetProperty("Entry")?.GetValue(id) as string ?? "?";
    }

    private static async Task<string> DrawnLiftAsync(SceneTree tree, Vector2 origin, bool followsFinger = true)
    {
        Vector2? center = null;
        void OnPreDraw() => center = HeldHolder(tree)?.GetGlobalTransformWithCanvas().Origin;

        RenderingServer.FramePreDraw += OnPreDraw;
        try { await WaitFramesAsync(tree, 2); }
        finally { RenderingServer.FramePreDraw -= OnPreDraw; }

        if (center is not { } drawn)
            throw new InvalidOperationException("The drawn card could not be measured during the drag.");
        if (followsFinger && drawn.DistanceTo(origin) > 2f)
            throw new InvalidOperationException($"Held card at {drawn} is away from the finger at {origin}.");
        return $"lift={origin.Y - drawn.Y:F0} dx={drawn.X - origin.X:F0}";
    }

    private static Control? HeldHolder(SceneTree tree)
    {
        Control? hand = Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NPlayerHand");
        object? play = hand?.GetType().GetField("_currentCardPlay", AnyInstance)?.GetValue(hand);
        return play is GodotObject g && GodotObject.IsInstanceValid(g) && play.GetType().GetProperty("Holder")?.GetValue(play) is Control holder ? holder : null;
    }

    private static Vector2 EnemyCentre(Control enemy)
    {
        Control hitbox = (Control)enemy.GetType().GetProperty("Hitbox")!.GetValue(enemy)!;
        return hitbox.GetGlobalTransformWithCanvas() * (hitbox.Size * 0.5f);
    }

    /// <summary>A canvas point: as given on the portrait canvas, or as a fraction of the landscape canvas.</summary>
    private static Vector2 Spot(SceneTree tree, Vector2 portrait, Vector2 landscapeFraction) =>
        STS2Mobile.Platform.SafeAreaCanvas.IsPortrait ? portrait : tree.Root.GetVisibleRect().Size * landscapeFraction;

    private static int EnergyOf(object player) =>
        Prop(player, "PlayerCombatState") is { } state ? Convert.ToInt32(Prop(state, "Energy") ?? -1) : -1;

    private static bool IsTargeting() =>
        StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager"), "Instance") is { } manager
        && Prop(manager, "IsInSelection") is true;

    private static int CreatureHp(Control creature)
    {
        object? entity = creature.GetType().GetProperty("Entity")?.GetValue(creature);
        return Convert.ToInt32(entity?.GetType().GetProperty("CurrentHp")?.GetValue(entity) ?? -1);
    }

    // Before its first use in a launch the screen reads as visible though nothing is shown, so this is only meaningful after an
    // inspect was opened once (the proofs also count PhoneTouchCards.InspectsOpened).
    private static bool FullInspectOpen(NGame game) => Prop(game, "InspectCardScreen") is CanvasItem screen && screen.Visible;

    private static bool InCardPlay(SceneTree tree)
    {
        Control? hand = Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NPlayerHand");
        return hand != null && (bool)(hand.GetType().GetProperty("InCardPlay")?.GetValue(hand) ?? false);
    }

    private static void SendTouch(SceneTree tree, Vector2 canvasPos, bool pressed)
    {
        Vector2 win = tree.Root.GetFinalTransform() * canvasPos;
        Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Pressed = pressed, Position = win });
    }

    private static void SendTouchDrag(SceneTree tree, Vector2 canvasPos, Vector2 canvasPrev)
    {
        Transform2D toWin = tree.Root.GetFinalTransform();
        Vector2 win = toWin * canvasPos;
        Input.ParseInputEvent(new InputEventScreenDrag { Index = 0, Position = win, Relative = win - toWin * canvasPrev });
    }

    private static async Task TapAsync(SceneTree tree, Vector2 canvasPos)
    {
        SendTouch(tree, canvasPos, pressed: true);
        await WaitFramesAsync(tree, 4);
        SendTouch(tree, canvasPos, pressed: false);
    }

    private static async Task DragAsync(SceneTree tree, Vector2 from, Vector2 to, int steps, int holdFrames = 2)
    {
        SendTouch(tree, from, pressed: true);
        await WaitFramesAsync(tree, 3);
        Vector2 prev = from;
        for (int s = 1; s <= steps; s++)
        {
            Vector2 p = from.Lerp(to, (float)s / steps);
            SendTouchDrag(tree, p, prev);
            prev = p;
            await WaitFramesAsync(tree, 2);
        }
        await WaitFramesAsync(tree, holdFrames);
        SendTouch(tree, to, pressed: false);
    }

    private static async Task WaitMsecAsync(SceneTree tree, ulong msec)
    {
        ulong end = Time.GetTicksMsec() + msec;
        while (Time.GetTicksMsec() < end) await WaitFramesAsync(tree, 1);
    }
}
