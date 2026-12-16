using System;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// The launcher's Light and Dark palettes, following the iOS appearance or the player's choice. Fonts are vendored under the SIL Open
/// Font License in <c>fonts/</c>. No game art, font or icon is used.
/// </summary>
public static class LauncherTheme
{
    // The portrait canvas is 1080 units wide, scaled to the device (~2.88 canvas units per iOS point on iPhone 11 Pro).
    public static readonly Vector2I PortraitCanvas = new(1080, 1920);

    public sealed record Palette(
        Color Canvas,
        Color Surface,
        Color SurfaceElevated,
        Color SubSurface,
        Color Separator,
        Color Hairline,
        Color Ink,
        Color InkSecondary,
        Color InkTertiary,
        Color OnAccent,
        Color Accent,
        Color AccentPressed,
        Color AccentFill,
        Color Success,
        Color SuccessText,
        Color SuccessFill,
        Color Destructive,
        Color DestructiveText,
        Color DestructivePressed,
        Color DestructiveFill,
        Color NeutralWell,
        Color SwitchOffTrack,
        Color SegmentActiveFill,
        Color CautionFill,
        Color CautionBorder,
        Color CautionText);

    public static readonly Palette LightPalette = new(
        Canvas: new("f2f2f7"),
        Surface: new("ffffff"),
        SurfaceElevated: new("e5e5ea"),
        SubSurface: new("f2f2f7"),
        Separator: new("c6c6c8"),
        Hairline: new("e5e5ea"),
        Ink: new("000000"),
        InkSecondary: new("6c6c70"),
        InkTertiary: new("8e8e93"),
        OnAccent: new("ffffff"),
        Accent: new("007aff"),
        AccentPressed: new("0062cc"),
        AccentFill: new("e5f1ff"),
        Success: new("34c759"),
        SuccessText: new("1f7a36"),
        SuccessFill: new("e6f7ea"),
        Destructive: new("ff3b30"),
        DestructiveText: new("d70015"),
        DestructivePressed: new("d70015"),
        DestructiveFill: new("ffebe9"),
        NeutralWell: new("8e8e93"),
        SwitchOffTrack: new("d8d8dc"),
        SegmentActiveFill: new("ffffff"),
        CautionFill: new("ffebe9"),
        CautionBorder: new("ff3b30"),
        CautionText: new("d70015"));

    public static readonly Palette DarkPalette = new(
        Canvas: new("000000"),
        Surface: new("1c1c1e"),
        SurfaceElevated: new("2c2c2e"),
        SubSurface: new("2c2c2e"),
        Separator: new("38383a"),
        Hairline: new("38383a"),
        Ink: new("ffffff"),
        InkSecondary: new("aeaeb2"),
        InkTertiary: new("8e8e93"),
        OnAccent: new("ffffff"),
        Accent: new("0a84ff"),
        AccentPressed: new("006ee6"),
        AccentFill: new("13263e"),
        Success: new("30d158"),
        SuccessText: new("30d158"),
        SuccessFill: new("132a1a"),
        Destructive: new("ff453a"),
        DestructiveText: new("ff453a"),
        DestructivePressed: new("d9362c"),
        DestructiveFill: new("2c1618"),
        NeutralWell: new("636366"),
        SwitchOffTrack: new("39393d"),
        SegmentActiveFill: new("636366"),
        CautionFill: new("2c1618"),
        CautionBorder: new("ff453a"),
        CautionText: new("ffffff"));

    private static readonly LauncherAppearanceState Appearance = new();

    public static bool IsDark => Appearance.IsDark;
    public static LauncherAppearanceMode ActiveMode => Appearance.ActiveMode;
    public static LauncherAppearanceMode SavedMode => Appearance.SavedMode;
    public static Palette Current => IsDark ? DarkPalette : LightPalette;

