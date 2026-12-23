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
    /// <summary>
    /// A combat discard grid of a long draw pile in portrait: a tapped right-column card stays clear of the scrollbar, the last row
    /// scrolls fully above Peek and Confirm, peeking keeps the selection, and Confirm discards the card that was picked.
    /// </summary>
    private static async Task RunDiscardGridAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        var results = new List<string>();
        async Task Check(string name, bool passed, string detail)
        {
            await TouchStepAsync(tree, name, $"passed={passed} {detail}", results);
            if (!passed) throw new InvalidOperationException($"Discard grid check failed: {name}, {detail}");
        }

        for (int i = 0; i < 18; i++)
            await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, [i % 3 == 0 ? "DEFEND_IRONCLAD" : "STRIKE_IRONCLAD", "Draw"]);
        Type prefsType = GameType("MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs", "CardSelectorPrefs");
        object prefs = Activator.CreateInstance(prefsType, StaticProp(prefsType, "DiscardSelectionPrompt"), 1)!;
        Type pileTypeEnum = GameType("MegaCrit.Sts2.Core.Entities.Cards.PileType");
        Type pileExt = GameType("MegaCrit.Sts2.Core.Entities.Cards.PileTypeExtensions", "PileTypeExtensions");
        object pile = CallWith(null, pileExt, "GetPile", [Enum.Parse(pileTypeEnum, "Draw"), player])!;
        var screen = (Control)CallWith(null, GameType(ScreensNs + "CardSelection.NCombatPileCardSelectScreen"), "Create", [pile, prefs, null])!;
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        Call(overlays, "Push", screen);
        Task task = (Task)Call(screen, "CardsSelected")!;
        await WaitFramesAsync(tree, 60);

        Rect2 viewport = tree.Root.GetVisibleRect();
        Control grid = Descendants(screen).OfType<Control>().First(c => IsOrDerives(c.GetType(), "NCardGrid"));
        Control scroll = grid.GetNode<Control>("%ScrollContainer");
        Control scrollbar = grid.GetNode<Control>("Scrollbar");
        Control peek = Descendants(screen).OfType<Control>().First(c => c.GetType().Name == "NPeekButton");
        object[] Marked() => ((IEnumerable)Field(screen, "_selectedCards")!).Cast<object>().ToArray();
        List<Control> Shown() => GridHolders(screen).Where(h => CanvasRectOf(grid).HasPoint(CentreOf(h))).ToList();
        // The card at the holder's scale with its selection glow, which reaches about 12 canvas units past the frame (the
        // highlight node's own rectangle is far larger than what it draws).
        Rect2 Drawn(Control holder) => CanvasRectOf(holder.GetNodeOrNull<Control>("%Hitbox") ?? holder).Grow(12f);
        float RightColumnX() => Shown().Max(h => CentreOf(h).X);
        string Footer()
        {
            Control? confirm = ConfirmOf(screen);
            return $"peek={CanvasRectOf(peek).Position.Y:F0} confirm={(confirm == null ? "none" : CanvasRectOf(confirm).Position.Y.ToString("F0"))}";
        }
        float FooterTop() => Math.Min(CanvasRectOf(peek).Position.Y, ConfirmOf(screen) is { } c ? CanvasRectOf(c).Position.Y : viewport.End.Y);
        bool Clear(Rect2[] tips) => tips.All(t => viewport.Encloses(t) &&
            t.Position.Y >= CanvasRectOf(grid).End.Y && t.End.Y <= FooterTop());

        int openColumns = (int)Prop(grid, "Columns")!;
        var openTitle = ((Control)Prop(Shown()[0], "CardNode")!).GetNode<Label>("%TitleLabel");
        float openTitlePts = openTitle.GetThemeFontSize("font_size") * openTitle.GetGlobalTransformWithCanvas().Y.Length() *
            375f / viewport.Size.X;
        await Check("discard-open", openColumns == 3 && openTitlePts >= 10.8f && Shown().Count >= 6 && scrollbar.IsVisibleInTree() && peek.IsVisibleInTree(),
            $"columns={openColumns} titlePt={openTitlePts:F1} cards={GridHolders(screen).Count} shown={Shown().Count} scrollbar={CanvasRect(scrollbar)} {Footer()}");

        Control first = Shown().Where(h => Math.Abs(CentreOf(h).X - RightColumnX()) < 1f).OrderBy(h => CentreOf(h).Y).First();
        await TapAsync(tree, CentreOf(first));
        await WaitFramesAsync(tree, 40);
        Rect2 bar = CanvasRectOf(scrollbar);
        Rect2 drawn = Drawn(first);
        Rect2[] firstTips = await DrawnTipsFor(tree, first);
        await Check("discard-right-column", Marked().Length == 1 && ReferenceEquals(Marked()[0], Prop(first, "CardModel")) &&
            drawn.End.X <= bar.Position.X && drawn.Position.X >= 0f && Clear(firstTips) &&
            (CardName(first) != "DefendIronclad" || firstTips.Length > 0),
            $"card={CardName(first)} scale={first.Scale.X:F2} drawn={drawn.Position.X:F0}..{drawn.End.X:F0} scrollbar={bar.Position.X:F0}..{bar.End.X:F0} tips=[{string.Join(", ", firstTips)}]");

        for (int i = 0; i < 20; i++)
        {
            float before = scroll.Position.Y;
            Vector2 from = CanvasRectOf(grid).GetCenter() + new Vector2(0f, CanvasRectOf(grid).Size.Y * 0.35f);
            await DragAsync(tree, from, from - new Vector2(0, viewport.Size.Y * 0.35f), 14);
            await WaitFramesAsync(tree, 40);
            if (Math.Abs(scroll.Position.Y - before) < 2f) break;
        }
        await WaitFramesAsync(tree, 30);
        // The grid keeps a pool of holders beyond the screen, so the last row is found by the last cards of its list.
        if ((Prop(grid, "SortedCards") ?? Field(grid, "_cards")) is not IEnumerable ordered)
            throw new InvalidOperationException("The discard grid has no ordered card list.");
        object[] sorted = ordered.Cast<object>().ToArray();
        int columns = (int)Prop(grid, "Columns")!;
        object[] lastCards = sorted.Skip((sorted.Length - 1) / columns * columns).ToArray();
        List<Control> lastRow = GridHolders(screen).Where(h => lastCards.Any(c => ReferenceEquals(c, Prop(h, "CardModel")))).ToList();
        float lastBottom = lastRow.Max(h => Drawn(h).End.Y);
        await Check("discard-last-row", Marked().Length == 1 && lastBottom <= FooterTop(),
            $"scrollY={scroll.Position.Y:F0} last-row={lastRow.Count} bottom={lastBottom:F0} {Footer()}");

        Control intended = lastRow.OrderBy(h => CentreOf(h).X).Last();
        object intendedCard = Prop(intended, "CardModel")!;
        await TapAsync(tree, CentreOf(intended));
        await WaitFramesAsync(tree, 40);
        bar = CanvasRectOf(scrollbar);
        drawn = Drawn(intended);
        Rect2[] finalTips = await DrawnTipsFor(tree, intended);
        await Check("discard-last-right", Marked().Length == 1 && ReferenceEquals(Marked()[0], intendedCard) &&
            drawn.End.X <= bar.Position.X && drawn.End.Y <= FooterTop() && Clear(finalTips) &&
            (CardName(intended) != "AscendersBane" || finalTips.Length >= 4),
            $"card={CardName(intended)} drawn=({drawn.Position.X:F0},{drawn.Position.Y:F0})-({drawn.End.X:F0},{drawn.End.Y:F0}) scrollbar={bar.Position.X:F0} {Footer()} tips=[{string.Join(", ", finalTips)}]");

        await TapAsync(tree, CentreOf(peek));
        await WaitFramesAsync(tree, 40);
        await Check("discard-peek", Prop(peek, "IsPeeking") is true && Marked().Length == 1, $"peeking={Prop(peek, "IsPeeking")}");
        await TapAsync(tree, CentreOf(peek));
        await WaitFramesAsync(tree, 40);
        await Check("discard-peek-back", Prop(peek, "IsPeeking") is false && Marked().Length == 1 && ReferenceEquals(Marked()[0], intendedCard),
            $"peeking={Prop(peek, "IsPeeking")} selected={Marked().Length}");

        Control confirmButton = ConfirmOf(screen) ?? throw new InvalidOperationException("Discard grid has no confirm button.");
        await TapAsync(tree, CentreOf(confirmButton));
        await WaitFramesAsync(tree, 60);
        object[] chosen = task.IsCompletedSuccessfully && Prop(task, "Result") is IEnumerable cards ? cards.Cast<object>().ToArray() : [];
        await Check("discard-confirmed", chosen.Length == 1 && ReferenceEquals(chosen[0], intendedCard), DescribeTask(task));
        Call(overlays, "Clear");
        GD.Print($"Discard grid proof results: {string.Join(" | ", results)}");
    }
}
