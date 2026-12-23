using System;
using Godot;

namespace STS2Mobile.GameHost;

internal static class AncientOptionLayout
{
    public static void SeparateRows(Node? column, Func<Control, PortraitControlSnapshot> capture)
    {
        if (column is not VBoxContainer options || options.GetThemeConstant("separation") >= 0) return;
        // Content positions this column after the options have been added.
        capture(options).ThemeOnly = true;
        options.AddThemeConstantOverride("separation", 0);
    }

    public static void Fit(Control option, RichTextLabel text, float width, float height, Func<Control, PortraitControlSnapshot> capture)
    {
        if (option.GetNodeOrNull<Control>("HBoxContainer") is not { } row) return;
        SeparateRows(option.GetParent(), capture);
        PortraitControlSnapshot original = capture(option);
        PortraitControlSnapshot box = capture(row);
        capture(text);
        // Leave the relic and its spacer at their native sizes. Inline symbols can make a line taller than the font.
        float textWidth = width - 128f;
        text.CustomMinimumSize = new Vector2(textWidth, height - 26f);
        text.Size = new Vector2(textWidth, text.Size.Y);
        // VBoxContainer advances by whole units. A fractional minimum would overlap the next touch area.
        float rowHeight = MathF.Ceiling(Math.Max(height, text.GetContentHeight() + 30f));
        float grow = rowHeight - original.InitialCustomMinimumSize.Y;
        option.CustomMinimumSize = new Vector2(width, rowHeight);
        row.OffsetRight = box.InitialOffsetRight + width - original.InitialCustomMinimumSize.X;
        row.OffsetBottom = box.InitialOffsetBottom + grow;
        foreach (string name in new[] { "Outline", "RedFlash", "BlueFlash" })
        {
            if (option.GetNodeOrNull<Control>(name) is not { } frame) continue;
            PortraitControlSnapshot snap = capture(frame);
            frame.OffsetTop = snap.InitialOffsetTop - grow / 2f;
            frame.OffsetBottom = snap.InitialOffsetBottom + grow / 2f;
        }
    }

    public static void FitWrappedRows(Control content, Func<Control, PortraitControlSnapshot> capture)
    {
        if (content.GetNodeOrNull<Control>("OptionsContainer") is not { } options) return;
        foreach (Node child in options.GetChildren())
        {
            if (child is not Control { Visible: true } option || option.GetNodeOrNull<RichTextLabel>("%Text") is not { } text) continue;
            if (text.GetContentHeight() + 4f <= text.Size.Y) continue;
            Fit(option, text, option.CustomMinimumSize.X, option.CustomMinimumSize.Y, capture);
        }
    }
}
