using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunCombatTouchAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 3m);
        await WaitFramesAsync(tree, 40);
        var steps = new List<string>();
        var enemies = GetLivingEnemyNodes(tree);
        if (enemies.Count < 2) throw new InvalidOperationException("Two enemies are required for touch retargeting.");
        object targeting = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager"), "Instance")!;
        object state = Call(StaticProp(GameType("MegaCrit.Sts2.Core.Combat.CombatManager"), "Instance")!, "DebugOnlyGetState")!;
        int Round() => Convert.ToInt32(Prop(state, "RoundNumber"));
        IEnumerable<Control> Visible(string name) => Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == name && !c.IsQueuedForDeletion() && c.IsVisibleInTree());
        async Task CheckStrike(Control strike, Vector2 start, bool cancel, string aimStep = "combat-touch-back-row")
        {
            var values = IntentReadouts(tree);
            var card = (Control)Prop(strike, "CardNode")!;
            var frame = card.GetNode<Control>("%Frame");
            Transform2D resting = frame.GetGlobalTransformWithCanvas();
            Vector2 restingCenter = resting * (frame.Size * 0.5f);
            Vector2 drawn = restingCenter;
            Vector2? aimedCenter = null;
            float maxSideways = 0f, maxLift = 0f, minLift = 0f, maxScaleChange = 0f, retargetDrift = 0f;
            int samples = 0;
            void Sample()
            {
                Transform2D transform = frame.GetGlobalTransformWithCanvas();
                drawn = transform * (frame.Size * 0.5f);
                float lift = restingCenter.Y - drawn.Y;
                maxSideways = Math.Max(maxSideways, Math.Abs(drawn.X - restingCenter.X));
                maxLift = Math.Max(maxLift, lift);
                minLift = Math.Min(minLift, lift);
                maxScaleChange = Math.Max(maxScaleChange, (transform.Scale / resting.Scale).DistanceTo(Vector2.One));
                if (aimedCenter is { } aim) retargetDrift = Math.Max(retargetDrift, drawn.DistanceTo(aim));
                samples++;
            }
            string Motion() => $"frames={samples} lift={restingCenter.Y - drawn.Y:F1} range={minLift:F1}..{maxLift:F1} " +
                $"sideways={maxSideways:F1} scale-change={maxScaleChange:F3} retarget-drift={retargetDrift:F1}";
            void CheckMotion()
            {
                if (samples == 0 || maxSideways > 4f || minLift < -4f || maxLift > 76f || maxScaleChange > 0.025f || retargetDrift > 3f)
                    throw new InvalidOperationException("The attack moved out of its hand slot. " + Motion());
            }
            async Task CheckAim(string step, Control? enemy, Vector2 finger)
            {
                CheckMotion();
                Node? arrow = Descendants(tree.Root).FirstOrDefault(n => n.GetType().Name == "NTargetingArrow" && n is CanvasItem i && i.IsVisibleInTree());
                bool targetMatches = Prop(targeting, "HoveredNode") as Node == enemy;
                bool onFinger = Field(arrow, "_toPosition") is Vector2 tip && tip.DistanceTo(finger) < 3f;
                Sprite2D? firstSegment = (Field(arrow, "_segments") as Sprite2D[])?.FirstOrDefault(s => s.IsVisibleInTree());
                float originError = firstSegment == null ? float.PositiveInfinity :
                    firstSegment.GetGlobalTransformWithCanvas().Origin.DistanceTo(card.GetGlobalTransformWithCanvas().Origin);
                string detail = $"{Motion()} target={enemy?.Name.ToString() ?? "none"} hovered={targetMatches} arrow-on-finger={onFinger} arrow-origin-error={originError:F1}";
                detail += " " + CheckAimReadouts(tree, values);
                if (enemy != null)
                {
                    var reticle = enemy.GetNode<Control>("%SelectionReticle");
                    var corners = reticle.GetChildren().OfType<TextureRect>().Select(CanvasRectOf).ToArray();
                    if (!reticle.IsVisibleInTree() || reticle.Modulate.A <= 0f || corners.Length != 4 ||
                        corners.Any(c => !ScreenBounds(tree).Grow(-3f).Encloses(c)))
                        throw new InvalidOperationException($"Target corners at {step}: {string.Join(", ", corners)}");
                }
                if (HeldHolder(tree) != strike || !IsTargeting() || restingCenter.Y - drawn.Y < 12f || !targetMatches || !onFinger || originError > 4f)
                    throw new InvalidOperationException("Attack targeting failed. " + detail);
                await TouchStepAsync(tree, step, detail, steps);
            }
            Vector2 first = EnemyCentre(enemies[0]), second = EnemyCentre(enemies[1]);
            int energy = EnergyOf(player), firstHp = CreatureHp(enemies[0]), secondHp = CreatureHp(enemies[1]);
            async Task CheckCancel(Vector2 releaseAt)
            {
                SendTouch(tree, releaseAt, false);
                await WaitFramesAsync(tree, 40);
                CheckReadoutsRestored(values);
                CheckMotion();
                if (drawn.DistanceTo(restingCenter) > 4f || InCardPlay(tree) || !HandHolders(tree).Contains(strike) ||
                    EnergyOf(player) != energy || CreatureHp(enemies[0]) != firstHp || CreatureHp(enemies[1]) != secondHp)
                    throw new InvalidOperationException($"The attack did not return to its slot after release at {releaseAt}. " + Motion());
            }
            RenderingServer.FramePreDraw += Sample;
            try
            {
                SendTouch(tree, start, true);
                await WaitFramesAsync(tree, 3);
                if (cancel)
                {
                    await MoveTouchAsync(tree, start, first);
                    await CheckAim("combat-touch-aim", enemies[0], first);
                    aimedCenter = drawn;
                    Vector2 offTarget = new(80f, Math.Min(first.Y, second.Y) * 0.65f);
                    await MoveTouchAsync(tree, first, offTarget);
                    await CheckAim("combat-touch-off-target", null, offTarget);
                    await MoveTouchAsync(tree, offTarget, second);
                    await CheckAim("combat-touch-retarget", enemies[1], second);
                    aimedCenter = null;
                    await MoveTouchAsync(tree, second, start);
                    await CheckCancel(start);
                    SendTouch(tree, start, true);
                    await WaitFramesAsync(tree, 3);
                    await MoveTouchAsync(tree, start, offTarget);
                    await CheckAim("combat-touch-release-off-target", null, offTarget);
                    await CheckCancel(offTarget);
                    return;
                }
                await MoveTouchAsync(tree, start, second);
                await CheckAim(aimStep, enemies[1], second);
            }
            finally
            {
                RenderingServer.FramePreDraw -= Sample;
            }
            SendTouch(tree, second, false);
            await WaitFramesAsync(tree, 45);
            CheckReadoutsRestored(values);
            if (InCardPlay(tree) || HandHolders(tree).Contains(strike) || EnergyOf(player) != energy - 1 ||
                CreatureHp(enemies[0]) != firstHp || CreatureHp(enemies[1]) >= secondHp)
                throw new InvalidOperationException("Releasing the attack did not play it on the chosen enemy.");
        }

        Control strike = HandHolders(tree).First(h => CardId(h) == "STRIKE_IRONCLAD");
        await CheckStrike(strike, PointOnCard(strike, 0.12f, 0.4f), cancel: true);

        Control endTurn = Visible("NEndTurnButton").Single();
        var energyContainer = Visible("NEnergyCounter").Single().GetParentControl();
        var anchors = Visible("NCreature").Append(endTurn).Append(energyContainer).Select(c =>
        {
            Control root = c == endTurn || c == energyContainer ? c.GetParentControl() : c.GetParentControl().GetParentControl();
            return (Control: c, Root: root, Start: c.GlobalPosition - root.GlobalPosition, Window: c.GlobalPosition);
        }).ToArray();
        var peak = new float[anchors.Length];
        var motion = new float[anchors.Length];
        float Offset(int i) => anchors[i].Start.DistanceTo(anchors[i].Control.GlobalPosition - anchors[i].Root.GlobalPosition);
        void SampleAnchors()
        {
            for (int i = 0; i < anchors.Length; i++)
            {
                peak[i] = Math.Max(peak[i], Offset(i));
                motion[i] = Math.Max(motion[i], anchors[i].Window.DistanceTo(anchors[i].Control.GlobalPosition));
            }
        }
        async Task CheckAnchors(string step, int handSize)
        {
            int cards = HandHolders(tree).Count;
            string detail = string.Join(" ", anchors.Select((a, i) =>
                $"{a.Control.Name} layout={peak[i]:F1} screen={motion[i]:F1} settled={a.Window.DistanceTo(a.Control.GlobalPosition):F1}"));
            await TouchStepAsync(tree, step, $"cards={cards} {detail}", steps);
            if (cards != handSize || peak.Max() > 1f || anchors.Any(a => a.Window.DistanceTo(a.Control.GlobalPosition) > 1f))
                throw new InvalidOperationException($"Hand size {cards} at {step}. {detail}");
            Array.Clear(peak);
            Array.Clear(motion);
        }
        RenderingServer.FramePostDraw += SampleAnchors;
        try
        {
            var five = HandHolders(tree).Select(h => Prop(h, "CardModel")).ToArray();
            await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, ["DEFEND_IRONCLAD", "Hand"]);
            await WaitFramesAsync(tree, 60);
            await CheckAnchors("combat-touch-five-to-six", 6);
            object sixth = HandHolders(tree).Select(h => Prop(h, "CardModel")).Except(five).Single()!;
            var remove = GameType("MegaCrit.Sts2.Core.Commands.CardPileCmd").GetMethods()
                .Single(m => m.Name == "RemoveFromCombat" && m.GetParameters()[0].ParameterType.Name == "CardModel");
            await (Task)remove.Invoke(null, [sixth, false])!;
            await WaitFramesAsync(tree, 60);
            await CheckAnchors("combat-touch-remove-sixth", 5);
            await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, ["DEFEND_IRONCLAD", "Hand"]);
            await WaitFramesAsync(tree, 60);
            await CheckStrike(strike, PointOnCard(strike, 0.15f, 0.2f), cancel: false, aimStep: "combat-touch-six-aim");
            await WaitFramesAsync(tree, 60);
            await CheckAnchors("combat-touch-six-to-five", 5);
        }
        finally { RenderingServer.FramePostDraw -= SampleAnchors; }

        await TrimHandToAsync(Sts2, player, ["DEFEND_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD",
            "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD"]);
        await WaitFramesAsync(tree, 60);
        Control backRow = HandHolders(tree).Single(h => CardId(h) == "STRIKE_IRONCLAD");
        await CheckStrike(backRow, PointOnCard(backRow, 0.75f, 0.12f), cancel: false);

        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD",
            "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 0m);
        await WaitFramesAsync(tree, 60);
        bool HasTip() => Visible("NHoverTipSet").Any(c => Field(c, "_owner") as Control == endTurn);
        int round = Round();
        Vector2 end = CentreOf(endTurn);
        SendTouch(tree, end, true);
        await WaitFramesAsync(tree, 8);
        if (!HasTip()) throw new InvalidOperationException("Pressing End Turn did not show its explanation.");
        await TouchStepAsync(tree, "combat-touch-end-turn", $"round={round} tip={HasTip()}", steps);
        SendTouch(tree, end, false);
        for (int i = 0; i < 600 && (Round() <= round || HandHolders(tree).Count < 5 || Prop(endTurn, "IsEnabled") is not true); i++)
            await WaitFramesAsync(tree, 1);
        await WaitFramesAsync(tree, 40);
        int dealt = HandHolders(tree).Count;
        if (Round() != round + 1 || dealt < 5 || HasTip())
            throw new InvalidOperationException($"After End Turn: round={Round()} expected={round + 1} dealt={dealt} tip={HasTip()}.");
        await TouchStepAsync(tree, "combat-touch-next-hand", $"round={Round()} dealt={dealt} tip={HasTip()}", steps);
        if (!TouchRectOf(endTurn).HasPoint(end)) throw new InvalidOperationException("End Turn moved away from the original press.");
        SendTouch(tree, end, true);
        await WaitFramesAsync(tree, 8);
        if (!HasTip()) throw new InvalidOperationException("A new press on the same spot did not restore the explanation.");
        Vector2 away = end + new Vector2(-300f, -220f);
        await MoveTouchAsync(tree, end, away);
        SendTouch(tree, away, false);
        await WaitFramesAsync(tree, 40);
        if (Round() != round + 1 || HasTip()) throw new InvalidOperationException("Dragging off the button ended the inspected turn.");
        await CheckStatusTipAsync(tree, player, steps);
    }

    private static async Task MoveTouchAsync(SceneTree tree, Vector2 from, Vector2 to)
    {
        for (int i = 1; i <= 10; i++)
        {
            SendTouchDrag(tree, from.Lerp(to, i / 10f), from.Lerp(to, (i - 1) / 10f));
            await WaitFramesAsync(tree, 2);
        }
        await WaitFramesAsync(tree, 10);
    }

    private readonly record struct IntentReadout(RichTextLabel Label, string Text, int Z, bool Relative);

    private static IntentReadout[] IntentReadouts(SceneTree tree) =>
        GetLivingEnemyNodes(tree).SelectMany(Descendants).OfType<RichTextLabel>()
            .Where(l => l.Name == "Value" && l.Owner?.GetType().Name == "NIntent" && l.IsVisibleInTree() && l.GetParsedText().Any(char.IsDigit))
            .Select(l => new IntentReadout(l, l.GetParsedText(), ((Control)l.Owner).ZIndex, ((Control)l.Owner).ZAsRelative)).ToArray();

    private static string CheckAimReadouts(SceneTree tree, IntentReadout[] values)
    {
        var arrow = Descendants(tree.Root).OfType<CanvasItem>().Single(n => n.GetType().Name == "NTargetingArrow" && n.IsVisibleInTree());
        static int DrawOrder(CanvasItem item)
        {
            int z = 0;
            for (CanvasItem? c = item; c != null; c = c.GetParent() as CanvasItem)
            {
                z += c.ZIndex;
                if (!c.ZAsRelative || c.TopLevel) break;
            }
            return z;
        }
        int arrowZ = Descendants(arrow).OfType<CanvasItem>().Where(c => c.IsVisibleInTree()).Prepend(arrow).Max(DrawOrder);
        if (values.Length == 0 || values.Any(v => !v.Label.IsVisibleInTree() || v.Label.GetParsedText() != v.Text ||
            v.Label.GetCanvas() != arrow.GetCanvas() || DrawOrder(v.Label) <= arrowZ))
            throw new InvalidOperationException("The targeting arrow can cover an attack value.");
        foreach (var part in Descendants(tree.Root).OfType<Control>().Where(c =>
            c.IsVisibleInTree() && c.GetType().Name is "NHealthBar" or "NIntent"))
        {
            if (part.GetCanvas() == arrow.GetCanvas() && DrawOrder(part) <= arrowZ)
                throw new InvalidOperationException($"The targeting arrow can cover {part.GetType().Name}.");
        }
        return $"above-arrow={string.Join(",", values.Select(v => v.Text))}";
    }

    private static void CheckReadoutsRestored(IntentReadout[] values)
    {
        if (values.Any(v => GodotObject.IsInstanceValid(v.Label) && v.Label.Owner is Control owner &&
            (owner.ZIndex != v.Z || owner.ZAsRelative != v.Relative)))
            throw new InvalidOperationException("An attack value stayed above the combat scene after release.");
    }

    private static async Task CheckStatusTipAsync(SceneTree tree, object player, List<string> steps)
    {
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        await WaitFramesAsync(tree, 90);
        Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
        await WaitFramesAsync(tree, 25);
        await EnterEncounterAsync(Sts2, tree, player, "VANTOM_BOSS", 42UL);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 60);

        IEnumerable<Control> Visible(string name) => Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == name && !c.IsQueuedForDeletion() && c.IsVisibleInTree());
        Control endTurn = Visible("NEndTurnButton").Single();
        Control power = Visible("NPower").First(c => Prop(c, "Model")?.GetType().Name == "SlipperyPower");
        object state = Call(StaticProp(GameType("MegaCrit.Sts2.Core.Combat.CombatManager"), "Instance")!, "DebugOnlyGetState")!;
        int Round() => Convert.ToInt32(Prop(state, "RoundNumber"));
        int round = Round(), energy = EnergyOf(player);
        var hand = HandHolders(tree).ToArray();
        await TapAsync(tree, CentreOf(power));
        await WaitFramesAsync(tree, 35);
        var description = Visible("NHoverTipSet").SelectMany(Descendants).OfType<RichTextLabel>()
            .First(l => l.IsVisibleInTree() && l.Name == "Description" && l.GetParsedText().Length > 0);
        Control panel = description;
        while (panel.GetParentControl() is { } parent && parent is not FlowContainer)
            panel = parent;
        Rect2 tip = CanvasRectOf(panel), button = TouchRectOf(endTurn);
        Rect2 counter = CanvasRectOf(Visible("NEnergyCounter").Single());
        var bars = Visible("NHealthBar").Select(c => CanvasRectOf(c.GetNode<Control>("%HpBarContainer"))).ToArray();
        await TouchStepAsync(tree, "combat-status-tip", $"tip={tip} button={button} counter={counter} round={round} energy={energy} cards={hand.Length}", steps);
        if (tip.Intersects(button) || tip.Intersects(counter) || bars.Any(bar => tip.Intersects(bar)) ||
            hand.Any(h => tip.Intersects(CanvasRectOf(h.GetNodeOrNull<Control>("%Hitbox") ?? h))))
            throw new InvalidOperationException("A status description covers End Turn, health, energy or the hand.");

        // Force the text over the live button to exercise the touch guard even when the layout has room.
        Vector2 original = panel.Position, point = CanvasRectOf(endTurn).GetCenter();
        bool CoversButton()
        {
            Rect2 bounds = CanvasRectOf(description);
            return bounds.IsFinite() && bounds.HasPoint(point);
        }
        try
        {
            Vector2 target = point;
            target.X = Math.Min(point.X, tree.Root.GetVisibleRect().End.X - tip.Size.X * 0.5f - 12f);
            Transform2D local = panel.GetParentControl().GetGlobalTransformWithCanvas().AffineInverse();
            Vector2 overButton = original + local * target - local * tip.GetCenter();
            panel.Position = overButton;
            await WaitFramesAsync(tree, 6);
            if (!CoversButton()) throw new InvalidOperationException("The test tap missed the description.");
            await TouchStepAsync(tree, "combat-status-over-button", $"point={point} description={CanvasRectOf(description)}", steps);
            panel.Position = original;
            await WaitFramesAsync(tree, 3);
            if (CoversButton()) throw new InvalidOperationException("The button is still covered.");

            // A moving control can first overlap the text between layout and drawing.
            panel.Position = overButton;
            bool pressed = false;
            void PressOnFirstDraw()
            {
                if (pressed || !CoversButton()) return;
                pressed = true;
                SendTouch(tree, point, pressed: true);
            }
            RenderingServer.FramePostDraw += PressOnFirstDraw;
            try { await WaitFramesAsync(tree, 4); }
            finally { RenderingServer.FramePostDraw -= PressOnFirstDraw; }
            if (!pressed) throw new InvalidOperationException("The test did not touch the overlapping text.");
            SendTouch(tree, point, pressed: false);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(panel)) panel.Position = original;
        }
        await WaitFramesAsync(tree, 70);
        if (round != Round() || EnergyOf(player) != energy || !hand.SequenceEqual(HandHolders(tree)) ||
            Prop(endTurn, "IsEnabled") is not true || FindScreen(tree, "NCanPlayCardsFtue") != null)
            throw new InvalidOperationException("Reading a status description changed the turn or hand.");
        if (GodotObject.IsInstanceValid(description) && description.IsVisibleInTree())
            throw new InvalidOperationException("The tap did not dismiss the status description.");
        await TouchStepAsync(tree, "combat-status-dismissed", $"round={Round()} energy={EnergyOf(player)} cards={hand.Length}", steps);
        await TapEndTurnAsync(tree, endTurn, point);
        if (Round() != round + 1 || Visible("NHoverTipSet").Any(c => Field(c, "_owner") as Control == endTurn))
            throw new InvalidOperationException("The next tap failed to end one turn or left the explanation open.");
        await TouchStepAsync(tree, "combat-status-next-hand", $"round={Round()} cards={HandHolders(tree).Count}", steps);

        await CheckMultiHitAimAsync(tree, player, steps);
    }

    private static async Task<int> TapEndTurnAsync(SceneTree tree, Control endTurn, Vector2 point)
    {
        object state = Call(StaticProp(GameType("MegaCrit.Sts2.Core.Combat.CombatManager"), "Instance")!, "DebugOnlyGetState")!;
        int Round() => Convert.ToInt32(Prop(state, "RoundNumber"));
        int round = Round();
        await TapAsync(tree, point);
        await WaitFramesAsync(tree, 40);
        if (FindScreen(tree, "NCanPlayCardsFtue") is { } reminder)
        {
            await TapAsync(tree, CentreOf(reminder.GetNode<Control>("FtuePopup/FtueConfirmButton")));
            await WaitFramesAsync(tree, 60);
            if (Round() == round && Prop(endTurn, "IsEnabled") is true) await TapAsync(tree, point);
        }
        for (int i = 0; i < 600 && (Round() <= round || Prop(endTurn, "IsEnabled") is not true); i++)
            await WaitFramesAsync(tree, 1);
        await WaitFramesAsync(tree, 50);
        if (Round() != round + 1 || Prop(endTurn, "IsEnabled") is not true)
            throw new InvalidOperationException($"End Turn on round {round} did not reach the next playable hand.");
        return Round();
    }

    private static async Task CheckMultiHitAimAsync(SceneTree tree, object player, List<string> steps)
    {
        var values = IntentReadouts(tree);
        var multi = values.Single(v => v.Text.Contains('x') || v.Text.Contains('×'));
        Control strike = HandHolders(tree).First(h => CardId(h) == "STRIKE_IRONCLAD");
        Vector2 start = PointOnCard(strike, 0.12f, 0.4f);
        Vector2 target = CanvasRectOf(multi.Label).GetCenter() + new Vector2(43f, 60f);
        int before = EnergyOf(player);
        SendTouch(tree, start, true);
        await WaitFramesAsync(tree, 3);
        await MoveTouchAsync(tree, start, target);
        await TouchStepAsync(tree, "combat-multi-aim", CheckAimReadouts(tree, values), steps);
        await MoveTouchAsync(tree, target, start);
        SendTouch(tree, start, false);
        await WaitFramesAsync(tree, 40);
        CheckReadoutsRestored(values);
        if (InCardPlay(tree) || !HandHolders(tree).Contains(strike) || EnergyOf(player) != before)
            throw new InvalidOperationException("Cancelling over a multi-hit intent spent the card or energy.");
    }
}