    /// <summary>Primary screen background: iOS grouped canvas.</summary>
    public static Color Canvas => Current.Canvas;
    /// <summary>Borderless inset grouped card and row surface.</summary>
    public static Color Surface => Current.Surface;
    /// <summary>Pressed row state, secondary button fill, pill and track background.</summary>
    public static Color SurfaceElevated => Current.SurfaceElevated;
    /// <summary>Nested stat cell and form input surface inside a card.</summary>
    public static Color SubSurface => Current.SubSurface;
    /// <summary>Hairline navigation/dock dividers, waiting steps and scroll grabbers.</summary>
    public static Color Separator => Current.Separator;
    /// <summary>Divider between rows inside a card.</summary>
    public static Color Hairline => Current.Hairline;
    /// <summary>Primary label ink.</summary>
    public static Color Ink => Current.Ink;
    /// <summary>Secondary labels, descriptions, metadata and footers (WCAG AA >= 4.5:1).</summary>
    public static Color InkSecondary => Current.InkSecondary;
    /// <summary>Placeholders, waiting steps, disclosure chevrons and disabled text.</summary>
    public static Color InkTertiary => Current.InkTertiary;
    /// <summary>White foreground for solid accent/destructive buttons, glyphs and checkmarks.</summary>
    public static Color OnAccent => Current.OnAccent;
    /// <summary>iOS system blue: primary actions, navigation back, progress and focus.</summary>
    public static Color Accent => Current.Accent;
    /// <summary>Soft accent fill for action pills and status badges.</summary>
    public static Color AccentFill => Current.AccentFill;
    /// <summary>iOS system green: completed steps, active switches, dots and icon wells.</summary>
    public static Color Success => Current.Success;
    /// <summary>Accessible green text on light and dark card surfaces.</summary>
    public static Color SuccessText => Current.SuccessText;
    /// <summary>Soft success fill for notices and status pills.</summary>
    public static Color SuccessFill => Current.SuccessFill;
    /// <summary>iOS system red: solid destructive actions and icon wells.</summary>
    public static Color Destructive => Current.Destructive;
    /// <summary>Accessible red text on light and dark surfaces.</summary>
    public static Color DestructiveText => Current.DestructiveText;
    /// <summary>Soft destructive fill for error notices, danger buttons and delete pills.</summary>
    public static Color DestructiveFill => Current.DestructiveFill;
    /// <summary>Neutral iOS Settings rounded-square icon well fill.</summary>
    public static Color NeutralWell => Current.NeutralWell;
    /// <summary>Unselected iOS toggle switch track.</summary>
    public static Color SwitchOffTrack => Current.SwitchOffTrack;
    /// <summary>Selected iOS segmented control pill.</summary>
    public static Color SegmentActiveFill => Current.SegmentActiveFill;

    public const int LargeTitleSize = 84;
    public const int NavTitleSize = 46;
    public const int CardTitleSize = 52;
    public const int RowTitleSize = 44;
    public const int BodySize = 40;
    public const int SmallSize = 36;
    public const int CaptionSize = 32;
    public const int ButtonSize = 46;
    public const int StepSize = 40;

    public const float MinTouchTarget = 128;
    public const float TouchHeight = 140;
    public const float RowHeight = 148;
    public const int SidePadding = 48;
    public const int CardRadius = 32;
    public const int ButtonRadius = 30;
    public const int FieldRadius = 26;
    public const int PillRadius = 18;

    public const string PrimaryButton = "PrimaryButton";
    public const string CautionButton = "CautionButton";
    public const string DangerButton = "DangerButton";
    public const string DestructiveFillButton = "DestructiveFillButton";
    public const string QuietButton = "QuietButton";
    public const string AccentQuietButton = "AccentQuietButton";
    public const string RowButton = "RowButton";

    private static readonly Lazy<Fonts> Loaded = new(LoadFonts);

    public static Font Heading => Loaded.Value.Heading;
    public static Font Body => Loaded.Value.Body;
    public static Font BodyStrong => Loaded.Value.BodyStrong;
    public static Font Figures => Loaded.Value.Figures;

    /// <summary>
    /// Reloads the persisted preference from disk and resolves the effective Light/Dark palette against
    /// <c>STS2_APPEARANCE</c> and live iOS System Appearance, syncing UIKit's window override when needed.
    /// Returns true if the active palette changed (or on the first call).
    /// </summary>
    public static bool SyncAppearance(string launcherFolder) =>
        Appearance.SyncFromDisk(launcherFolder, OS.GetEnvironment(LauncherAppearance.EnvOverride), DeviceAppearance.IsSystemDark, DeviceAppearance.SetOverride);

    /// <summary>
    /// Applies a newly saved preference in memory without re-reading disk, syncing UIKit's override when needed.
    /// Returns true if the active palette changed.
    /// </summary>
    public static bool ApplySavedAppearance(LauncherAppearanceMode saved) =>
        Appearance.ApplySaved(saved, OS.GetEnvironment(LauncherAppearance.EnvOverride), DeviceAppearance.IsSystemDark, DeviceAppearance.SetOverride);

    /// <summary>
    /// Polls live iOS System Appearance without touching disk; no-ops while effective mode is Light or Dark.
    /// Returns true only when the active palette flipped.
    /// </summary>
    public static bool PollSystemAppearance() =>
        Appearance.PollSystem(DeviceAppearance.IsSystemDark);

