using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Tutorial popups on a landscape phone. The game draws them for a desktop screen: their text reads at about 7.6 pt and their
/// "Got it!" button is 26 pt tall. Each popup grows until its smallest text reads at 11 pt, or as far as the safe bounds allow,
/// from its edge nearest the arrow that points out of it, and is kept inside the safe bounds (clear of the notch in Full
/// Screen). Its buttons get 44 pt touch areas.
/// </summary>
internal sealed class LandscapeFtueLayout
{
    private const string FtueNamespace = "MegaCrit.Sts2.Core.Nodes.Ftue";
    private const float EdgeMargin = 16f;
    private const ulong SettleFrames = 2;

    private readonly HashSet<ulong> _ftues = new();
    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, Vector2> _pivots = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    private readonly Dictionary<ulong, Vector2> _gamePositions = new();
    private readonly Dictionary<ulong, float> _loggedFactors = new();
    private readonly Dictionary<ulong, ulong> _firstFrames = new();

    public bool Track(Node node)
    {
        if (node is not Control control || control.GetType().Namespace != FtueNamespace || !IsFtueRoot(control.GetType())) return false;
        _ftues.Add(control.GetInstanceId());
        return true;
    }

    internal static bool IsFtueRoot(Type type)
    {
        for (Type? t = type; t != null; t = t.BaseType)
            if (t.Name == "NFtue") return true;
        return false;
    }

    public void Apply(Window root) => OnProcessFrame(root);

    public void OnProcessFrame(Window root)
    {
        if (_ftues.Count == 0) return;
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        foreach (ulong id in _ftues)
        {
            if (GodotObject.InstanceFromId(id) is not Control ftue || !GodotObject.IsInstanceValid(ftue) || !ftue.IsVisibleInTree()) continue;
            Control? arrow = ftue.GetNodeOrNull<Control>("Arrow");
            foreach (Control popup in ftue.GetChildren().OfType<Control>())
                if (popup != arrow && popup.IsVisibleInTree() && popup.Size.X > 1f && popup.Size.Y > 1f)
                    LayoutPopup(popup, arrow, safe);
        }
    }

