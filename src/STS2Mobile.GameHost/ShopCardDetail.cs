using Godot;

namespace STS2Mobile.GameHost;

internal sealed class ShopCardDetail
{
    public PanelContainer Panel { get; }

    private ShopCardDetail(Control inventory, Label sourceTitle, RichTextLabel sourceRules)
    {
        Panel = new PanelContainer { Name = "PhoneShopCardDetail", ZIndex = 59 };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.09f, 0.09f, 0.09f, 0.96f),
            BorderColor = new Color(0.52f, 0.52f, 0.52f),
            ContentMarginLeft = 16, ContentMarginRight = 16, ContentMarginTop = 10, ContentMarginBottom = 10,
        };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(8);
        Panel.AddThemeStyleboxOverride("panel", style);
        var scroll = new ScrollContainer
        {
            Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FocusMode = Control.FocusModeEnum.None,
        };
        var content = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var title = new Label
        {
            Name = "CardTitle", Text = sourceTitle.Text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        title.AddThemeFontOverride("font", sourceTitle.GetThemeFont("font"));
        title.AddThemeFontSizeOverride("font_size", 39);
        var rules = new RichTextLabel
        {
            Name = "CardRules", BbcodeEnabled = sourceRules.BbcodeEnabled,
            CustomEffects = sourceRules.CustomEffects, TextDirection = sourceRules.TextDirection,
            Text = sourceRules.Text, FitContent = true, ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        foreach (string face in new[] { "normal_font", "bold_font", "italics_font", "bold_italics_font", "mono_font" })
        {
            rules.AddThemeFontOverride(face, sourceRules.GetThemeFont(face));
            rules.AddThemeFontSizeOverride(face + "_size", 34);
        }
        content.AddChild(title);
        content.AddChild(rules);
        scroll.AddChild(content);
        Panel.AddChild(scroll);
        inventory.AddChild(Panel);
    }

    public static ShopCardDetail? FromSlot(Control inventory, Control slot)
    {
        if (slot.GetNodeOrNull<Node>("CardHolder") is not { } holder) return null;
        foreach (Node card in holder.GetChildren())
        {
            if (card.GetNodeOrNull<Label>("%TitleLabel") is { } title &&
                card.GetNodeOrNull<RichTextLabel>("%DescriptionLabel") is { } rules)
                return new ShopCardDetail(inventory, title, rules);
        }
        return null;
    }

    public void Place(Rect2 bounds, Vector2 scale)
    {
        Panel.Scale = scale;
        Panel.Size = bounds.Size;
        Panel.GlobalPosition = bounds.Position;
    }
}
