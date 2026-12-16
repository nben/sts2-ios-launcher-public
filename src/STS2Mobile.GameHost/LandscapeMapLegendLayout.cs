using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Phone-sized landscape Spire Map layout: replaces the always-open legend sidebar with a collapsible
/// Legend drawer matching portrait so the map fills the screen, enlarges map room nodes with
/// non-overlapping touch hit pads, and keeps drawing tools and Back clear of the notch and Home indicator.
/// </summary>
internal sealed class LandscapeMapLegendLayout
{
    public const string LegendPillName = "LandscapeLegendPill";
    private const int LegendPillFontSize = 32;
    private const float DrawingToolsScale = LandscapeLayoutMath.MinTarget / 60f;

    private static readonly Color PillFillColor = new(24f / 255f, 37f / 255f, 45f / 255f, 0.94f);
    private static readonly Color PillBorderColor = new(118f / 255f, 146f / 255f, 162f / 255f, 0.9f);
    private static readonly Color PillTextColor = new(239f / 255f, 200f / 255f, 81f / 255f, 1f);

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, (ulong First, int Count)> _pointLayouts = new();
    private readonly HashSet<ulong> _scaledPoints = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _fontSizes = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _richFontSizes = new();
    private readonly Dictionary<ulong, (int Min, int Max)> _fontLimits = new();
    private ulong _mapId;
    private bool _legendOpen;
    private bool _wasMapVisible;
    private (ulong Id, TextureRect.StretchModeEnum Mode)? _legendStretch;

    public static Button? LegendPill(Control map) =>
        map.GetNodeOrNull<Button>(LegendPillName) is { } pill && GodotObject.IsInstanceValid(pill) ? pill : null;

    public void Track(Node node)
    {
        if (node is Control map && map.GetType().FullName == PortraitBetweenLayout.MapScreenTypeName)
            _mapId = map.GetInstanceId();
    }

    public void Apply(Window root)
    {
        if (_mapId == 0 || GodotObject.InstanceFromId(_mapId) is not Control map ||
            !GodotObject.IsInstanceValid(map) || !map.IsInsideTree())
            return;
        if (map.Size.X <= map.Size.Y) return;
        ApplyMap(map, LandscapeSafeArea.Measure(root));
    }

    public void OnProcessFrame(Window root)
    {
        if (_mapId == 0 || GodotObject.InstanceFromId(_mapId) is not Control map ||
            !GodotObject.IsInstanceValid(map) || !map.IsInsideTree())
            return;

        bool visible = map.IsVisibleInTree();
        if (!visible)
        {
            if (_wasMapVisible)
            {
                _wasMapVisible = false;
                _legendOpen = false;
            }
            return;
        }
        if (!_wasMapVisible)
        {
            _wasMapVisible = true;
            _legendOpen = false;
        }
        if (map.Size.X <= map.Size.Y) return;
        ApplyMap(map, LandscapeSafeArea.Measure(root));
    }

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontSizes(_fontSizes);
        LandscapeSafeArea.RestoreRichFontSizes(_richFontSizes);
        LandscapeSafeArea.RestoreFontLimits(_fontLimits);

        foreach (ulong id in _scaledPoints)
            if (GodotObject.InstanceFromId(id) is Control point && GodotObject.IsInstanceValid(point))
                point.Scale = Vector2.One;
        _scaledPoints.Clear();
        _pointLayouts.Clear();

