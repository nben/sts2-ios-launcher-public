using Godot;

namespace STS2Mobile.GameHost;

/// <summary>
/// Shared visual styling for phone touch selection outlines and action buttons.
/// </summary>
internal static class PhoneTouchStyle
{
    public const string OutlineName = "PhoneSelectedOutline";

    /// <summary>Synchronously detaches and frees any selection outline children on a node.</summary>
    public static void RemoveOutline(Node? owner, bool exiting = false)
    {
        if (owner == null || !GodotObject.IsInstanceValid(owner)) return;
        for (int i = owner.GetChildCount() - 1; i >= 0; i--)
        {
            Node child = owner.GetChild(i);
            if (!child.Name.ToString().StartsWith(OutlineName, System.StringComparison.Ordinal)) continue;
            // During TreeExiting the parent is walking its children. A replacement, however, needs the name immediately.
            if (!exiting) owner.RemoveChild(child);
            else if (child is CanvasItem outline) outline.Visible = false;
            if (!child.IsQueuedForDeletion()) child.QueueFree();
        }
    }

    public static void SetOutline(Node owner, Control outline)
    {
        RemoveOutline(owner);
        owner.AddChild(outline);
    }

    /// <summary>Whether a node currently has a live selection outline attached.</summary>
    public static bool HasOutline(Node? owner)
    {
        if (owner == null || !GodotObject.IsInstanceValid(owner)) return false;
        for (int i = owner.GetChildCount() - 1; i >= 0; i--)
        {
            Node child = owner.GetChild(i);
            if (!child.IsQueuedForDeletion() && child.Name.ToString().StartsWith(OutlineName, System.StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // White frame with a soft dark shadow, so highlights stand out over painted art.
    private static readonly Color FrameColor = new(0.95f, 0.96f, 0.97f, 0.95f);
    private static readonly Color FrameShadow = new(0f, 0f, 0f, 0.58f);

    private static readonly Color PrimaryBg = new(0.14f, 0.30f, 0.36f, 0.96f);
    private static readonly Color PrimaryPressedBg = new(0.10f, 0.22f, 0.27f, 0.98f);
    private static readonly Color PrimaryBorder = new(0.84f, 0.90f, 0.92f, 0.95f);

    private static readonly Color SecondaryBg = new(0.13f, 0.15f, 0.18f, 0.94f);
    private static readonly Color SecondaryPressedBg = new(0.09f, 0.11f, 0.13f, 0.98f);
    private static readonly Color SecondaryBorder = new(0.60f, 0.64f, 0.68f, 0.88f);

    private static readonly Color DisabledBg = new(0.14f, 0.15f, 0.17f, 0.86f);
    private static readonly Color DisabledBorder = new(0.42f, 0.44f, 0.48f, 0.65f);
    private static readonly Color DisabledText = new(0.70f, 0.72f, 0.75f, 0.92f);

    /// <summary>Selection frame around a 300 x 422 card holder centred on its origin.</summary>
    public static Panel MakeCardOutline()
    {
        var style = new StyleBoxFlat
        {
            DrawCenter = false,
            BorderColor = FrameColor,
            BorderWidthLeft = 5,
            BorderWidthTop = 5,
            BorderWidthRight = 5,
            BorderWidthBottom = 5,
            CornerRadiusTopLeft = 18,
            CornerRadiusTopRight = 18,
            CornerRadiusBottomLeft = 18,
            CornerRadiusBottomRight = 18,
            ShadowColor = FrameShadow,
            ShadowSize = 8,
        };
        var panel = new Panel
        {
            Name = OutlineName,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(-156f, -217f),
            Size = new Vector2(312f, 434f),
        };
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    /// <summary>White selection frame around an arbitrary hitbox rectangle.</summary>
    public static Panel MakeRectOutline(Vector2 size, float pad = 6f, float border = 4f)
    {
        int width = Mathf.Max(2, Mathf.RoundToInt(border));
        var style = new StyleBoxFlat
        {
            DrawCenter = false,
            BorderColor = FrameColor,
            BorderWidthLeft = width,
            BorderWidthTop = width,
            BorderWidthRight = width,
            BorderWidthBottom = width,
            CornerRadiusTopLeft = 14,
            CornerRadiusTopRight = 14,
            CornerRadiusBottomLeft = 14,
            CornerRadiusBottomRight = 14,
            ShadowColor = FrameShadow,
            ShadowSize = 6,
        };
        var panel = new Panel
        {
            Name = OutlineName,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(-pad, -pad),
            Size = size + new Vector2(2f * pad, 2f * pad),
        };
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    /// <summary>
    /// A button with rounded ends, at least minSize: the shop's Buy button and the deck sort buttons.
    /// </summary>
    public static Button MakeActionButton(string name, string text, bool primary, Font? font, int fontSize, Vector2 minSize, bool enabled = true)
    {
        var button = new Button
        {
            Name = name,
            Text = text,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = minSize,
            Size = minSize,
            ClipText = false,
        };
        ApplyButtonVisuals(button, primary, font, fontSize, enabled);
        return button;
    }

    public static void ApplyButtonVisuals(Button button, bool primary, Font? font, int fontSize, bool enabled)
    {
        Color bg = !enabled ? DisabledBg : (primary ? PrimaryBg : SecondaryBg);
        Color pressed = !enabled ? DisabledBg : (primary ? PrimaryPressedBg : SecondaryPressedBg);
        Color border = !enabled ? DisabledBorder : (primary ? PrimaryBorder : SecondaryBorder);
        Color textColor = enabled ? Colors.White : DisabledText;

        StyleBoxFlat normalBox = MakePillBox(bg, border, 3);
        StyleBoxFlat pressedBox = MakePillBox(pressed, border, 3);
        button.AddThemeStyleboxOverride("normal", normalBox);
        button.AddThemeStyleboxOverride("hover", normalBox);
        button.AddThemeStyleboxOverride("pressed", pressedBox);
        button.AddThemeStyleboxOverride("disabled", MakePillBox(DisabledBg, DisabledBorder, 2));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

        button.AddThemeColorOverride("font_color", textColor);
        button.AddThemeColorOverride("font_hover_color", textColor);
        button.AddThemeColorOverride("font_pressed_color", textColor);
        button.AddThemeColorOverride("font_disabled_color", DisabledText);
        button.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.65f));
        button.AddThemeConstantOverride("outline_size", 4);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        if (font != null) button.AddThemeFontOverride("font", font);
    }

    private static StyleBoxFlat MakePillBox(Color bg, Color border, int borderWidth) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = 18,
        CornerRadiusTopRight = 18,
        CornerRadiusBottomLeft = 18,
        CornerRadiusBottomRight = 18,
        ContentMarginLeft = 24,
        ContentMarginRight = 24,
        ContentMarginTop = 10,
        ContentMarginBottom = 10,
        ShadowColor = new Color(0f, 0f, 0f, 0.50f),
        ShadowSize = 8,
    };
}
