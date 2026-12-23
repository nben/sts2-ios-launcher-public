using System;
using Godot;

namespace STS2Mobile.GameHost;

internal static partial class PortraitSubmenuLayout
{
    public const string CardLibraryTypeName = Ns + "CardLibrary.NCardLibrary";

    /// <summary>The card grid already fits at the canvas's width, two cards to a row.</summary>
    public const float CardLibraryDesignWidth = 1080f;

    // The desktop sidebar is 288 units wide: its widest parts (the four pool filters a row, 64 each, and the five cost
    // boxes) fill the 256 between its 16 unit margins, so it is drawn larger as a whole rather than spread wider.
    private const float CardLibrarySidebarWidth = 288f;
    // At 1.5 the sidebar uses 432 units, leaving 648 for two cards.
    private const float CardLibrarySidebarScale = 1.5f;
    // The grid's scroll area (desktop: 50 in from the left, 150 from the right, with the scrollbar 100 to 50 from the right)
    // is 582 wide here: two 240 unit cards with 40 between need 520 and three need 800, so it stays two to a row, 31 units
    // each side for a card that grows when touched. The scrollbar moves to the right margin, inside the screen.
    private const float CardLibraryScrollLeft = 4f;
    private const float CardLibraryScrollRight = 62f;
    private const float CardLibraryScrollbarLeft = 58f;
    private const float CardLibraryScrollbarRight = 8f;
    // Space between the sidebar's modules (search, pools, type, rarity, cost, A - Z), in the sidebar's own units.
    private const int CardLibraryModuleGap = 8;

    /// <summary>
    /// The card library: the sidebar's filters and sort buttons drawn 1.5 times as large, over the height the desktop
    /// layout left empty. The sidebar keeps its 288 unit inner layout and is scaled as a whole (drawn 432 wide, the full
    /// height); its bottom tickboxes (Multiplayer Cards, View Stats, View Upgrades) end above the back button instead of
    /// under it. The grid starts at the sidebar's new edge with a wider scroll area, so it keeps two cards to a row.
    /// </summary>
    private static void LayoutCardLibrary(Control screen, float h, Action<Control> capture)
    {
        const float k = CardLibrarySidebarScale;
        float sidebarWidth = CardLibrarySidebarWidth * k;

        if (screen.GetNodeOrNull<Control>("Sidebar") is { } sidebar)
        {
            Place(sidebar, 0f, 0f, CardLibrarySidebarWidth, h / k, capture);
            if (sidebar.PivotOffset != Vector2.Zero) sidebar.PivotOffset = Vector2.Zero;
            var scale = new Vector2(k, k);
            if (sidebar.Scale != scale) sidebar.Scale = scale;
            if (sidebar.GetNodeOrNull<Control>("MarginContainer") is { } margins)
            {
                float bottom = BackButtonTop(screen, h - CornerButtonsTop) - Gap;
                SetConstant(margins, "margin_bottom", (int)MathF.Ceiling((h - bottom) / k));
                if (margins.GetNodeOrNull<Control>("TopVBox") is { } top)
                {
                    SetConstant(top, "separation", CardLibraryModuleGap);
                    float toggles = margins.GetNodeOrNull<Control>("BottomVBox")?.GetCombinedMinimumSize().Y ?? 0f;
                    LayoutFilterColumn(top, bottom / k - margins.GetThemeConstant("margin_top") - toggles, capture);
                }
            }
        }

        if (screen.GetNodeOrNull<Control>("CardGrid") is { } grid)
        {
            // The grid keeps the desktop's anchors (the whole screen) and only its left edge moves; its resize asks it to
            // lay the cards out again.
            capture(grid);
            if (MathF.Abs(grid.OffsetLeft - sidebarWidth) > 0.5f) grid.OffsetLeft = sidebarWidth;
            if (grid.GetNodeOrNull<Control>("ScrollContainer") is { } scroll)
            {
                // The grid works out its columns from the scroll area's width and sets the area's size itself after laying
                // out (deferred, with the width it had then), so the edges are held every frame and a change relays it.
                capture(scroll);
                bool changed = false;
                if (MathF.Abs(scroll.OffsetLeft - CardLibraryScrollLeft) > 0.5f)
                {
                    scroll.OffsetLeft = CardLibraryScrollLeft;
                    changed = true;
                }
                if (MathF.Abs(scroll.OffsetRight + CardLibraryScrollRight) > 0.5f)
                {
                    scroll.OffsetRight = -CardLibraryScrollRight;
                    changed = true;
                }
                if (changed) Field(grid, "_needsReinit")?.SetValue(grid, true);
            }
            if (grid.GetNodeOrNull<Control>("Scrollbar") is { } scrollbar)
            {
                capture(scrollbar);
                if (MathF.Abs(scrollbar.OffsetLeft + CardLibraryScrollbarLeft) > 0.5f) scrollbar.OffsetLeft = -CardLibraryScrollbarLeft;
                if (MathF.Abs(scrollbar.OffsetRight + CardLibraryScrollbarRight) > 0.5f) scrollbar.OffsetRight = -CardLibraryScrollbarRight;
            }
        }

        // "No cards found." is centred over the grid (desktop: 285 from the left, the sidebar's edge less 3).
        if (screen.GetNodeOrNull<Control>("NoResultsLabel") is { } noResults)
        {
            capture(noResults);
            if (MathF.Abs(noResults.OffsetLeft - (sidebarWidth - 3f)) > 0.5f) noResults.OffsetLeft = sidebarWidth - 3f;
        }

        // A spacing constant the snapshot holds (margins, separation): captured before the first change, then set only
        // when it differs.
        void SetConstant(Control? control, string name, int value)
        {
            if (control == null) return;
            if (control.HasThemeConstantOverride(name) && control.GetThemeConstant(name) == value) return;
            capture(control);
            control.AddThemeConstantOverride(name, value);
        }
    }

