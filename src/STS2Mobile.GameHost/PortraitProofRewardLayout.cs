using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task TapCoveredOfferAsync(SceneTree tree, Control source, Control neighbor)
    {
        var set = Descendants(tree.Root).OfType<Control>().Single(c => c.GetType().Name == "NHoverTipSet" &&
            c.IsVisibleInTree() && Equals(Field(c, "_owner"), source));
        var column = set.GetNode<Control>("textHoverTipContainer");
        var panel = column.GetChildren().OfType<Control>().First(c => c.IsVisibleInTree());
        Vector2 saved = column.Position;
        Vector2 point = CanvasRectOf(neighbor.GetNode<Control>("%Hitbox")).GetCenter();
        bool pressed = false;
        // Exercise a tap through a moving tip even if every settled layout keeps the offers clear.
        void Overlap()
        {
            if (!pressed) column.GlobalPosition += point - CanvasRectOf(panel).GetCenter();
        }
        void Press()
        {
            if (pressed || !CanvasRectOf(panel).HasPoint(point)) return;
            pressed = true;
            SendTouch(tree, point, pressed: true);
        }
        RenderingServer.FramePreDraw += Overlap;
        RenderingServer.FramePostDraw += Press;
        try { await WaitFramesAsync(tree, 5); }
        finally
        {
            RenderingServer.FramePreDraw -= Overlap;
            RenderingServer.FramePostDraw -= Press;
            if (pressed) SendTouch(tree, point, pressed: false);
            if (GodotObject.IsInstanceValid(column)) column.Position = saved;
        }
        if (!pressed) throw new InvalidOperationException("The test missed the overlapping reward explanation.");
        await WaitFramesAsync(tree, 12);
    }

    private readonly record struct RewardButtonBounds(Rect2 Skip, Rect2 Choose, Rect2 SkipHit, Rect2 ChooseHit);

    private static async Task<RewardButtonBounds> CheckRewardRowAsync(SceneTree tree, Control screen, object player,
        int expectedCount, bool portrait, Func<string, bool, string, Task> check, RewardButtonBounds? buttons = null)
    {
        var holders = RewardCards(screen);
        if (holders.Count != expectedCount) throw new InvalidOperationException($"Expected {expectedCount} offers, found {holders.Count}.");
        var before = DeckCards(player).Cast<object>().ToArray();
        if (FindScreen(tree, "NPowerCardFtue") != null)
        {
            await TapFtueConfirmAsync(tree);
            await check("consequence-power-help", FindScreen(tree, "NPowerCardFtue") == null &&
                screen.IsVisibleInTree() && DeckCards(player).Cast<object>().SequenceEqual(before),
                $"offers={holders.Count} deck={before.Length}");
        }
        Control row = screen.GetNode<Control>("UI/CardRow");
        var heading = screen.GetNode<Label>("UI/Banner/Label");
        Control skip = screen.GetNode<Control>("UI/RewardAlternatives").GetChildren().OfType<Control>()
            .First(c => c.Name != PhoneChooseButton.Name && c.IsVisibleInTree());
        Control choose = ChooseOf(screen)!;
        Transform2D toWindow = tree.Root.GetFinalTransform();
        Rect2 safe = DisplayServer.GetDisplaySafeArea();
        Rect2 canvas = tree.Root.GetVisibleRect().Grow(0.5f);
        bool Fits(Rect2 rect) => rect.HasArea() && canvas.Encloses(rect) && safe.Grow(0.5f).Encloses(toWindow * rect);
        static bool Steady(Rect2 start, Rect2 current) =>
            start.Position.DistanceTo(current.Position) <= 0.1f && start.End.DistanceTo(current.End) <= 0.1f;
        bool japanese = OS.GetEnvironment("STS2_PROOF_LANGUAGE") == "jpn";
        float baseScaleX = row.GetGlobalTransformWithCanvas().X.Length() / row.Scale.X;
        float baseScaleY = heading.GetGlobalTransformWithCanvas().Y.Length() / heading.Scale.Y;
        Rect2[] previousTips = [];
        for (int i = 0; i < holders.Count; i++)
        {
            Control holder = holders[i];
            Rect2 hit = CanvasRectOf(holder.GetNode<Control>("%Hitbox"));
            Rect2 covered = previousTips.Select(t => t.Intersection(hit)).FirstOrDefault(r => r.HasArea());
            await TapAsync(tree, covered.HasArea() ? covered.GetCenter() : CentreOf(holder));
            await WaitFramesAsync(tree, 45);
            Control card = (Control)Prop(holder, "CardNode")!;
            Label title = card.GetNode<Label>("%TitleLabel");
            RichTextLabel rules = card.GetNode<RichTextLabel>("%DescriptionLabel");
            string text = rules.GetParsedText();
            Control? outline = holder.GetNodeOrNull<Control>("PhoneSelectedOutline");
            Rect2 border = outline == null ? default : CanvasRectOf(outline);
            Rect2[] tips = await DrawnTipsFor(tree, holder);
            Rect2[] neighborHits = holders.Where((_, j) => j != i)
                .Select(h => CanvasRectOf(h.GetNode<Control>("%Hitbox"))).ToArray();
            Rect2 titleRect = CanvasRectOf(title), rulesRect = CanvasRectOf(rules);
            Rect2 headingRect = CanvasRectOf(heading), skipRect = CanvasRectOf(skip), chooseRect = CanvasRectOf(choose);
            Rect2 skipHit = TouchRectOf(skip), chooseHit = TouchRectOf(choose);
            buttons ??= new RewardButtonBounds(skipRect, chooseRect, skipHit, chooseHit);
            bool steady = Steady(buttons.Value.Skip, skipRect) && Steady(buttons.Value.Choose, chooseRect) &&
                Steady(buttons.Value.SkipHit, skipHit) && Steady(buttons.Value.ChooseHit, chooseHit);
            bool readable = title.IsVisibleInTree() && title.Text.Length > 0 && rules.IsVisibleInTree() &&
                text.Length > 0 && (!japanese || text.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff')) &&
                Fits(titleRect) && Fits(rulesRect) && (!rules.ClipContents || rules.GetContentHeight() <= rules.Size.Y + 1);
            bool enlarged = outline != null && border.Size.X > outline.Size.X * holder.Scale.X * baseScaleX + 1 &&
                (portrait || headingRect.Size.Y > heading.Size.Y * baseScaleY + 1);
            bool neighborsClear = neighborHits.All(n => !border.Intersects(n) && tips.All(t => !t.Intersects(n)));
            bool clear = Fits(border) && Fits(headingRect) && Fits(skipRect) && Fits(chooseRect) &&
                !border.Intersects(headingRect) && !border.Intersects(skipRect) && !border.Intersects(chooseRect) &&
                !skipRect.Intersects(chooseRect) && neighborsClear && !covered.HasArea() &&
                tips.All(t => Fits(t) && !t.Intersects(titleRect) && !t.Intersects(rulesRect) &&
                    !t.Intersects(border) && !t.Intersects(headingRect) && !t.Intersects(skipRect) && !t.Intersects(chooseRect));
            bool selected = PhoneCardRewardChoice.SelectedIndex(screen) == i && outline?.IsVisibleInTree() == true &&
                Prop(choose, "IsEnabled") is true && before.SequenceEqual(DeckCards(player).Cast<object>());
            bool inspected = CardName(holder) switch
            {
                "BladeDance" => tips.Length >= 2,
                "DefendIronclad" or "Bash" => tips.Length > 0,
                _ => true,
            };
            await check($"consequence-row-{expectedCount}-{i + 1}", steady && selected && enlarged && readable && clear &&
                inspected,
                $"card={CardName(holder)} selected={selected} enlarged={enlarged} rules={text} textFits={readable} border={border} heading={headingRect} " +
                $"skip={skipRect} choose={chooseRect} skipHit={skipHit} chooseHit={chooseHit} steady={steady} " +
                $"tips=[{string.Join(", ", tips)}] neighborsClear={neighborsClear} touchedThroughTip={covered.HasArea()} clear={clear}");
            if (expectedCount == 4 && tips.Length > 0)
            {
                await TapAsync(tree, tips[^1].GetCenter());
                await WaitFramesAsync(tree, 8);
                if (PhoneCardRewardChoice.SelectedIndex(screen) != i || !PhoneTouchStyle.HasOutline(holder) ||
                    Prop(choose, "IsEnabled") is not true || !before.SequenceEqual(DeckCards(player).Cast<object>()))
                    throw new InvalidOperationException($"Reading {CardName(holder)} changed the pending reward.");
            }
            previousTips = tips;
        }
        return buttons ?? throw new InvalidOperationException("No reward buttons.");
    }
}
