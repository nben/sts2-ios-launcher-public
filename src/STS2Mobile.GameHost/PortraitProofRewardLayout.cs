using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task CheckRewardRowAsync(SceneTree tree, NGame game, Control screen, object player,
        int expectedCount, bool portrait, Func<string, bool, string, Task> check)
    {
        var holders = RewardCards(screen);
        if (holders.Count != expectedCount) throw new InvalidOperationException($"Expected {expectedCount} offers, found {holders.Count}.");
        var before = DeckCards(player).Cast<object>().ToArray();
        Control row = screen.GetNode<Control>("UI/CardRow");
        var heading = screen.GetNode<Label>("UI/Banner/Label");
        Control skip = screen.GetNode<Control>("UI/RewardAlternatives").GetChildren().OfType<Control>()
            .First(c => c.Name != PhoneChooseButton.Name && c.IsVisibleInTree());
        Control choose = ChooseOf(screen)!;
        Transform2D toWindow = tree.Root.GetFinalTransform();
        Rect2 safe = DisplayServer.GetDisplaySafeArea();
        bool Fits(Rect2 rect) => rect.HasArea() && safe.Grow(0.5f).Encloses(toWindow * rect);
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
            Rect2[] tips = Descendants(game).OfType<Control>().Where(c => c.GetType().Name == "NHoverTipSet" &&
                    c.IsVisibleInTree() && Equals(Field(c, "_owner"), holder))
                .SelectMany(set => set.GetChildren().OfType<Control>())
                .SelectMany(column => column.GetChildren().OfType<Control>()).Where(t => t.IsVisibleInTree())
                .Select(CanvasRectOf).Where(r => r.HasArea()).ToArray();
            Rect2[] neighborHits = holders.Where((_, j) => j != i)
                .Select(h => CanvasRectOf(h.GetNode<Control>("%Hitbox"))).ToArray();
            Rect2 titleRect = CanvasRectOf(title), rulesRect = CanvasRectOf(rules);
            Rect2 headingRect = CanvasRectOf(heading), skipRect = CanvasRectOf(skip), chooseRect = CanvasRectOf(choose);
            bool readable = title.IsVisibleInTree() && title.Text.Length > 0 && rules.IsVisibleInTree() &&
                text.Length > 0 && (!japanese || text.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff')) &&
                Fits(titleRect) && Fits(rulesRect) && (!rules.ClipContents || rules.GetContentHeight() <= rules.Size.Y + 1);
            bool enlarged = outline != null && border.Size.X > outline.Size.X * holder.Scale.X * baseScaleX + 1 &&
                (portrait || headingRect.Size.Y > heading.Size.Y * baseScaleY + 1);
            bool neighborsClear = !portrait || neighborHits.All(n => !border.Intersects(n) && tips.All(t => !t.Intersects(n)));
            bool clear = Fits(border) && Fits(headingRect) && Fits(skipRect) && Fits(chooseRect) &&
                !border.Intersects(headingRect) && !border.Intersects(skipRect) && !border.Intersects(chooseRect) &&
                !skipRect.Intersects(chooseRect) && neighborsClear &&
                tips.All(t => Fits(t) && !t.Intersects(titleRect) && !t.Intersects(rulesRect) &&
                    (!portrait || (!t.Intersects(headingRect) && !t.Intersects(skipRect) && !t.Intersects(chooseRect))));
            bool selected = PhoneCardRewardChoice.SelectedIndex(screen) == i && outline?.IsVisibleInTree() == true &&
                Prop(choose, "IsEnabled") is true && before.SequenceEqual(DeckCards(player).Cast<object>());
            await check($"consequence-row-{expectedCount}-{i + 1}", selected && enlarged && readable && clear &&
                (CardName(holder) != "BladeDance" || tips.Length > 0),
                $"card={CardName(holder)} selected={selected} enlarged={enlarged} rules={text} textFits={readable} border={border} heading={headingRect} " +
                $"skip={skipRect} choose={chooseRect} tips=[{string.Join(", ", tips)}] neighborsClear={neighborsClear} touchedThroughTip={covered.HasArea()} clear={clear}");
            previousTips = tips;
        }
    }
}
