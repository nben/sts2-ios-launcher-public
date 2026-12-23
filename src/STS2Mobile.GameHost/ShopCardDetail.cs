using System;
using Godot;

namespace STS2Mobile.GameHost;

internal sealed class ShopCardDetail
{
    public PanelContainer Panel { get; }
    private readonly Container _content;
    public bool Wide => _content is HBoxContainer;
    private Control? _source;
    private VBoxContainer? _tips;
    private float _tipWidth;

    private ShopCardDetail(Control inventory, Label sourceTitle, RichTextLabel sourceRules, bool wide)
    {
        Panel = new PanelContainer { Name = "PhoneShopCardDetail", ZIndex = 59 };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.09f, 0.09f, 0.09f, 0.96f),
            BorderColor = new Color(0.52f, 0.52f, 0.52f),
            ContentMarginLeft = 16, ContentMarginRight = 16,
            ContentMarginTop = wide ? 6 : 10, ContentMarginBottom = wide ? 6 : 10,
        };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(8);
        Panel.AddThemeStyleboxOverride("panel", style);
        var scroll = new ScrollContainer
        {
            Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FocusMode = Control.FocusModeEnum.None,
        };
        var description = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _content = description;
        if (wide)
        {
            _content = new HBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            description.SizeFlagsStretchRatio = 1.4f;
            _content.AddChild(description);
        }
        var title = new Label
        {
            Name = "CardTitle", Text = sourceTitle.Text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        title.AddThemeFontOverride("font", sourceTitle.GetThemeFont("font"));
        title.AddThemeFontSizeOverride("font_size", wide ? 28 : 39);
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
            rules.AddThemeFontSizeOverride(face + "_size", wide ? 24 : 34);
        }
        description.AddChild(title);
        description.AddChild(rules);
        scroll.AddChild(_content);
        Panel.AddChild(scroll);
        inventory.AddChild(Panel);
    }

    public static ShopCardDetail? FromSlot(Control inventory, Control slot, bool wide)
    {
        if (slot.GetNodeOrNull<Node>("CardHolder") is not { } holder) return null;
        foreach (Node card in holder.GetChildren())
        {
            if (card.GetNodeOrNull<Label>("%TitleLabel") is { } title &&
                card.GetNodeOrNull<RichTextLabel>("%DescriptionLabel") is { } rules)
                return new ShopCardDetail(inventory, title, rules, wide);
        }
        return null;
    }

    public void Place(Rect2 bounds, Vector2 scale)
    {
        Panel.Scale = scale;
        Panel.Size = bounds.Size;
        Panel.GlobalPosition = bounds.Position;
        if (_tips != null && _tips.Size.X > 64f && _tipWidth != _tips.Size.X)
            FitTips(_tips);
    }

    private void FitTips(VBoxContainer tips)
    {
        _tipWidth = tips.Size.X;
        foreach (Control row in tips.GetChildren())
        {
            var copy = row.GetChild<Control>(0);
            float scale = Math.Min(PhoneHoverTips.PortraitTipScale, (_tipWidth - 18f) / copy.Size.X);
            row.CustomMinimumSize = new Vector2(0f, MathF.Ceiling(copy.Size.Y * scale) + 8f);
            copy.Scale = Vector2.One * scale;
        }
    }

    // A drag over the details ends the game's hover. Keep the rendered tips with the selected card through that drag.
    public bool ShowTips(Control set, Control? text, Control? cards)
    {
        if (_source == set)
        {
            set.Hide();
            return true;
        }
        if (_content.Size.X < 64f) return false;
        bool HasTips(Control? column) => column is { Visible: true } && column.GetChildCount() > 0;
        if (!HasTips(text) && !HasTips(cards)) return false;
        foreach (Control? column in new[] { text, cards })
            if (HasTips(column) && (column!.Size.X < 2f || column.Size.Y < 2f)) return false;

        RestoreTips();
        _tips = new VBoxContainer
        {
            Name = "ShopTips", MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Disabled,
        };
        _content.AddChild(_tips);
        foreach (Control? column in new[] { text, cards })
        {
            if (column == null || !HasTips(column)) continue;
            var row = new Control();
            _tips.AddChild(row);
            // Scripts and signals would register a second interactive card with the game.
            var copy = (Control)column.Duplicate(0);
            row.AddChild(copy);
            copy.AnchorLeft = copy.AnchorRight = copy.AnchorTop = copy.AnchorBottom = 0f;
            copy.PivotOffset = Vector2.Zero;
            copy.Position = Vector2.Zero;
            copy.Size = column.Size;
        }
        _tipWidth = 0f;
        _source = set;
        set.Hide();
        return true;
    }

    public void RestoreTips()
    {
        if (_source != null && GodotObject.IsInstanceValid(_source) && !_source.IsQueuedForDeletion()) _source.Show();
        _source = null;
        if (_tips != null && GodotObject.IsInstanceValid(_tips))
        {
            _content.RemoveChild(_tips);
            _tips.QueueFree();
        }
        _tips = null;
    }
}