    /// <summary>Device noun for UI prose: "iPad" on iPad form factors, "iPhone" otherwise.</summary>
    public static string DeviceNoun()
    {
        string model = OS.GetModelName() ?? "";
        if (model.Contains("iPad", StringComparison.OrdinalIgnoreCase)) return "iPad";
        Vector2I screen = DisplayServer.ScreenGetSize();
        if (screen.X > 0 && screen.Y > 0)
        {
            float ratio = Math.Max(screen.X, screen.Y) / (float)Math.Min(screen.X, screen.Y);
            if (ratio < 1.55f) return "iPad";
        }
        return "iPhone";
    }

    /// <summary>The theme every launcher control inherits from its root.</summary>
    public static Theme Create()
    {
        var p = Current;
        var theme = new Theme { DefaultFont = Body, DefaultFontSize = BodySize };

        theme.SetColor("font_color", "Label", p.Ink);

        theme.SetTypeVariation(PrimaryButton, "Button");
        theme.SetTypeVariation(CautionButton, "Button");
        theme.SetTypeVariation(DangerButton, "Button");
        theme.SetTypeVariation(DestructiveFillButton, "Button");
        theme.SetTypeVariation(QuietButton, "Button");
        theme.SetTypeVariation(AccentQuietButton, "Button");
        theme.SetTypeVariation(RowButton, "Button");

        StyleButton(theme, "Button", p.SurfaceElevated, Colors.Transparent, p.Ink, ButtonSize, p.SurfaceElevated.Lerp(p.Ink, 0.10f), borderWidth: 0);
        StyleButton(theme, PrimaryButton, p.Accent, Colors.Transparent, p.OnAccent, ButtonSize, p.AccentPressed, borderWidth: 0);
        StyleButton(theme, CautionButton, p.CautionFill, p.CautionBorder, p.CautionText, ButtonSize, p.CautionFill.Lerp(p.CautionBorder, 0.22f), borderWidth: 3);
        StyleButton(theme, DangerButton, p.DestructiveFill, Colors.Transparent, p.DestructiveText, ButtonSize, p.DestructiveFill.Lerp(p.Destructive, 0.18f), borderWidth: 0);
        StyleButton(theme, DestructiveFillButton, p.Destructive, Colors.Transparent, p.OnAccent, ButtonSize, p.DestructivePressed, borderWidth: 0);
        StyleQuiet(theme, QuietButton, p.InkSecondary, p.Ink);
        StyleQuiet(theme, AccentQuietButton, p.Accent, p.AccentPressed);
        StyleRow(theme);

        var field = Box(p.SubSurface, p.Separator, 2, FieldRadius, 32, 20);
        var focused = Box(p.SubSurface, p.Accent, 3, FieldRadius, 32, 20);
        theme.SetStylebox("normal", "LineEdit", field);
        theme.SetStylebox("focus", "LineEdit", focused);
        theme.SetStylebox("read_only", "LineEdit", field);
        theme.SetColor("font_color", "LineEdit", p.Ink);
        theme.SetColor("font_placeholder_color", "LineEdit", p.InkTertiary);
        theme.SetColor("caret_color", "LineEdit", p.Accent);
        theme.SetColor("selection_color", "LineEdit", p.AccentFill);
        theme.SetFontSize("font_size", "LineEdit", BodySize);

        theme.SetStylebox("background", "ProgressBar", Box(p.SurfaceElevated, Colors.Transparent, 0, 9, 0, 0));
        theme.SetStylebox("fill", "ProgressBar", Box(p.Accent, Colors.Transparent, 0, 9, 0, 0));

        // Thin neutral scrollbars matching iOS scroll indicators.
        var scrollEmpty = new StyleBoxEmpty();
        var grabber = Box(p.Separator, Colors.Transparent, 0, 5, 4, 4);
        var grabberHighlight = Box(p.InkTertiary, Colors.Transparent, 0, 5, 4, 4);
        theme.SetStylebox("scroll", "VScrollBar", scrollEmpty);
        theme.SetStylebox("scroll_focus", "VScrollBar", scrollEmpty);
        theme.SetStylebox("grabber", "VScrollBar", grabber);
        theme.SetStylebox("grabber_highlight", "VScrollBar", grabberHighlight);
        theme.SetStylebox("grabber_pressed", "VScrollBar", grabberHighlight);

        var sepLine = new StyleBoxFlat { BgColor = p.Hairline, ContentMarginTop = 1, ContentMarginBottom = 1 };
        theme.SetStylebox("separator", "HSeparator", sepLine);
        theme.SetConstant("separation", "HSeparator", 2);

        return theme;
    }