    private static void LayoutFilterColumn(Control top, float room, Action<Control> capture)
    {
        if (top.GetNodeOrNull<Control>("SearchBar") is not { } search || !top.IsNodeReady()) return;
        var scroll = top.GetNodeOrNull<ScrollContainer>("FilterScroll");
        if (scroll == null)
        {
            scroll = new ScrollContainer
            {
                Name = "FilterScroll", Visible = false, FollowFocus = true, ScrollDeadzone = 20,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            var filters = new VBoxContainer { Name = "Filters", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            filters.AddThemeConstantOverride("separation", CardLibraryModuleGap);
            scroll.AddChild(filters);
            top.AddChild(scroll);
        }
        if (!scroll.Visible)
        {
            var column = scroll.GetNode<Control>("Filters");
            foreach (Node child in top.GetChildren())
                if (child != search && child != scroll) MoveKept(child, column);
            foreach (Node child in column.FindChildren("*", "", recursive: true, owned: false))
            {
                if (child is not Control { MouseFilter: Control.MouseFilterEnum.Stop } button) continue;
                SetKept(button, "mouse_filter", (int)Control.MouseFilterEnum.Pass);
                if (button.Get("_ignoreDragThreshold").VariantType == Variant.Type.Float)
                    SetKept(button, "_ignoreDragThreshold", 20f);
            }
            SetKept(scroll, "visible", true);
            scroll.ScrollVertical = 0;
            SpaceRarityRows(column, MathF.Ceiling(PortraitBands.MinTarget / CardLibrarySidebarScale), capture);
        }
        float height = Math.Max(1f, room - search.GetCombinedMinimumSize().Y - 2f * CardLibraryModuleGap);
        if (MathF.Abs(scroll.CustomMinimumSize.Y - height) > 0.5f) scroll.CustomMinimumSize = new Vector2(0f, height);
    }

    internal static void SpaceRarityRows(Control filters, float height, Action<Control> capture)
    {
        if (filters.GetNodeOrNull<Control>("RarityModule/RarityToggler") is { } rows)
            SpaceTickboxes(rows, height, capture);
    }

    internal static void SpaceTickboxes(Control rows, float height, Action<Control> capture)
    {
        foreach (Node child in rows.GetChildren())
        {
            if (child is not Control row || row.CustomMinimumSize.Y == height) continue;
            capture(row);
            row.CustomMinimumSize = new Vector2(row.CustomMinimumSize.X, height);
        }
    }
}
