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
    private static async Task RunSelectionGridAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        var results = new List<string>();
        async Task Check(string name, bool passed, string detail)
        {
            await TouchStepAsync(tree, name, $"passed={passed} {detail}", results);
            if (!passed) throw new InvalidOperationException($"Selection check failed: {name}, {detail}");
        }
        Type prefsType = GameType("MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs");
        object Prefs(string verb, int count) => Activator.CreateInstance(prefsType, StaticProp(prefsType, verb + "SelectionPrompt"), count)!;
        bool PromptVisible(Control owner, string labelName, object prefs)
        {
            var label = owner.GetNode<RichTextLabel>("%" + labelName);
            string text = (string)Call(Prop(prefs, "Prompt")!, "GetFormattedText")!;
            return label.IsVisibleInTree() && text.Length > 0 && label.Text.Contains(text, StringComparison.Ordinal) &&
                tree.Root.GetVisibleRect().HasPoint(CentreOf(label));
        }
        object[] Chosen(Task task) => task.IsCompletedSuccessfully && Prop(task, "Result") is IEnumerable cards
            ? cards.Cast<object>().ToArray() : [];
        Control hand = Descendants(tree.Root).OfType<Control>().Single(c => c.GetType().Name == "NPlayerHand" && c.IsVisibleInTree());
        object gamblingChip = ModelDbList("AllRelics").First(r => r.GetType().Name == "GamblingChip");
        object discard = Activator.CreateInstance(prefsType, Prop(gamblingChip, "SelectionScreenPrompt"), 0, int.MaxValue)!;
        var handTask = (Task)Call(hand, "SelectCards", discard, null, null)!;
        await WaitFramesAsync(tree, 45);
        Control confirm = hand.GetNode<Control>("%SelectModeConfirmButton");
        await Check("selection-discard", PromptVisible(hand, "SelectionHeader", discard) && Prop(confirm, "IsEnabled") is true,
            hand.GetNode<RichTextLabel>("%SelectionHeader").GetParsedText());
        await TapAsync(tree, CentreOf(confirm));
        await WaitFramesAsync(tree, 45);
        await Check("selection-zero", handTask.IsCompletedSuccessfully && Chosen(handTask).Length == 0, DescribeTask(handTask));
        if (ModelDbList("AllCards").FirstOrDefault(c => c.GetType().Name == "Snap") is { } snap)
        {
            object retain = Activator.CreateInstance(prefsType, Prop(snap, "SelectionScreenPrompt"), 1)!;
            handTask = (Task)Call(hand, "SelectCards", retain, null, null)!;
            await WaitFramesAsync(tree, 45);
            await Check("selection-retain", PromptVisible(hand, "SelectionHeader", retain),
                hand.GetNode<RichTextLabel>("%SelectionHeader").GetParsedText());
            Control card = HandHolders(tree)[0];
            object selected = Prop(card, "CardModel")!;
            await TapAsync(tree, PointOnCard(card, 0.12f, 0.4f));
            await WaitFramesAsync(tree, 45);
            if (!handTask.IsCompleted) await TapAsync(tree, CentreOf(confirm));
            await WaitFramesAsync(tree, 30);
            await Check("selection-retained", Chosen(handTask).SequenceEqual(new[] { selected }), DescribeTask(handTask));
        }
        for (int i = DeckCount(player); i < 32; i++)
            await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, ["STRIKE_IRONCLAD", "Deck"]);
        IList deck = DeckCards(player);
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        string ns = ScreensNs + "CardSelection.";
        object removePrefs = Prefs("Remove", 3);
        var remove = (Control)CallStatic(GameType(ns + "NDeckCardSelectScreen"), "Create", deck, removePrefs)!;
        Call(overlays, "Push", remove);
        await WaitFramesAsync(tree, 60);
        Rect2 viewport = tree.Root.GetVisibleRect();
        List<Control> InView(Control screen) => GridHolders(screen).Where(c =>
            viewport.HasPoint(CentreOf(c)) && CentreOf(c).Y > viewport.Size.Y * 0.2f && CentreOf(c).Y < viewport.Size.Y * 0.8f).ToList();
        var pair = InView(remove).GroupBy(CardName).First(g => g.Count() >= 2).Take(2).ToArray();
        var copies = pair.Select(c => Prop(c, "CardModel")!).ToArray();
        foreach (Control copy in pair)
        {
            await TapAsync(tree, CentreOf(copy));
            await WaitFramesAsync(tree, 26);
        }
        object[] Marked() => ((IEnumerable)Field(remove, "_selectedCards")!).Cast<object>().ToArray();
        bool Lit(Control holder) => Prop(Prop(holder, "CardNode")!, "CardHighlight") is CanvasItem highlight &&
            highlight.IsVisibleInTree() && highlight.Material is ShaderMaterial shader && shader.GetShaderParameter("width").AsSingle() > 0f;
        object[] LitCopies() => InView(remove).Where(Lit).Select(h => Prop(h, "CardModel")!).ToArray();
        await Check("selection-two-copies", !ReferenceEquals(copies[0], copies[1]) && Marked().SequenceEqual(copies) &&
            LitCopies().ToHashSet().SetEquals(copies) && PromptVisible(remove, "BottomLabel", removePrefs) &&
            remove.GetNode<RichTextLabel>("%BottomLabel").GetParsedText().EndsWith("(2/3)", StringComparison.Ordinal),
            $"{CardName(pair[0])} copies={Marked().Length} outlined={LitCopies().Length}");
        Vector2 at = CentreOf(pair[1]);
        SendTouch(tree, at, pressed: true);
        await WaitMsecAsync(tree, 800);
        SendTouch(tree, at, pressed: false);
        await WaitFramesAsync(tree, 35);
        var inspect = (Control)Call(game, "GetInspectCardScreen")!;
        await Check("selection-inspect", FullInspectOpen(game) && Marked().SequenceEqual(copies), $"copies={Marked().Length}");
        await TapAsync(tree, Spot(tree, new Vector2(540, 420), new Vector2(0.15f, 0.3f)));
        await WaitFramesAsync(tree, 35);
        await Check("selection-inspect-back", !inspect.Visible && Marked().SequenceEqual(copies) && LitCopies().ToHashSet().SetEquals(copies),
            $"copies={Marked().Length} outlined={LitCopies().Length}");
        Control grid = Descendants(remove).OfType<Control>().First(c => IsOrDerives(c.GetType(), "NCardGrid"));
        int gridColumns = (int)Prop(grid, "Columns")!;
        if (portrait && gridColumns != 3)
            throw new InvalidOperationException($"Portrait selection grid expected 3 columns, got {gridColumns}.");
        Control scroll = grid.GetNode<Control>("%ScrollContainer");
        float before = scroll.Position.Y;
        Vector2 from = CentreOf(InView(remove).Last());
        await DragAsync(tree, from, from - new Vector2(0, viewport.Size.Y * 0.35f), 14);
        await WaitFramesAsync(tree, 45);
        string prompt = remove.GetNode<RichTextLabel>("%BottomLabel").GetParsedText();
        await Check("selection-scroll", Math.Abs(before - scroll.Position.Y) > 30 && Marked().SequenceEqual(copies) &&
            prompt.EndsWith("(2/3)", StringComparison.Ordinal) && PromptVisible(remove, "BottomLabel", removePrefs),
            $"y={before:F0}->{scroll.Position.Y:F0} prompt={prompt}");
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 25);
        object upgrade = Prefs("Upgrade", 1);
        var screen = (Control)CallStatic(GameType(ns + "NDeckUpgradeSelectScreen"), "ShowScreen", deck, upgrade, Prop(player, "RunState"))!;
        await WaitFramesAsync(tree, 45);
        await Check("selection-upgrade", PromptVisible(screen, "BottomLabel", upgrade), screen.GetNode<RichTextLabel>("%BottomLabel").GetParsedText());
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 25);
        object transform = Prefs("Transform", 1);
        Type transformation = GameType("MegaCrit.Sts2.Core.Entities.Cards.CardTransformation", "CardTransformation");
        Delegate preview = MakeFunc(GameType("MegaCrit.Sts2.Core.Models.CardModel"), transformation, card => Activator.CreateInstance(transformation, card)!);
        screen = (Control)CallStatic(GameType(ns + "NDeckTransformSelectScreen"), "ShowScreen", deck, preview, transform)!;
        await WaitFramesAsync(tree, 45);
        await Check("selection-transform", PromptVisible(screen, "BottomLabel", transform), screen.GetNode<RichTextLabel>("%BottomLabel").GetParsedText());
        Call(overlays, "Clear");
    }
}
