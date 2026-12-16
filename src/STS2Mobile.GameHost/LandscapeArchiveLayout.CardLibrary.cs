using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal sealed partial class LandscapeArchiveLayout
{
    internal const string SidebarScrollName = "LandscapeSidebarScroll";
    private const string SidebarColumnName = "Column";
    private const float SidebarWidth = 288f;
    // 1.45 draws the sidebar's 22 unit labels at 11 points; its rows are then 55 to 61 units (19 to 21 points) tall, as in
    // portrait. The landscape screen is not tall enough for that, so the sidebar scrolls.
    private const float SidebarScale = 1.45f;
    private const float BackButtonGap = 16f;
    // A finger that moves this far scrolls the sidebar instead of pressing what it started on.
    private const float DragThreshold = 20f;

    private readonly HashSet<ulong> _libraries = new();
    private readonly Dictionary<ulong, (Control.MouseFilterEnum Filter, object? Threshold)> _sidebarInput = new();

    /// <summary>
    /// The card library: the sidebar drawn 1.45 times as large in a column that scrolls and ends above the back button, and
    /// the grid starting at the column's edge. The grid's cards keep their size.
    /// </summary>
    private void LayoutCardLibrary(Control screen)
    {
        if (!screen.IsNodeReady()) return;
        var scroll = screen.GetNodeOrNull<ScrollContainer>(SidebarScrollName);
        Control? sidebar = scroll?.GetNodeOrNull<Control>(SidebarColumnName + "/Sidebar") ?? screen.GetNodeOrNull<Control>("Sidebar");
        if (sidebar == null) return;
        if (scroll == null)
        {
            Capture(sidebar);
            scroll = new ScrollContainer
            {
                Name = SidebarScrollName,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                ScrollDeadzone = (int)DragThreshold,
                MouseFilter = Control.MouseFilterEnum.Pass,
            };
            scroll.AddChild(new Control { Name = SidebarColumnName, MouseFilter = Control.MouseFilterEnum.Pass });
            screen.AddChild(scroll);
            screen.MoveChild(scroll, sidebar.GetIndex());
            sidebar.Reparent(scroll.GetNode(SidebarColumnName), keepGlobalTransform: false);
            PassDragsToScroll(sidebar);
            _libraries.Add(screen.GetInstanceId());
        }

        const float k = SidebarScale;
        // The size the text pass raises the sidebar's labels to, known before the sidebar has its scale.
        int readable = (int)MathF.Ceiling(LandscapeLayoutMath.MinReadableFontUnits /
            Math.Max(0.01f, Math.Abs(screen.GetGlobalTransformWithCanvas().Scale.Y) * k));
        float sidebarWidth = SidebarWidthFor(sidebar, readable);
        float columnWidth = sidebarWidth * k;
        // The column ends above the back button, so nothing in it scrolls under the button.
        float viewHeight = Math.Max(1f, Math.Min(screen.Size.Y, BackButtonTop(screen) - BackButtonGap));
        Place(scroll, 0f, 0f, columnWidth, viewHeight);

        if (sidebar.GetNodeOrNull<Control>("MarginContainer") is { } margins)
        {
            // The filters (TopVBox) and the tickboxes (BottomVBox) share the margins, one from the top and one from the
            // bottom, so the sidebar is as tall as both one above the other.
            float content = margins.GetThemeConstant("margin_top") + margins.GetThemeConstant("margin_bottom") + BackButtonGap
                + (margins.GetNodeOrNull<Control>("TopVBox")?.GetCombinedMinimumSize().Y ?? 0f)
                + (margins.GetNodeOrNull<Control>("BottomVBox")?.GetCombinedMinimumSize().Y ?? 0f);
            float height = Math.Max(viewHeight / k, content);
            Place(sidebar, 0f, 0f, sidebarWidth, height);
            if (sidebar.PivotOffset != Vector2.Zero) sidebar.PivotOffset = Vector2.Zero;
            if (sidebar.Scale != new Vector2(k, k)) sidebar.Scale = new Vector2(k, k);
            var column = scroll.GetNode<Control>(SidebarColumnName);
            var columnSize = new Vector2(columnWidth, height * k);
            if (column.CustomMinimumSize != columnSize) column.CustomMinimumSize = columnSize;
        }

        float shift = columnWidth - SidebarWidth;
        if (screen.GetNodeOrNull<Control>("CardGrid") is { } grid)
        {
            float left = Capture(grid).InitialOffsetLeft + shift;
            if (MathF.Abs(grid.OffsetLeft - left) > 0.5f)
            {
                grid.OffsetLeft = left;
                // The grid works out its columns from its width when it lays its cards out again.
                grid.GetType().GetField("_needsReinit", InstAll)?.SetValue(grid, true);
            }
        }
        if (screen.GetNodeOrNull<Control>("NoResultsLabel") is { } noResults)
        {
            float left = Capture(noResults).InitialOffsetLeft + shift;
            if (MathF.Abs(noResults.OffsetLeft - left) > 0.5f) noResults.OffsetLeft = left;
        }
    }

    /// <summary>
    /// The game's 288 units, or wider where a tickbox label needs it at its font size (Japanese "View Upgrades" at 11 pt):
    /// the label starts right of its box and reaches a few units past its row, inside the sidebar's margins. The labels
    /// shrink their text to fit until the text pass stops them, so the width is measured at no less than
    /// <paramref name="readable"/>, or it would change once that pass runs and the grid would lay its cards out again.
    /// </summary>
    private static float SidebarWidthFor(Control sidebar, int readable)
    {
        float width = SidebarWidth;
        if (sidebar.GetNodeOrNull<Control>("MarginContainer") is not { } margins ||
            margins.GetNodeOrNull<Control>("BottomVBox") is not { } rows) return width;
        float sides = margins.GetThemeConstant("margin_left") + margins.GetThemeConstant("margin_right");
        foreach (Node row in rows.GetChildren())
        {
            if (row.GetNodeOrNull<Label>("Label") is not { } label || !label.IsVisibleInTree() ||
                label.GetThemeFont("font") is not { } font) continue;
            int size = Math.Max(readable, label.GetThemeFontSize("font_size"));
            float text = font.GetStringSize(label.Text, HorizontalAlignment.Left, -1, size).X;
            width = Math.Max(width, MathF.Ceiling(text + label.OffsetLeft - label.OffsetRight + sides));
        }
        return width;
    }

    /// <summary>The back button's top in the screen's units, from the place the game slides it to.</summary>
    private static float BackButtonTop(Control screen)
    {
        if (screen.GetNodeOrNull<Control>("BackButton") is not { } back ||
            back.GetType().GetField("_showPos", InstAll)?.GetValue(back) is not Vector2 show) return screen.Size.Y;
        return show.Y - screen.GlobalPosition.Y;
    }

    /// <summary>
    /// The sidebar's buttons let a drag through to the column, and a press that moves past the threshold is not a click
    /// (the game's buttons check that distance themselves once it is set).
    /// </summary>
    private void PassDragsToScroll(Control sidebar)
    {
        foreach (Control control in sidebar.FindChildren("*", "", recursive: true, owned: false).OfType<Control>().Prepend(sidebar))
        {
            if (control.MouseFilter != Control.MouseFilterEnum.Stop) continue;
            var threshold = control.GetType().GetField("_ignoreDragThreshold", InstAll);
            _sidebarInput[control.GetInstanceId()] = (control.MouseFilter, threshold?.GetValue(control));
            control.MouseFilter = Control.MouseFilterEnum.Pass;
            threshold?.SetValue(control, DragThreshold);
        }
    }

    private void RestoreCardLibraries()
    {
        foreach (ulong id in _libraries)
        {
            if (GodotObject.InstanceFromId(id) is not Control screen || !GodotObject.IsInstanceValid(screen)) continue;
            if (screen.GetNodeOrNull<ScrollContainer>(SidebarScrollName) is not { } scroll) continue;
            if (scroll.GetNodeOrNull<Control>(SidebarColumnName + "/Sidebar") is { } sidebar)
            {
                sidebar.Reparent(screen, keepGlobalTransform: false);
                screen.MoveChild(sidebar, scroll.GetIndex());
            }
            screen.RemoveChild(scroll);
            scroll.QueueFree();
            if (screen.GetNodeOrNull<Control>("CardGrid") is { } grid)
                grid.GetType().GetField("_needsReinit", InstAll)?.SetValue(grid, true);
        }
        _libraries.Clear();
        foreach ((ulong id, (Control.MouseFilterEnum filter, object? threshold)) in _sidebarInput)
        {
            if (GodotObject.InstanceFromId(id) is not Control control || !GodotObject.IsInstanceValid(control)) continue;
            control.MouseFilter = filter;
            if (threshold != null) control.GetType().GetField("_ignoreDragThreshold", InstAll)?.SetValue(control, threshold);
        }
        _sidebarInput.Clear();
    }

    private void PruneCardLibraries()
    {
        _libraries.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _sidebarInput.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _sidebarInput.Remove(id);
    }

    /// <summary>Puts a control at a box measured from its parent's top left corner.</summary>
    private void Place(Control control, float left, float top, float width, float height)
    {
        Capture(control);
        if (control.AnchorLeft != 0f || control.AnchorTop != 0f || control.AnchorRight != 0f || control.AnchorBottom != 0f)
        {
            control.AnchorLeft = 0f;
            control.AnchorTop = 0f;
            control.AnchorRight = 0f;
            control.AnchorBottom = 0f;
        }
        if (MathF.Abs(control.OffsetLeft - left) > 0.5f) control.OffsetLeft = left;
        if (MathF.Abs(control.OffsetTop - top) > 0.5f) control.OffsetTop = top;
        if (MathF.Abs(control.OffsetRight - (left + width)) > 0.5f) control.OffsetRight = left + width;
        if (MathF.Abs(control.OffsetBottom - (top + height)) > 0.5f) control.OffsetBottom = top + height;
    }
}
