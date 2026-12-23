using System;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal sealed class BlitzMapLayout
{
    public const float RowHeight = 142f;
    private const float PointPitch = 70f;
    private Control? _strip;
    private Control? _left;
    private Control? _right;
    private float _centreY;
    private float _maxPitch;
    private bool _portrait;

    public void Clear()
    {
        _strip = _left = _right = null;
    }

    internal static float LandscapePitch(LandscapeSafeBounds safe) =>
        safe.IsDesktopSized ? Math.Max(PointPitch, safe.TouchTarget) : PointPitch + 30f;

    internal static bool TryGetBounds(Control owner, out Rect2 bounds)
    {
        for (Node? node = owner; node != null; node = node.GetParent())
        {
            if (node is not Control strip || strip.Name != "BlitzMapContainer") continue;
            bounds = strip.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, strip.Size);
            if (strip.GetNodeOrNull<Control>("BlitzMapMarker") is { Visible: true } marker)
                bounds = bounds.Merge(marker.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, marker.Size));
            return true;
        }
        bounds = default;
        return false;
    }

    public void Track(Control bar, bool portrait, float rowTop)
    {
        if (bar.GetNodeOrNull<Control>("%BlitzMapPoints") is not { } points || points.GetChildCount() == 0)
        {
            Clear();
            return;
        }
        _strip = bar.GetNode<Control>("%BlitzMapContainer");
        _left = bar.GetNode<Control>(bar.HasNode(RunTopBar.Tray) ? "%TopBarHp" : "%PotionContainer");
        _right = bar.GetNodeOrNull<Control>("RightAlignedStuff/SaveIndicator") ??
            bar.GetNode<Control>(bar.GetNodeOrNull<Control>("%TimerContainer") is { Visible: true } ? "%TimerContainer" : "%Deck");
        var safe = portrait ? default : LandscapeSafeArea.Measure(bar.GetWindow());
        bool desktop = safe.IsDesktopSized;
        _maxPitch = desktop ? LandscapePitch(safe) : PortraitBands.MinTarget;
        _centreY = portrait ? rowTop + RowHeight * 0.46f : desktop ? 44f : 50f;
        _portrait = portrait;
        float iconScale = desktop ? PointPitch / _maxPitch : 0.70f;
        foreach (var node in points.GetChildren())
        {
            if (node is not Control point || point.IsQueuedForDeletion()) continue;
            if (point.GetNodeOrNull<Control>("IconContainer") is { } icon)
            {
                icon.PivotOffset = point.Size * 0.5f;
                icon.Scale = Vector2.One * iconScale;
            }
            // In phone landscape the route sits closer to the top edge than half a touch target.
            float side = (PointPitch - point.Size.X) * 0.5f;
            float top = portrait || desktop ? side : 7f;
            PhoneHitArea.Grow(point, side, top, side, PointPitch - point.Size.Y - top);
        }
    }

    // The game recentres the strip after sorting either side of the bar and one frame after a resize.
    public void Fit()
    {
        if (_strip == null || !GodotObject.IsInstanceValid(_strip) || !_strip.IsInsideTree() || _strip.Size.X <= 0) return;
        float left = _portrait ? 28f : _left!.GetGlobalRect().End.X + 8f;
        float right = _portrait ? ((Control)_strip.GetParent()).Size.X - 28f : _right!.GetGlobalRect().Position.X - 8f;
        // The strip ends half a pitch after the last stop's origin. Include both end pads.
        float scale = Math.Clamp((right - left) / (_strip.Size.X + PointPitch * 0.5f), 0.1f, _maxPitch / PointPitch);
        Vector2 position = new((right + left - (_strip.Size.X + 5f) * scale) * 0.5f, _centreY - _strip.Size.Y * scale * 0.5f);
        Vector2 zoom = new(scale, scale);
        if (_strip.Scale != zoom) _strip.Scale = zoom;
        if (_strip.Position != position) _strip.Position = position;
    }
}
