using System;
using Godot;

namespace STS2Mobile.GameHost;

internal static partial class PortraitSubmenuLayout
{
    internal const string ModeScrollName = "PortraitModeScroll";
    private static readonly string[] ModeButtons = ["StandardButton", "DailyButton", "BlitzButton", "DreadButton", "CustomRunButton"];

    private static void LayoutModeChooser(Control screen, float width, float height, Action<Control> capture)
    {
        if (!screen.IsNodeReady()) return;
        var scroll = screen.GetNodeOrNull<ScrollContainer>(ModeScrollName);
        if (scroll == null)
        {
            scroll = new ScrollContainer
            {
                Name = ModeScrollName,
                Visible = false,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                ScrollDeadzone = 20,
                FollowFocus = true,
            };
            var column = new VBoxContainer
            {
                Name = "Modes",
                MouseFilter = Control.MouseFilterEnum.Pass,
                Alignment = BoxContainer.AlignmentMode.Center,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            };
            column.AddThemeConstantOverride("separation", 12);
            scroll.AddChild(column);
            screen.AddChild(scroll);
            if (screen.GetNodeOrNull<Control>("BackButton") is { } back) screen.MoveChild(scroll, back.GetIndex());
        }

        var modes = scroll.GetNode<VBoxContainer>("Modes");
        if (!scroll.Visible)
        {
            Node nativeParent = screen.GetNodeOrNull<Node>("ButtonContainer") ?? screen;
            foreach (string name in ModeButtons)
            {
                if (nativeParent.GetNodeOrNull<Control>(name) is not { } button) continue;
                capture(button);
                MoveKept(button, modes);
                button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                SetKept(button, "mouse_filter", (int)Control.MouseFilterEnum.Pass);
                SetKept(button, "_ignoreDragThreshold", 20f);
                if (button.GetNodeOrNull<TextureRect>("BgPanel") is { } panel)
                {
                    capture(panel);
                    panel.CustomMinimumSize = Vector2.Zero;
                    SetKept(panel, "rotation", -Mathf.Pi / 2f);
                }
                if (button.GetNodeOrNull<Label>("Title") is { } title)
                {
                    SetKept(title, "AutoSizeEnabled", false);
                    SetKept(title, "theme_override_font_sizes/font_size", 42);
                    SetKept(title, "autowrap_mode", (int)TextServer.AutowrapMode.WordSmart);
                    SetKept(title, "horizontal_alignment", (int)HorizontalAlignment.Left);
                }
                if (button.GetNodeOrNull<RichTextLabel>("Description") is { } body)
                {
                    SetKept(body, "AutoSizeEnabled", false);
                    SetKept(body, "theme_override_font_sizes/normal_font_size", 32);
                    SetKept(body, "horizontal_alignment", (int)HorizontalAlignment.Left);
                    SetKept(body, "vertical_alignment", (int)VerticalAlignment.Top);
                }
            }
            scroll.ScrollVertical = 0;
            SetKept(scroll, "visible", true);
        }

        Rect2 area = PortraitMenuLayout.ModeArea(screen, new Rect2(0f, 0f, width, height));
        float bottom = Math.Min(area.End.Y, BackButtonTop(screen, height - CornerButtonsTop) - 30f);
        float top = area.Position.Y + 12f;
        Place(scroll, area.Position.X + 24f, top, area.Size.X - 48f, Math.Max(1f, bottom - top), capture);
        foreach (Node child in modes.GetChildren())
        {
            if (child is Control { Visible: true } button)
                LayoutModeRow(button, modes.Size.X > 1f ? modes.Size.X : area.Size.X - 48f, capture);
        }
    }

    private static void LayoutModeRow(Control button, float width, Action<Control> capture)
    {
        if (button.GetNodeOrNull<Label>("Title") is not { } title ||
            button.GetNodeOrNull<RichTextLabel>("Description") is not { } body) return;
        const float textLeft = 270f;
        float textWidth = Math.Max(1f, width - textLeft - 42f);
        // Measure the localized copy at the column width. A long entry grows instead of shrinking its text.
        if (Math.Abs(title.Size.X - textWidth) > 0.5f) Place(title, textLeft, 0f, textWidth, 55f, capture);
        if (Math.Abs(body.Size.X - textWidth) > 0.5f) Place(body, textLeft, 0f, textWidth, 70f, capture);
        float titleHeight = title.GetMinimumSize().Y;
        float bodyHeight = body.GetContentHeight() + 4f;
        float copyHeight = titleHeight + 8f + bodyHeight;
        float rowHeight = Math.Max(248f, copyHeight + 68f);
        button.CustomMinimumSize = new Vector2(0f, rowHeight);
        button.PivotOffset = new Vector2(width / 2f, rowHeight / 2f);
        Place(button.GetNodeOrNull<Control>("BgPanel"), 8f, rowHeight - 5f, rowHeight - 10f, width - 16f, capture);
        float copyTop = (rowHeight - copyHeight) / 2f;
        Place(title, textLeft, copyTop, textWidth, titleHeight, capture);
        Place(body, textLeft, copyTop + titleHeight + 8f, textWidth, bodyHeight, capture);

        float artTop = (rowHeight - 164f) / 2f;
        if (button.GetNodeOrNull<Control>("SubmenuPortrait") is { } portrait)
        {
            capture(portrait);
            // The portrait's frame and lock have fixed offsets in the original 252 by 192 illustration.
            portrait.Scale = new Vector2(0.84f, 0.84f);
            Place(portrait, 34f, artTop, 252f, 192f, capture);
        }
        else
        {
            Place(button.GetNodeOrNull<Control>("Icon"), 34f, artTop, 216f, 164f, capture);
            Place(button.GetNodeOrNull<Control>("Lock"), 34f, artTop, 216f, 164f, capture);
        }
    }
}
