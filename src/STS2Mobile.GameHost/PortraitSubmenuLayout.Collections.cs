using System;
using Godot;

namespace STS2Mobile.GameHost;

internal static partial class PortraitSubmenuLayout
{
    internal const string RelicCollectionTypeName = Ns + "RelicCollection.NRelicCollection";
    internal const string PotionLabTypeName = Ns + "PotionLab.NPotionLab";

    private static void LayoutCollection(Control screen, bool relics, Action<Control> capture)
    {
        if (screen.GetNodeOrNull<Control>("ScreenContents") is not { } view || !screen.IsNodeReady()) return;
        float bottom = BackButtonTop(screen, screen.Size.Y - CornerButtonsTop);
        Place(view, 0f, 0f, screen.Size.X, Math.Max(1f, bottom - Gap), capture);
        view.ClipContents = true;
        if (view.GetNodeOrNull<Control>(relics ? "Content/Relics" : "Content/PotionsContainer") is not { } categories) return;
        foreach (Node category in categories.GetChildren())
        {
            if (category.GetNodeOrNull<RichTextLabel>(relics ? "HBoxContainer/Header" : "Header") is not { } header ||
                header.GetThemeFontSize("normal_font_size") == 32) continue;
            SetKept(header, "autowrap_mode", (int)TextServer.AutowrapMode.WordSmart);
            SetKept(header, "size_flags_horizontal", (int)Control.SizeFlags.ExpandFill);
            SetKept(header, "fit_content", true);
            foreach (string font in LandscapeSafeArea.RichFontSizeNames)
                SetKept(header, "theme_override_font_sizes/" + font, 32);
        }
        if (relics) LayoutRelicEntries(categories, 96f, PortraitBands.MinTarget, capture);
    }

    internal static void LayoutRelicEntries(Control categories, float width, float height, Action<Control> capture)
    {
        // The game wires directional navigation from each grid's column count when it loads the entries.
        var size = new Vector2(width, height);
        foreach (Node category in categories.GetChildren())
        {
            if (category.GetNodeOrNull<GridContainer>("MarginContainer/RelicsContainer") is not { } grid ||
                grid.GetChildCount() == 0 || grid.GetChild<Control>(grid.GetChildCount() - 1).CustomMinimumSize == size) continue;
            capture(grid);
            grid.AddThemeConstantOverride("h_separation", 4);
            grid.AddThemeConstantOverride("v_separation", 6);
            foreach (Node child in grid.GetChildren())
            {
                if (child is not Control entry || entry.IsQueuedForDeletion()) continue;
                capture(entry);
                entry.CustomMinimumSize = size;
            }
        }
    }
}
