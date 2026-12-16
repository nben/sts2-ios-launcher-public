using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunCombatChangeDuringInspectAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await WaitFramesAsync(tree, 40);
        object manager = StaticProp(GameType("MegaCrit.Sts2.Core.Combat.CombatManager"), "Instance")!;
        object state = Call(manager, "DebugOnlyGetState")!;
        int Round() => Convert.ToInt32(Prop(state, "RoundNumber"));
        var results = new List<string>();
        foreach (bool changeTurn in new[] { false, true })
        {
            List<Control> enemies = GetLivingEnemyNodes(tree);
            Vector2 target = EnemyCentre(enemies.First());
            int round = Round();
            Control first = HandHolders(tree)[0];
            Vector2 press = PointOnCard(first, 0.12f, 0.4f);
            SendTouch(tree, press, pressed: true);
            await WaitMsecAsync(tree, 850);
            if (!FullInspectOpen(game) || HeldHolder(tree) != null)
                throw new InvalidOperationException("Long press did not open a read-only card.");
            if (changeTurn)
            {
                CallStatic(GameType("MegaCrit.Sts2.Core.Commands.PlayerCmd"), "EndTurn", player, false, null);
                for (int i = 0; i < 600 && (Round() == round || HandHolders(tree).Count < 5); i++)
                    await WaitFramesAsync(tree, 1);
                if (Round() <= round) throw new InvalidOperationException("Turn did not advance during inspection.");
            }
            else
            {
                await (Task)CallStatic(GameType("MegaCrit.Sts2.Core.Commands.CreatureCmd"), "Kill",
                    Prop(enemies[0], "Entity"), false)!;
                await WaitFramesAsync(tree, 45);
                if (GetLivingEnemyNodes(tree).Count != enemies.Count - 1)
                    throw new InvalidOperationException("Enemy did not leave during inspection.");
            }
            await WaitFramesAsync(tree, 60);
            Control survivor = GetLivingEnemyNodes(tree).Single();
            int hp = CreatureHp(survivor);
            int energy = EnergyOf(player);
            var hand = HandHolders(tree).Select(h => Prop(h, "CardModel")).ToArray();
            SendTouchDrag(tree, target, press);
            await WaitFramesAsync(tree, 3);
            SendTouch(tree, target, pressed: false);
            await WaitFramesAsync(tree, 35);
            if (FullInspectOpen(game))
                await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.15f, 0.3f));
            await WaitFramesAsync(tree, 30);
            if (FullInspectOpen(game) || InCardPlay(tree) || CreatureHp(survivor) != hp || EnergyOf(player) != energy ||
                !hand.SequenceEqual(HandHolders(tree).Select(h => Prop(h, "CardModel"))))
                throw new InvalidOperationException("Releasing the inspection changed the pending turn.");
            await TouchStepAsync(tree, changeTurn ? "inspect-turn-advanced" : "inspect-target-gone",
                $"round={round}->{Round()} hand={hand.Length} energy={energy} survivor-hp={hp}", results);
        }
    }
}
