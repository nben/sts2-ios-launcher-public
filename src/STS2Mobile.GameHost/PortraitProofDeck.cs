using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task CheckDeckControlsAsync(SceneTree tree, Control deck, Control grid, LandscapeSafeBounds safe)
    {
        Control[] sorters = PortraitDeckSort.Sorters.Select(name => deck.GetNode<Control>("%" + name)).ToArray();
        Control toggle = deck.GetNode<Control>("%Upgrades");
        Rect2[] hits = sorters.Append(toggle).Select(TouchRectOf).ToArray();
        if (!Separate(hits) || hits.Any(r => !InsideSafe(r, safe) || r.Size.Y < safe.TouchTarget - 1f))
            throw new InvalidOperationException($"Deck controls overlap, are too small or leave the safe area. {string.Join(", ", hits)}");
        Control sort = deck.GetNode<Control>("%CardTypeSorter");
        Rect2 hit = TouchRectOf(sort);
        await TapAsync(tree, new Vector2(hit.GetCenter().X, hit.Position.Y + 3f));
        await WaitFramesAsync(tree, 25);
        string order = ((IList)Field(deck, "_sortingPriority")!)[0]!.ToString()!;
        if (!order.StartsWith("Type", StringComparison.Ordinal))
            throw new InvalidOperationException($"Tapping Card Type left the order at {order}.");
        bool original = grid.Get("IsShowingUpgrades").AsBool();
        foreach (bool expected in new[] { !original, original })
        {
            await TapAsync(tree, CentreOf(toggle));
            await WaitFramesAsync(tree, 20);
            if (grid.Get("IsShowingUpgrades").AsBool() != expected)
                throw new InvalidOperationException("View Upgrades did not change the deck preview.");
        }
    }

    private static async Task TapDeckSortAsync(SceneTree tree, Control toolbar, string sorter)
    {
        await TapAsync(tree, CentreOf(toolbar.GetNode<Control>("Header/Sort")));
        await WaitFramesAsync(tree, 5);
        var choice = toolbar.GetNode<Control>("Choices/" + sorter);
        if (!choice.IsVisibleInTree()) throw new InvalidOperationException("The deck sort selector did not open.");
        await TapAsync(tree, CentreOf(choice));
        await WaitFramesAsync(tree, 44);
    }

    private static async Task RunDeckBrowseAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        string[] cards = ["BASH", "ARMAMENTS", "ANGER", "BLOODLETTING", "BASH", "BARRICADE"];
        for (int i = DeckCount(player); i < 30; i++)
            await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, [cards[i % cards.Length], "Deck"]);
        Control topBar = FindScreen(tree, "NTopBar")!;
        await TapAsync(tree, CentreOf(topBar.GetNode<Control>("%Deck")));
        await WaitFramesAsync(tree, 65);
        Control deck = FindScreen(tree, "NDeckViewScreen") ?? throw new InvalidOperationException("Tapping the deck did not open it.");
        Control grid = deck.GetNode<Control>("CardGrid");
        Control scroll = grid.GetNode<Control>("ScrollContainer");
        Control toolbar = deck.GetNode<Control>(PortraitDeckSort.NodeName);
        var selector = toolbar.GetNode<Button>("Header/Sort");
        var direction = toolbar.GetNode<Button>("Header/Direction");
        Rect2 gridRect = CanvasRectOf(grid);
        Rect2 header = CanvasRectOf(selector);
        Rect2 Hit(Control h) => CanvasRectOf(h.GetNode<Control>("%Hitbox"));
        Control[] WholeCards() => GridHolders(deck).Where(h => !h.IsQueuedForDeletion() && gridRect.Encloses(Hit(h))).ToArray();
        bool HasTips(Control owner) => Descendants(game).OfType<Control>().Any(c =>
            c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree() && !c.IsQueuedForDeletion() &&
            Equals(Field(c, "_owner"), owner) && Descendants(c).OfType<RichTextLabel>().Any(l => l.Text.Length > 0));
        bool BrowseTips() => Descendants(game).OfType<Control>().Any(c =>
            c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree() && !c.IsQueuedForDeletion() &&
            Field(c, "_owner") is Control h && h.GetType().Name == "NGridCardHolder" && deck.IsAncestorOf(h));
        async Task Tap(Control target)
        {
            await TapAsync(tree, CentreOf(target));
            await WaitFramesAsync(tree, 35);
        }
        static void Check(bool passed, string message)
        {
            GD.Print($"Deck browse: passed={passed} {message}");
            if (!passed) throw new InvalidOperationException(message);
        }

        Control[] initial = WholeCards();
        int columns = initial.GroupBy(c => MathF.Round(CentreOf(c).Y)).FirstOrDefault()?.Count() ?? 0;
        Check(initial.Length >= 6 && columns == 3 && header.End.Y <= gridRect.Position.Y,
            $"columns={columns} whole={initial.Length} header={header} grid={gridRect}");
        var firstCard = (Control)Prop(initial[0], "CardNode")!;
        var firstTitle = firstCard.GetNode<Label>("%TitleLabel");
        float titlePoints = firstTitle.GetThemeFontSize("font_size") * firstTitle.GetGlobalTransformWithCanvas().Y.Length() /
            PortraitBands.UnitsPerPoint;
        Check(titlePoints >= 10.8f, $"thumbnail title={firstTitle.Text} points={titlePoints:F1}");
        await BetweenStepAsync(tree, "deck-browse-grid");

        for (int i = 0; i < 6 && !WholeCards().Any(h => CardName(h) == "Bash"); i++)
        {
            Vector2 from = CentreOf(WholeCards().Last());
            await DragAsync(tree, from, from - new Vector2(0f, gridRect.Size.Y * 0.35f), 10);
            await WaitFramesAsync(tree, 35);
        }
        Control bash = WholeCards().First(h => CardName(h) == "Bash");
        Vector2 start = CentreOf(bash);
        float before = scroll.Position.Y;
        bool tips = false;
        SendTouch(tree, start, pressed: true);
        await WaitFramesAsync(tree, 3);
        tips |= BrowseTips();
        for (int i = 1; i <= 9; i++)
        {
            SendTouchDrag(tree, start - new Vector2(0f, i * 16f), start - new Vector2(0f, (i - 1) * 16f));
            await WaitFramesAsync(tree, 2);
            tips |= BrowseTips();
        }
        SendTouch(tree, start - new Vector2(0f, 144f), pressed: false);
        await WaitFramesAsync(tree, 50);
        Check(!tips && !BrowseTips() && !FullInspectOpen(game) && Math.Abs(scroll.Position.Y - before) > 12 &&
            CanvasRectOf(selector).IsEqualApprox(header),
            $"keyword swipe from={before:F1} to={scroll.Position.Y:F1} tips={tips || BrowseTips()} header={CanvasRectOf(selector)}");
        await BetweenStepAsync(tree, "deck-browse-scrolled");
        bash = WholeCards().First(h => CardName(h) == "Bash");
        float saved = scroll.Position.Y;
        SendMouseMotion(tree.Root.GetFinalTransform() * CentreOf(bash), Vector2.Right, leftMask: false);
        await WaitFramesAsync(tree, 12);
        Check(HasTips(bash), "Mouse hover restores Bash's keyword after a swipe.");
        await Tap(bash);
        Control inspect = (Control)Call(game, "GetInspectCardScreen")!;
        Check(inspect.IsVisibleInTree() && HasTips(inspect), "Bash opens the game's detail view and keyword tips on the first tap.");
        int gameTitleSize = inspect.GetNode<Control>("Card").GetNode<Label>("%TitleLabel").Get("MaxFontSize").AsInt32();
        Control backstop = inspect.GetNode<Control>("Backstop");
        Vector2 dismiss = backstop.GetGlobalTransformWithCanvas() * (backstop.Size * new Vector2(0.926f, 0.835f));
        SendTouch(tree, dismiss, pressed: true);
        await WaitFramesAsync(tree, 4);
        Control? hit = tree.Root.GuiGetHoveredControl();
        string hitName = hit?.Name.ToString() ?? "(none)";
        SendTouch(tree, dismiss, pressed: false);
        await WaitFramesAsync(tree, 45);
        Check(!inspect.IsVisibleInTree() && Math.Abs(scroll.Position.Y - saved) < 1f && !BrowseTips(),
            $"detail return hit={hitName} inspect={inspect.IsVisibleInTree()} tips={BrowseTips()} from={saved:F1} to={scroll.Position.Y:F1}");

        foreach ((string name, string prefix) in new[] { ("CardTypeSorter", "Type"), ("CostSorter", "Cost"),
            ("AlphabeticalSorter", "Alphabet"), ("ObtainedSorter", "") })
        {
            await TapDeckSortAsync(tree, toolbar, name);
            Control native = deck.GetNode<Control>("%" + name);
            string ActiveOrder() => ((IList)Field(deck, "_sortingPriority")!)[0]!.ToString()!;
            string Expected() => prefix + (native.Get("IsDescending").AsBool() ? "Descending" : "Ascending");
            string original = ActiveOrder();
            string visible = DeckGridFirstCards(tree);
            Check(original == Expected() && selector.Text == native.GetNode<Label>("%Label").Text, $"sort={original} cards={visible}");
            await Tap(direction);
            Check(ActiveOrder() != original && ActiveOrder() == Expected() && visible != DeckGridFirstCards(tree),
                $"direction={ActiveOrder()} cards={DeckGridFirstCards(tree)}");
        }

        Control upgrades = deck.GetNode<Control>("%Upgrades");
        bool upgraded = grid.Get("IsShowingUpgrades").AsBool();
        await Tap(upgrades);
        Check(grid.Get("IsShowingUpgrades").AsBool() != upgraded, "View Upgrades changed the game's card previews.");
        await Tap(upgrades);
        await Tap(deck.GetNode<Control>("BackButton"));
        Check(FindScreen(tree, "NDeckViewScreen") == null, "Back closed the deck.");
        if (GodotObject.IsInstanceValid(firstTitle))
            Check(firstTitle.Get("MaxFontSize").AsInt32() == gameTitleSize, "The pooled card regained the game's title size.");
    }
}