    public static Label Text(string text, Font font, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    public static Godot.Button MakeButton(string text, string variation, Action pressed)
    {
        var button = new Godot.Button
        {
            Text = text,
            ThemeTypeVariation = variation,
            CustomMinimumSize = new Vector2(0, TouchHeight),
            MouseFilter = Control.MouseFilterEnum.Pass,
            FocusMode = Control.FocusModeEnum.None,
        };
        button.Pressed += pressed;
        return button;
    }

    /// <summary>Borderless iOS inset grouped card surface.</summary>
    public static StyleBoxFlat CardBox(Color? fill = null, Color? border = null, int borderWidth = 0, int radius = CardRadius, int padX = 36, int padY = 28) =>
        Box(fill ?? Surface, border ?? Colors.Transparent, borderWidth, radius, padX, padY);

    public static StyleBoxFlat Box(Color fill, Color border, int borderWidth, int radius, int padX = 28, int padY = 16) => new()
    {
        BgColor = fill,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
        ContentMarginLeft = padX,
        ContentMarginRight = padX,
        ContentMarginTop = padY,
        ContentMarginBottom = padY,
        AntiAliasing = true,
        AntiAliasingSize = 1.5f,
    };

    /// <summary>Falls back to the engine font if bundled fonts did not import.</summary>
    private static Fonts LoadFonts()
    {
        Font Load(string name)
        {
            var font = ResourceLoader.Exists(name) ? ResourceLoader.Load<FontFile>(name) : null;
            if (font == null) GD.PushWarning("Launcher font missing, using the engine's: " + name);
            return font ?? ThemeDB.FallbackFont;
        }
        Font body = Load("res://fonts/AtkinsonHyperlegibleNext.ttf");
        Font figures = Load("res://fonts/AtkinsonHyperlegibleMono.ttf");
        return new Fonts(Weight(body, 700), Weight(body, 400), Weight(body, 650), Weight(figures, 450));
    }

    private static Font Weight(Font font, int weight)
    {
        if (font is not FontFile) return font;
        long tag = TextServerManager.GetPrimaryInterface().NameToTag("wght");
        return new FontVariation { BaseFont = font, VariationOpentype = new Godot.Collections.Dictionary { { tag, weight } } };
    }

    private static void StyleButton(Theme theme, string type, Color fill, Color border, Color text, int size, Color pressedFill, int borderWidth = 0)
    {
        int width = border == Colors.Transparent || border == fill ? 0 : borderWidth;
        var normal = Box(fill, border, width, ButtonRadius, 32, 18);
        var pressed = Box(pressedFill, width == 0 ? Colors.Transparent : border, width, ButtonRadius, 32, 18);
        var disabled = Box(SurfaceElevated, Colors.Transparent, 0, ButtonRadius, 32, 18);
        theme.SetStylebox("normal", type, normal);
        theme.SetStylebox("hover", type, normal);
        theme.SetStylebox("pressed", type, pressed);
        theme.SetStylebox("hover_pressed", type, pressed);
        theme.SetStylebox("disabled", type, disabled);
        theme.SetStylebox("focus", type, new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            theme.SetColor(state, type, text);
        theme.SetColor("font_disabled_color", type, InkTertiary);
        theme.SetFont("font", type, BodyStrong);
        theme.SetFontSize("font_size", type, size);
    }

    private static void StyleQuiet(Theme theme, string type, Color color, Color pressed)
    {
        var none = new StyleBoxEmpty();
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
            theme.SetStylebox(state, type, none);
        foreach (string state in new[] { "font_color", "font_hover_color", "font_focus_color" })
            theme.SetColor(state, type, color);
        theme.SetColor("font_pressed_color", type, pressed);
        theme.SetColor("font_hover_pressed_color", type, pressed);
        theme.SetColor("font_disabled_color", type, InkTertiary);
        theme.SetFont("font", type, BodyStrong);
        theme.SetFontSize("font_size", type, ButtonSize);
    }

    private static void StyleRow(Theme theme)
    {
        StyleBoxFlat Row(Color fill) => new()
        {
            BgColor = fill,
            ContentMarginLeft = 0,
            ContentMarginRight = 0,
            ContentMarginTop = 0,
            ContentMarginBottom = 0,
        };
        theme.SetStylebox("normal", RowButton, Row(Colors.Transparent));
        theme.SetStylebox("hover", RowButton, Row(Colors.Transparent));
        theme.SetStylebox("pressed", RowButton, Row(SurfaceElevated));
        theme.SetStylebox("hover_pressed", RowButton, Row(SurfaceElevated));
        theme.SetStylebox("focus", RowButton, new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            theme.SetColor(state, RowButton, Colors.Transparent);
        theme.SetFont("font", RowButton, BodyStrong);
        theme.SetFontSize("font_size", RowButton, 1);
    }

    private sealed record Fonts(Font Heading, Font Body, Font BodyStrong, Font Figures);
}