    private void LayoutPopup(Control popup, Control? arrow, LandscapeSafeBounds safe)
    {
        // The game's labels fit their text to their boxes over the popup's first frames; measured before that, its text reads tiny.
        ulong frame = Engine.GetProcessFrames();
        if (!_firstFrames.TryGetValue(popup.GetInstanceId(), out ulong first)) _firstFrames[popup.GetInstanceId()] = first = frame;
        if (frame < first + SettleFrames) return;
        float drawnText = SmallestText(popup);
        if (drawnText <= 0f) return;
        Rect2 drawn = CanvasRect(popup);
        if (drawn.Size.X >= safe.CanvasWidth * 0.95f && drawn.Size.Y >= safe.CanvasHeight * 0.95f) return;

        PortraitControlSnapshot snap = Capture(popup);
        float gameScale = Math.Max(snap.InitialScale.Y, 0.01f);
        float current = Math.Max(Math.Abs(popup.Scale.Y), 0.01f);
        float parentScale = popup.GetParent() is Control parent ? Math.Max(parent.GetGlobalTransformWithCanvas().Scale.Y, 0.01f) : 1f;
        Vector2 gameSize = popup.Size * gameScale * parentScale;
        float factor = LandscapeLayoutMath.MinReadableFontUnits / (drawnText * gameScale / current);
        factor = Math.Min(factor, (safe.Right - safe.Left - 2f * EdgeMargin) / gameSize.X);
        factor = Math.Min(factor, (safe.Bottom - safe.Top - 2f * EdgeMargin) / gameSize.Y);
        factor = Math.Max(factor, 1f);

        ulong id = popup.GetInstanceId();
        if (!_pivots.TryGetValue(id, out Vector2 pivot))
            _pivots[id] = pivot = PivotToward(popup, arrow);
        if (popup.PivotOffset != pivot) popup.PivotOffset = pivot;
        var scale = new Vector2(snap.InitialScale.X * factor, gameScale * factor);
        if (!popup.Scale.IsEqualApprox(scale)) popup.Scale = scale;

        if (!_gamePositions.TryGetValue(id, out Vector2 gamePosition)) _gamePositions[id] = gamePosition = popup.Position;
        Vector2 moved = KeepInside(popup, gamePosition, safe, parentScale);
        if (!_loggedFactors.TryGetValue(id, out float logged) || Math.Abs(logged - factor) > 0.01f)
        {
            _loggedFactors[id] = factor;
            GD.Print($"Landscape ftue: {popup.GetParent()?.GetType().Name}/{popup.Name} drawn at {factor:F2}x, pivot {pivot.X:F0},{pivot.Y:F0}, moved {moved.X:F0},{moved.Y:F0}, now {CanvasRect(popup)}.");
        }

        foreach (Control button in popup.FindChildren("*", "", recursive: true, owned: false).OfType<Control>())
            if (button.GetType().Name.EndsWith("Button", StringComparison.Ordinal) && button.MouseFilter != Control.MouseFilterEnum.Ignore && button.IsVisibleInTree())
                LandscapeSafeArea.EnsureHitPad(button, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
    }

    /// <summary>The popup's point nearest its arrow, so that growing keeps it beside what the arrow points at; else its centre.</summary>
    private static Vector2 PivotToward(Control popup, Control? arrow)
    {
        if (arrow == null || !arrow.IsVisibleInTree()) return popup.Size / 2f;
        Vector2 local = popup.GetGlobalTransformWithCanvas().AffineInverse() * CanvasRect(arrow).GetCenter();
        return new Vector2(Math.Clamp(local.X, 0f, popup.Size.X), Math.Clamp(local.Y, 0f, popup.Size.Y));
    }

    /// <summary>Places the popup at the game's position, moved only as far as it takes to lie inside the safe bounds.</summary>
    private static Vector2 KeepInside(Control popup, Vector2 gamePosition, LandscapeSafeBounds safe, float parentScale)
    {
        Rect2 rect = CanvasRect(popup);
        rect.Position += (gamePosition - popup.Position) * parentScale;
        float dx = 0f, dy = 0f;
        if (rect.End.X + dx > safe.Right - EdgeMargin) dx = safe.Right - EdgeMargin - rect.End.X;
        if (rect.Position.X + dx < safe.Left + EdgeMargin) dx = safe.Left + EdgeMargin - rect.Position.X;
        if (rect.End.Y + dy > safe.Bottom - EdgeMargin) dy = safe.Bottom - EdgeMargin - rect.End.Y;
        if (rect.Position.Y + dy < safe.Top + EdgeMargin) dy = safe.Top + EdgeMargin - rect.Position.Y;
        Vector2 target = gamePosition + new Vector2(dx, dy) / parentScale;
        if (popup.Position.DistanceSquaredTo(target) > 0.25f) popup.Position = target;
        return new Vector2(dx, dy);
    }

    private static Rect2 CanvasRect(Control c)
    {
        Transform2D x = c.GetGlobalTransformWithCanvas();
        Vector2 a = x * Vector2.Zero, b = x * c.Size;
        return new Rect2(new Vector2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), (b - a).Abs());
    }

    private static float SmallestText(Control popup) =>
        popup.FindChildren("*", "", recursive: true, owned: false).OfType<Control>()
            .Where(c => c is Label or RichTextLabel && c.IsVisibleInTree())
            .Select(c => c.GetThemeFontSize(c is Label ? "font_size" : "normal_font_size") * Math.Abs(c.GetGlobalTransformWithCanvas().Scale.Y))
            .DefaultIfEmpty(0f).Min();

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();
        _pivots.Clear();
        _gamePositions.Clear();
        _loggedFactors.Clear();
    }

    public void Detach()
    {
        Restore();
        _ftues.Clear();
    }

    public void PruneDead()
    {
        _ftues.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (Dictionary<ulong, Vector2> kept in new[] { _pivots, _gamePositions })
            foreach (ulong id in kept.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
                kept.Remove(id);
        foreach (ulong id in _loggedFactors.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _loggedFactors.Remove(id);
        foreach (ulong id in _firstFrames.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _firstFrames.Remove(id);
    }

    private PortraitControlSnapshot Capture(Control control)
    {
        ulong id = control.GetInstanceId();
        if (!_snapshots.TryGetValue(id, out PortraitControlSnapshot? snap))
            _snapshots[id] = snap = new PortraitControlSnapshot(control, captureVisible: false);
        return snap;
    }
}