        if (_mapId != 0 && GodotObject.InstanceFromId(_mapId) is Control map && GodotObject.IsInstanceValid(map))
        {
            if (map.GetNodeOrNull<Button>(LegendPillName) is { } pill)
                pill.Visible = false;
        }

        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();
        if (_legendStretch is { } stretch && GodotObject.InstanceFromId(stretch.Id) is TextureRect parchment && GodotObject.IsInstanceValid(parchment))
            parchment.StretchMode = stretch.Mode;
        _legendStretch = null;
        _legendOpen = false;
        _wasMapVisible = false;
    }

    public void Detach()
    {
        Restore();
        _mapId = 0;
    }

    public void PruneDead()
    {
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        _scaledPoints.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _hitTargets.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _hitHolders.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _fontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _fontSizes.Remove(id);
        foreach (ulong id in _richFontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _richFontSizes.Remove(id);
        foreach (ulong id in _fontLimits.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _fontLimits.Remove(id);
        foreach (ulong id in _pointLayouts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _pointLayouts.Remove(id);
        if (_mapId != 0 && !GodotObject.IsInstanceIdValid(_mapId)) _mapId = 0;
    }

    private void ApplyMap(Control map, LandscapeSafeBounds safe)
    {
        if (map.GetNodeOrNull<Control>("%MapLegend") is { } legend && legend.Size.X > 0f)
        {
            PortraitControlSnapshot legendSnap = Capture(legend, captureVisible: true);
            float legendHeight = legendSnap.InitialOffsetBottom - legendSnap.InitialOffsetTop;
            LandscapeMapLegendMetrics metrics = LandscapeLayoutMath.ComputeMapLegend(
                safe, LandscapeLayoutMath.TopBarHeight, legend.Size.X, legendHeight);

            Button pill = EnsureLegendPill(map);
            pill.Visible = true;
            pill.Size = new Vector2(metrics.PillWidth, metrics.PillHeight);
            pill.Position = new Vector2(metrics.PillX, metrics.PillY);
            LandscapeSafeArea.EnsureHitPad(pill, metrics.PillWidth, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);

            legend.Visible = _legendOpen;
            if (_legendOpen)
            {
                legend.PivotOffset = Vector2.Zero;
                legend.Scale = Vector2.One * metrics.DrawerScale;
                legend.Position = new Vector2(metrics.DrawerX, metrics.DrawerY);
                SpreadLegendRows(legend, metrics, legendHeight, safe);
                if (legend.Modulate.A < 0.99f)
                    legend.Modulate = new Color(legend.Modulate.R, legend.Modulate.G, legend.Modulate.B, 1f);
            }
        }

        UpdateMapPoints(map);
        MapRouteContrast.Apply(map);

        if (map.GetNodeOrNull<Control>("%DrawingTools") is { } tools && tools.IsVisibleInTree())
        {
            Capture(tools, captureVisible: false);
            tools.PivotOffset = new Vector2(0f, tools.Size.Y);
            tools.Scale = Vector2.One * DrawingToolsScale;
            float targetX = safe.Left + 20f;
            float targetY = safe.Bottom - 16f - tools.Size.Y;
            if (tools.GlobalPosition.DistanceSquaredTo(new Vector2(targetX, targetY)) > 1f)
                tools.GlobalPosition = new Vector2(targetX, targetY);
        }

        if (map.GetNodeOrNull<Control>("%ShareButton") is { } share && share.IsVisibleInTree())
        {
            LandscapeSafeArea.EnsureHitPad(share, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            // A longer word than "Share" widens the button to the left, away from the screen's corner.
            if (share.GetNodeOrNull<Control>("%Label") is { } shareLabel)
                LandscapeSafeArea.EnsureReadableLabel(shareLabel, _fontSizes, _richFontSizes, _fontLimits);
        }

        if (map.GetNodeOrNull<Control>("Back") is { } back && back.IsVisibleInTree())
        {
            LandscapeSafeArea.EnsureHitPad(back, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            Rect2 rect = back.GetGlobalRect();
            if (rect.Position.X < safe.Left + 8f || rect.End.Y > safe.Bottom - 8f)
            {
                Capture(back, captureVisible: false);
                float dx = Math.Max(0f, (safe.Left + 8f) - rect.Position.X);
                float dy = Math.Min(0f, (safe.Bottom - 8f) - rect.End.Y);
                back.GlobalPosition += new Vector2(dx, dy);
            }
        }
    }

    private void UpdateMapPoints(Control map)
    {
        if (map.GetNodeOrNull<Control>("TheMap/Points") is not { } points) return;
        int count = points.GetChildCount();
        ulong first = count > 0 ? points.GetChild(0).GetInstanceId() : 0;
        ulong id = map.GetInstanceId();
        if (_pointLayouts.TryGetValue(id, out (ulong First, int Count) known) && known.First == first && known.Count == count)
            return;
        _pointLayouts[id] = (first, count);

        var rooms = new List<Control>();
        var obstacles = new List<(float Left, float Top, float Right, float Bottom)>();
        foreach (Control point in points.GetChildren().OfType<Control>())
        {
            if (point.IsQueuedForDeletion()) continue;
            string name = point.GetType().Name;
            if (name == "NNormalMapPoint") rooms.Add(point);
            else if (name.EndsWith("MapPoint", StringComparison.Ordinal))
            {
                Rect2 r = point.GetRect();
                obstacles.Add((r.Position.X, r.Position.Y, r.End.X, r.End.Y));
            }
        }

        var centres = rooms.Select(p =>
        {
            Vector2 c = p.Position + p.PivotOffset;
            return (c.X, c.Y);
        }).ToList();

        for (int i = 0; i < rooms.Count; i++)
        {
            Control point = rooms[i];
            float half = LandscapeLayoutMath.ComputeMapNodeHitHalf(centres[i], centres, i, obstacles, LandscapeLayoutMath.MinTarget);
            point.Scale = Vector2.One * LandscapeLayoutMath.MapPointScale;
            _scaledPoints.Add(point.GetInstanceId());
            if (half * 2f > Math.Max(point.Size.X, point.Size.Y) * LandscapeLayoutMath.MapPointScale + 1f)
                LandscapeSafeArea.EnsureHitPad(point, half * 2f, half * 2f, _hitTargets, _hitHolders);
        }
    }

    private Button EnsureLegendPill(Control map)
    {
        if (map.GetNodeOrNull<Button>(LegendPillName) is { } existing) return existing;
        var style = new StyleBoxFlat
        {
            BgColor = PillFillColor,
            BorderColor = PillBorderColor,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 56, CornerRadiusTopRight = 56, CornerRadiusBottomLeft = 56, CornerRadiusBottomRight = 56,
        };
        var pill = new Button
        {
            Name = LegendPillName,
            CustomMinimumSize = new Vector2(LandscapeLayoutMath.MapLegendPillWidth, LandscapeLayoutMath.MapLegendPillHeight),
            Size = new Vector2(LandscapeLayoutMath.MapLegendPillWidth, LandscapeLayoutMath.MapLegendPillHeight),
            FocusMode = Control.FocusModeEnum.None,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        foreach (string state in new[] { "normal", "hover", "pressed", "focus", "disabled" })
            pill.AddThemeStyleboxOverride(state, style);

        string header = map.GetNodeOrNull<Label>("MapLegend/Header")?.Text ?? "Legend";
        var label = new Label
        {
            Name = "PillLabel",
            Text = header + " ?",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        label.AddThemeColorOverride("font_color", PillTextColor);
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.65f));
        label.AddThemeConstantOverride("outline_size", 8);
        label.AddThemeFontSizeOverride("font_size", LegendPillFontSize);
        if (ResourceLoader.Exists("res://themes/kreon_bold_glyph_space_one.tres") &&
            ResourceLoader.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres") is { } kreon)
            label.AddThemeFontOverride("font", kreon);
        pill.AddChild(label);
        pill.Pressed += () =>
        {
            _legendOpen = !_legendOpen;
            PhoneHaptics.LightTap();
        };
        map.AddChild(pill);
        return pill;
    }

    /// <summary>
    /// Holding a Legend row highlights its rooms. The rows touch each other, so they grow into the free height under the
    /// drawer, and the parchment behind them stretches to match.
    /// </summary>
    private void SpreadLegendRows(Control legend, LandscapeMapLegendMetrics metrics, float legendHeight, LandscapeSafeBounds safe)
    {
        if (legend.GetNodeOrNull<Control>("LegendItems") is not { } items) return;
        Control[] rows = items.GetChildren().OfType<Control>().Where(row => row.Visible).ToArray();
        if (rows.Length == 0) return;
        float baseHeight = Capture(rows[0], captureVisible: false).InitialCustomMinimumSize.Y;
        float rowHeight = LandscapeLayoutMath.ComputeMapLegendRowHeight(metrics, legendHeight, baseHeight, rows.Length, safe.Bottom);
        foreach (Control row in rows)
        {
            PortraitControlSnapshot rowSnap = Capture(row, captureVisible: false);
            row.CustomMinimumSize = new Vector2(rowSnap.InitialCustomMinimumSize.X, rowHeight);
        }
        if (legend is TextureRect parchment)
        {
            _legendStretch ??= (parchment.GetInstanceId(), parchment.StretchMode);
            parchment.StretchMode = TextureRect.StretchModeEnum.Scale;
        }
        legend.Size = new Vector2(legend.Size.X, legendHeight + rows.Length * (rowHeight - baseHeight));
    }

    private PortraitControlSnapshot Capture(Control control, bool captureVisible)
    {
        ulong id = control.GetInstanceId();
        if (_snapshots.TryGetValue(id, out PortraitControlSnapshot? existing))
        {
            if (captureVisible && !existing.CaptureVisible) existing.RecordInitialVisibility(control.Visible);
            return existing;
        }
        var created = new PortraitControlSnapshot(control, captureVisible);
        _snapshots[id] = created;
        return created;
    }
}
