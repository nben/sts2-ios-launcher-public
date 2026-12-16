using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunInspectCombatAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, FindCharacterIndex(Sts2, "Necrobinder"),
            fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
        await EnterEncounterAsync(Sts2, tree, player, portrait ? "NIBBITS_NORMAL" : "CHOMPERS_NORMAL", 42UL);
        await SummonOstyAndChannelOrbsAsync(Sts2, player);
        await RunConsoleCmdAsync(Sts2, "ApplyPowerConsoleCmd", player, ["STRENGTH_POWER", "2", "0"]);
        object context = Activator.CreateInstance(GameType("MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext"))!;
        object[] discards = HandHolders(tree).DistinctBy(CardId).Take(2).Select(h => Prop(h, "CardModel")!).ToArray();
        foreach (object card in discards)
            await (Task)CallStatic(GameType("MegaCrit.Sts2.Core.Commands.CardCmd"), "Discard", context, card)!;
        await WaitFramesAsync(tree, 60);

        var results = new List<string>();
        var failures = new List<string>();
        IEnumerable<Control> Visible(string type) => Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == type && c.IsVisibleInTree());
        async Task Check(string step, bool passed, string details)
        {
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, $"passed={passed} {details}", results);
        }
        async Task CheckTips(string step, Vector2 point, Control owner)
        {
            await TapAsync(tree, point);
            await WaitFramesAsync(tree, 30);
            Control? tip = Visible("NHoverTipSet").FirstOrDefault(c => Field(c, "_owner") as Control == owner);
            int descriptions = tip == null ? 0 : Descendants(tip).OfType<RichTextLabel>()
                .Count(label => label.IsVisibleInTree() && label.Name == "Description" && label.GetParsedText().Length > 0);
            bool held = InCardPlay(tree);
            await Check(step, descriptions > 0 && !held, $"owner-match={tip != null} descriptions={descriptions} held={held}");
        }

        List<Control> enemies = GetLivingEnemyNodes(tree);
        if (!portrait)
        {
            Label[] hp = enemies.Select(enemy => Descendants(enemy).OfType<Label>()
                .Single(label => label.Name == "HpLabel" && label.IsVisibleInTree())).ToArray();
            Label allyHp = Visible("NCreature").Except(enemies).SelectMany(Descendants)
                .OfType<Label>().First(label => label.Name == "HpLabel" && label.IsVisibleInTree());
            RichTextLabel value = enemies.SelectMany(Descendants).OfType<RichTextLabel>()
                .First(label => label.Name == "Value" && label.IsVisibleInTree() && label.GetParsedText().Count(char.IsDigit) >= 2);
            Rect2 canvas = tree.Root.GetVisibleRect();
            bool readable = hp.Length == 2 && hp.Select((label, i) => canvas.Encloses(CanvasRectOf(label)) &&
                label.Text.Split('/')[0].Trim() == CreatureHp(enemies[i]).ToString() &&
                label.GetThemeFontSize("font_size") > allyHp.GetThemeFontSize("font_size")).All(ok => ok);
            await Check("inspect-enemy-readouts", readable && canvas.Encloses(CanvasRectOf(value)),
                $"hp={string.Join(", ", hp.Select(label => label.Text))} multi={value.GetParsedText()} enemyFont={hp[0].GetThemeFontSize("font_size")} allyFont={allyHp.GetThemeFontSize("font_size")}");
        }
        for (int i = 0; i < 2; i++)
        {
            Control enemy = enemies[i];
            var hitbox = (Control)Prop(enemy, "Hitbox")!;
            await CheckTips("inspect-intent-" + (i + 1), EnemyCentre(enemy), hitbox);
        }
        Control power = Visible("NPower").First(c => Prop(c, "Model")?.GetType().Name == "StrengthPower");
        Control powerOwner = Visible("NCreature").First(c => Equals(Prop(c, "Entity"), Prop(Prop(power, "Model")!, "Owner")));
        await CheckTips("inspect-status", CentreOf(power), (Control)Prop(powerOwner, "Hitbox")!);
        Control orb = Visible("NOrb").First(c => Prop(c, "Model") != null);
        var bounds = orb.GetNode<Control>("Bounds");
        await CheckTips("inspect-orb", CentreOf(bounds), bounds);
        if (portrait)
        {
            Rect2 canvas = tree.Root.GetVisibleRect();
            Control[] allOrbBounds = Visible("NOrb").Select(o => o.GetNode<Control>("Bounds")).ToArray();
            float minOrbX = allOrbBounds.Min(b => CanvasRectOf(b).Position.X);
            float maxOrbX = allOrbBounds.Max(b => CanvasRectOf(b).End.X);
            await Check("inspect-orbs-on-screen", allOrbBounds.Length >= 3 && minOrbX >= 10f && maxOrbX <= canvas.Size.X - 10f,
                $"orbs={allOrbBounds.Length} x={minOrbX:F1}..{maxOrbX:F1}");
        }
        Control pet = Visible("NCreature").First(c => Prop(Prop(c, "Entity")!, "PetOwner") != null);
        await CheckTips("inspect-ally", EnemyCentre(pet), (Control)Prop(pet, "Hitbox")!);

        var hand = HandHolders(tree).Select(h => h.GetInstanceId()).ToArray();
        int energy = EnergyOf(player);
        foreach (string kind in new[] { "Draw", "Discard" })
        {
            Control button = Visible("N" + kind + "PileButton").Single();
            string count = button.GetNode<Label>("CountContainer/Count").Text;
            await TapAsync(tree, CentreOf(button));
            await WaitFramesAsync(tree, 45);
            Control screen = Visible("NCardPileScreen").Single();
            object pile = Prop(screen, "Pile")!;
            object[] models = ((IEnumerable)Prop(pile, "Cards")!).Cast<object>().ToArray();
            Control grid = screen.GetNode<Control>("CardGrid");
            object[] shown = ((IEnumerable)Prop(grid, "CurrentlyDisplayedCards")!).OfType<object>().ToArray();
            string Entry(object card) => (string)Prop(Prop(card, "Id")!, "Entry")!;
            var sortedDraw = models.OrderBy(c => Convert.ToInt32(Prop(c, "Rarity"))).ThenBy(Entry, StringComparer.Ordinal);
            bool ordered = kind == "Discard" ? shown.SequenceEqual(models) && shown.Length == 2 :
                shown.Select(Entry).SequenceEqual(sortedDraw.Select(Entry));
            bool correctPile = kind == Prop(pile, "Type")?.ToString() && shown.Length > 0 && count == shown.Length.ToString();
            int cols = (int)Prop(grid, "Columns")!;
            bool portraitGridOk = !portrait || cols == 3;
            float titlePts = 0f;
            if (portrait && GridHolders(screen).FirstOrDefault() is { } sampleHolder &&
                Prop(sampleHolder, "CardNode") is Control sampleCard && sampleCard.GetNodeOrNull<Label>("%TitleLabel") is { } sampleTitle)
            {
                titlePts = sampleTitle.GetThemeFontSize("font_size") * sampleTitle.GetGlobalTransformWithCanvas().Y.Length() *
                    375f / tree.Root.GetVisibleRect().Size.X;
                portraitGridOk &= titlePts >= 10.8f;
            }
            await Check("inspect-" + kind.ToLowerInvariant(), correctPile && ordered && portraitGridOk,
                $"pile={Prop(pile, "Type")} count={count} cards={shown.Length} ordered={ordered} cols={cols} titlePt={titlePts:F1}");

            if (portrait && kind == "Draw" && GridHolders(screen).FirstOrDefault() is { } firstCardHolder)
            {
                await TapAsync(tree, CentreOf(firstCardHolder));
                await WaitFramesAsync(tree, 35);
                Control inspect = (Control)Call(game, "GetInspectCardScreen")!;
                await Check("inspect-draw-card-detail", inspect.IsVisibleInTree(), $"inspectVisible={inspect.IsVisibleInTree()}");
                Control backstop = inspect.GetNode<Control>("Backstop");
                Vector2 dismiss = backstop.GetGlobalTransformWithCanvas() * (backstop.Size * new Vector2(0.926f, 0.835f));
                await TapAsync(tree, dismiss);
                await WaitFramesAsync(tree, 35);
            }

            await TapAsync(tree, CentreOf(screen.GetNode<Control>("BackButton")));
            await WaitFramesAsync(tree, 35);
            bool restored = !Visible("NCardPileScreen").Any() && hand.SequenceEqual(HandHolders(tree).Select(h => h.GetInstanceId())) && energy == EnergyOf(player);
            await Check("inspect-back-" + kind.ToLowerInvariant(), restored, $"restored={restored}");
        }

        if (portrait)
        {
            await (Task)typeof(NGame).GetMethod("ReturnToMainMenu")!.Invoke(game, null)!;
            await WaitFramesAsync(tree, 30);
            await DismissEarlyAccessIfPresentAsync(tree);
            object defect = await StartProofRunAsync(tree, game, FindCharacterIndex(Sts2, "Defect"),
                fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
            await EnterEncounterAsync(Sts2, tree, defect, "NIBBITS_NORMAL", 42UL);
            await RunConsoleCmdAsync(Sts2, "BlockConsoleCmd", defect, ["10"]);
            await WaitFramesAsync(tree, 60);

            Rect2 canvas = tree.Root.GetVisibleRect();
            Control[] threeOrbs = Visible("NOrb").Select(o => o.GetNode<Control>("Bounds")).ToArray();
            float minOrb3 = threeOrbs.Length > 0 ? threeOrbs.Min(b => CanvasRectOf(b).Position.X) : -1f;
            float maxOrb3 = threeOrbs.Length > 0 ? threeOrbs.Max(b => CanvasRectOf(b).End.X) : -1f;
            Control? defectCreature = Visible("NCreature").FirstOrDefault(c => Prop(Prop(c, "Entity")!, "IsPlayer") is true);
            Control? blockContainer = defectCreature == null ? null : Descendants(defectCreature).OfType<Control>()
                .FirstOrDefault(c => c.Name == "BlockContainer" && c.IsVisibleInTree());
            Rect2 blockRect = blockContainer != null ? CanvasRectOf(blockContainer) : default;
            await Check("inspect-defect-3-orbs", threeOrbs.Length == 3 && minOrb3 >= 10f && maxOrb3 <= canvas.Size.X - 10f &&
                blockRect.HasArea() && blockRect.Position.X >= 4f,
                $"orbs={threeOrbs.Length} orbX={minOrb3:F1}..{maxOrb3:F1} block={(blockContainer == null ? "none" : CanvasRect(blockContainer))}");

            Type orbCmd = Sts2.GetType("MegaCrit.Sts2.Core.Commands.OrbCmd", throwOnError: true)!;
            await (Task)CallStatic(orbCmd, "AddSlots", defect, 7)!;
            await WaitFramesAsync(tree, 50);
            Control[] tenOrbs = Visible("NOrb").Select(o => o.GetNode<Control>("Bounds")).ToArray();
            float minOrb10 = tenOrbs.Length > 0 ? tenOrbs.Min(b => CanvasRectOf(b).Position.X) : -1f;
            float maxOrb10 = tenOrbs.Length > 0 ? tenOrbs.Max(b => CanvasRectOf(b).End.X) : -1f;
            await Check("inspect-defect-10-orbs", tenOrbs.Length == 10 && minOrb10 >= 10f && maxOrb10 <= canvas.Size.X - 10f,
                $"orbs={tenOrbs.Length} orbX={minOrb10:F1}..{maxOrb10:F1}");
        }

        GD.Print("Combat inspection results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Combat inspection failed: " + string.Join(", ", failures));
    }
}
