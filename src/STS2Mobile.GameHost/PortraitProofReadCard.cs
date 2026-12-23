using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static int CoveredHealthBars(SceneTree tree, Rect2 card) =>
        Descendants(tree.Root).OfType<Control>().Where(c => c.GetType().Name == "NHealthBar" && c.IsVisibleInTree())
            .Count(bar => CanvasRectOf(bar.GetNode<Control>("%HpBarContainer")).Intersects(card) ||
                (bar.GetNodeOrNull<Control>("BlockContainer") is { Visible: true } block && CanvasRectOf(block).Intersects(card)));

    /// <summary>
    /// A card raised by a tap in the landscape tucked hand, with five and eight cards: Bash's rules read at 11 points, the
    /// enemies' intents stay uncovered, a tap on its neighbour moves the raise, and a stage tap lowers it with no energy spent.
    /// Then a long press on a card with longer rules opens the inspector.
    /// </summary>
    private static async Task RunReadCardAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        var results = new List<string>();
        async Task Check(string name, bool passed, string detail)
        {
            await TouchStepAsync(tree, name, $"passed={passed} {detail}", results);
            if (!passed) throw new InvalidOperationException($"Read card check failed: {name}, {detail}");
        }

        List<Rect2> Intents() => Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == "NIntent" && c.IsVisibleInTree()).Select(CanvasRectOf).Where(r => r.HasArea()).ToList();
        Rect2 CardRect(Control holder) => CanvasRectOf(holder.GetNodeOrNull<Control>("%Hitbox") ?? holder);
        float RulesPoints(Control holder)
        {
            var rules = ((Control)Prop(holder, "CardNode")!).GetNode<RichTextLabel>("%DescriptionLabel");
            return rules.GetThemeFontSize("normal_font_size") * Math.Abs(rules.GetGlobalTransformWithCanvas().Scale.Y) /
                LandscapeSafeArea.Measure(tree.Root).EffectiveUnitsPerPoint;
        }
        async Task<string> Raise(string step, Control holder, int energy)
        {
            await TapAsync(tree, PointOnCard(holder, 0.3f, 0.2f));
            await WaitFramesAsync(tree, 40);
            Rect2 card = CardRect(holder);
            List<Rect2> intents = Intents();
            int covered = intents.Count(i => card.Intersects(i));
            int coveredBars = CoveredHealthBars(tree, card);
            float points = RulesPoints(holder);
            await Check(step, PhoneTouchCards.RaisedHolder == holder && points >= 11f && intents.Count > 0 && covered == 0 &&
                coveredBars == 0 && EnergyOf(player) == energy,
                $"card={CardName(holder)} rules={points:F1}pt rect=[{card.Position.X:F0},{card.Position.Y:F0} {card.Size.X:F0}x{card.Size.Y:F0}] intents={intents.Count} covered={covered} covered-bars={coveredBars} energy={EnergyOf(player)}");
            return CardName(holder);
        }

        string[][] hands =
        [
            ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"],
            ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "CORRUPTION", "STRIKE_IRONCLAD"],
        ];
        foreach (string[] cards in hands)
        {
            await TrimHandToAsync(Sts2, player, cards);
            await SetPlayerEnergyAsync(Sts2, player, 3m);
            await WaitFramesAsync(tree, 60);
            List<Control> holders = HandHolders(tree);
            int energy = EnergyOf(player);
            int bash = holders.FindIndex(h => CardName(h) == "Bash");
            await Raise($"read-bash-{holders.Count}", holders[bash], energy);
            await Raise($"read-neighbour-{holders.Count}", holders[bash + 1], energy);
            await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.88f, 0.22f));
            await WaitFramesAsync(tree, 40);
            await Check($"read-dismiss-{holders.Count}", PhoneTouchCards.RaisedHolder == null && EnergyOf(player) == energy &&
                HandHolders(tree).Count == holders.Count, $"energy={EnergyOf(player)} hand={HandHolders(tree).Count}");
        }

        Control corruption = HandHolders(tree).First(h => CardName(h) == "Corruption");
        Vector2 at = PointOnCard(corruption, 0.3f, 0.2f);
        SendTouch(tree, at, pressed: true);
        await WaitMsecAsync(tree, 800);
        SendTouch(tree, at, pressed: false);
        await WaitFramesAsync(tree, 40);
        await Check("read-inspect-long", FullInspectOpen(game) && PhoneTouchCards.RaisedHolder == null, $"inspect={FullInspectOpen(game)}");
        GD.Print($"Read card proof results: {string.Join(" | ", results)}");
    }
}
