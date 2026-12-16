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
        async Task Move(Vector2 from, Vector2 to)
        {
            for (int i = 1; i <= 10; i++)
            {
                SendTouchDrag(tree, from.Lerp(to, i / 10f), from.Lerp(to, (i - 1) / 10f));
                await WaitFramesAsync(tree, 2);
            }
            await WaitFramesAsync(tree, 10);
        }
        async Task CheckStrike(Control strike, Vector2 start, bool cancel)
        {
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
                    await Move(start, first);
                    await CheckAim("combat-touch-aim", enemies[0], first);
                    aimedCenter = drawn;
                    Vector2 offTarget = new(80f, Math.Min(first.Y, second.Y) * 0.65f);
                    await Move(first, offTarget);
                    await CheckAim("combat-touch-off-target", null, offTarget);
                    await Move(offTarget, second);
                    await CheckAim("combat-touch-retarget", enemies[1], second);
                    aimedCenter = null;
                    await Move(second, start);
                    await CheckCancel(start);
                    SendTouch(tree, start, true);
                    await WaitFramesAsync(tree, 3);
                    await Move(start, offTarget);
                    await CheckAim("combat-touch-release-off-target", null, offTarget);
                    await CheckCancel(offTarget);
                    return;
                }
                await Move(start, second);
                await CheckAim("combat-touch-back-row", enemies[1], second);
            }
            finally
            {
                RenderingServer.FramePreDraw -= Sample;
            }
            SendTouch(tree, second, false);
            await WaitFramesAsync(tree, 45);
            if (InCardPlay(tree) || HandHolders(tree).Contains(strike) || EnergyOf(player) != energy - 1 ||
                CreatureHp(enemies[0]) != firstHp || CreatureHp(enemies[1]) >= secondHp)
                throw new InvalidOperationException("Releasing the attack did not play it on the chosen enemy.");
        }

        Control strike = HandHolders(tree).First(h => CardId(h) == "STRIKE_IRONCLAD");
        await CheckStrike(strike, PointOnCard(strike, 0.12f, 0.4f), cancel: true);

        await TrimHandToAsync(Sts2, player, ["DEFEND_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD",
            "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD"]);
        await WaitFramesAsync(tree, 60);
        Control backRow = HandHolders(tree).Single(h => CardId(h) == "STRIKE_IRONCLAD");
        await CheckStrike(backRow, PointOnCard(backRow, 0.75f, 0.12f), cancel: false);

        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 0m);
        await WaitFramesAsync(tree, 60);
        Control endTurn = Visible("NEndTurnButton").Single();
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
        SendTouch(tree, end, true);
        await WaitFramesAsync(tree, 8);
        if (!HasTip()) throw new InvalidOperationException("A new press on the same spot did not restore the explanation.");
        Vector2 away = end + new Vector2(-300f, -220f);
        await Move(end, away);
        SendTouch(tree, away, false);
        await WaitFramesAsync(tree, 40);
        if (Round() != round + 1 || HasTip()) throw new InvalidOperationException("Dragging off the button ended the inspected turn.");
    }
}
