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
        Control confirm = hand.GetNode<Control>("%SelectModeConfirmButton");
        bool ConfirmOnScreen() => confirm.IsVisibleInTree() && tree.Root.GetVisibleRect().Intersects(CanvasRectOf(confirm));
        bool ConfirmClear()
        {
            Rect2 hit = TouchRectOf(confirm).Intersection(ScreenBounds(tree));
            float target = SafeAreaCanvas.IsPortrait ? PortraitBands.MinTarget : LandscapeSafeArea.Measure(tree.Root).TouchTarget;
            return ConfirmOnScreen() && Prop(confirm, "IsEnabled") is true &&
                Math.Min(hit.Size.X, hit.Size.Y) >= target - 1f &&
                HandHolders(tree).All(h => !hit.Intersects(CanvasRectOf(h.GetNode<Control>("%Hitbox"))));
        }
        async Task RotateHand(bool toPortrait, bool selecting)
        {
            var cards = HandHolders(tree).Select(c => Prop(c, "CardModel")).ToArray();
            await TogglePortraitMidRunAsync(tree, Sts2, toPortrait);
            await WaitFramesAsync(tree, 60);
            bool unchanged = cards.SequenceEqual(HandHolders(tree).Select(c => Prop(c, "CardModel")));
            bool expected = selecting ? ConfirmClear() : !ConfirmOnScreen();
            await Check($"selection-{(selecting ? "pending" : "play")}-{(toPortrait ? "portrait" : "landscape")}",
                unchanged && SafeAreaCanvas.IsPortrait == toPortrait && expected,
                $"mode={Prop(hand, "CurrentMode")} cards={cards.Length} confirm={TouchRectOf(confirm).Intersection(ScreenBounds(tree))} enabled={Prop(confirm, "IsEnabled")}");
        }
        await RotateHand(!portrait, selecting: false);
        await RotateHand(portrait, selecting: false);
        object gamblingChip = ModelDbList("AllRelics").First(r => r.GetType().Name == "GamblingChip");
        object discard = Activator.CreateInstance(prefsType, Prop(gamblingChip, "SelectionScreenPrompt"), 0, int.MaxValue)!;
        var handTask = (Task)Call(hand, "SelectCards", discard, null, null)!;
        await WaitFramesAsync(tree, 45);
        await Check("selection-discard", PromptVisible(hand, "SelectionHeader", discard) && ConfirmClear(),
            hand.GetNode<RichTextLabel>("%SelectionHeader").GetParsedText());
        await RotateHand(!portrait, selecting: true);
        await RotateHand(portrait, selecting: true);
        await TapAsync(tree, CentreOf(confirm));
        await WaitFramesAsync(tree, 45);
        await Check("selection-zero", handTask.IsCompletedSuccessfully && Chosen(handTask).Length == 0 && !ConfirmOnScreen(), DescribeTask(handTask));
        if (ModelDbList("AllCards").FirstOrDefault(c => c.GetType().Name == "Snap") is { } snap)
        {
            object retain = Activator.CreateInstance(prefsType, Prop(snap, "SelectionScreenPrompt"), 1)!;
            handTask = (Task)Call(hand, "SelectCards", retain, null, null)!;
            await WaitFramesAsync(tree, 45);
            await Check("selection-retain", PromptVisible(hand, "SelectionHeader", retain),
                hand.GetNode<RichTextLabel>("%SelectionHeader").GetParsedText());
            Control card = HandHolders(tree).MaxBy(h => CentreOf(h).X)!;
            object selected = Prop(card, "CardModel")!;
            await TapAsync(tree, PointOnCard(card, 0.8f, 0.8f));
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
        Control grid = Descendants(remove).OfType<Control>().First(c => IsOrDerives(c.GetType(), "NCardGrid"));
        List<Control> InView(Control screen)
        {
            Rect2 bounds = viewport.Intersection(CanvasRectOf(grid));
            return GridHolders(screen).Where(c => bounds.HasPoint(CentreOf(c)) &&
                CentreOf(c).Y > viewport.Size.Y * 0.2f && CentreOf(c).Y < viewport.Size.Y * 0.8f).ToList();
        }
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
        async Task CheckPrompt(string step, Control page, object prefs)
        {
            var upgrades = page.GetNodeOrNull<Control>("ViewUpgrades");
            var peek = page.GetNodeOrNull<Control>("PeekButton");
            Rect2 box = upgrades?.IsVisibleInTree() == true ? CanvasRectOf(upgrades) : default;
            Rect2 hit = peek?.IsVisibleInTree() == true ? TouchRectOf(peek) : default;
            var cards = Descendants(page).OfType<Control>().First(c => IsOrDerives(c.GetType(), "NCardGrid"));
            Rect2 bounds = viewport.Intersection(CanvasRectOf(cards)).Grow(1f);
            int faces = GridHolders(page).Count(c => bounds.Encloses(CanvasRectOf(c.GetNode<Control>("%Hitbox"))));
            bool readable = !SafeAreaCanvas.IsPortrait ||
                box.Size.Y >= PortraitBands.MinTarget - 1f && ScreenBounds(tree).Grow(1f).Encloses(box) &&
                (viewport.Size.Y < 2280f || faces >= 9) &&
                (!hit.HasArea() || Math.Abs(hit.GetCenter().Y - box.GetCenter().Y) < 2f);
            await Check(step, PromptVisible(page, "BottomLabel", prefs) && !box.Intersects(hit) && readable,
                $"{page.GetNode<RichTextLabel>("%BottomLabel").GetParsedText()} upgrades={box} peek={hit} faces={faces} bounds={bounds}");
        }
        object upgrade = Prefs("Upgrade", 1);
        var screen = (Control)CallStatic(GameType(ns + "NDeckUpgradeSelectScreen"), "ShowScreen", deck, upgrade, Prop(player, "RunState"))!;
        await WaitFramesAsync(tree, 45);
        await CheckPrompt("selection-upgrade", screen, upgrade);
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 25);
        object transform = Prefs("Transform", 1);
        Type transformation = GameType("MegaCrit.Sts2.Core.Entities.Cards.CardTransformation", "CardTransformation");
        Delegate preview = MakeFunc(GameType("MegaCrit.Sts2.Core.Models.CardModel"), transformation, card => Activator.CreateInstance(transformation, card)!);
        screen = (Control)CallStatic(GameType(ns + "NDeckTransformSelectScreen"), "ShowScreen", deck, preview, transform)!;
        await WaitFramesAsync(tree, 45);
        await CheckPrompt("selection-transform", screen, transform);
        Call(overlays, "Clear");
    }
}
