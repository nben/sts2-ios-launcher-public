using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Phone-sized landscape layouts for choice overlays and in-run popups: <c>NChooseACardSelectionScreen</c>,
/// 44 pt Choose/Skip buttons across all choice screens, bottom-left card-selection <c>NPeekButton</c>,
/// <c>NPotionPopup</c>, <c>NVerticalPopup</c>, and <c>NInspectCardScreen</c>'s <c>View Upgrades</c> tickbox.
/// Every change captures the desktop values first, so live orientation and Screen Fit switches restore them.
/// </summary>
internal sealed class LandscapeOverlayLayout
{
    private const string CardSelectionNamespace = "MegaCrit.Sts2.Core.Nodes.Screens.CardSelection";
    private const string AlternativeButtonTypeName = CardSelectionNamespace + ".NCardRewardAlternativeButton";
    private const string SkipButtonTypeName = CardSelectionNamespace + ".NChoiceSelectionSkipButton";
    private const string ChooseCardTypeName = CardSelectionNamespace + ".NChooseACardSelectionScreen";
    private const string PeekButtonTypeName = "MegaCrit.Sts2.Core.Nodes.Combat.NPeekButton";
    private const string PotionPopupTypeName = "MegaCrit.Sts2.Core.Nodes.Potions.NPotionPopup";
    private const string VerticalPopupTypeName = PortraitOverlayLayout.VerticalPopupTypeName;
    private const string UpgradeTickboxTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.InspectScreens.NUpgradePreviewTickbox";
    private const string InspectCardScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NInspectCardScreen";
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Vector2 ChoiceButtonBaseSize = new(276f, 73f);
    private const float ChoiceSideMargin = 24f;
    private const float ChoiceMaxWidth = 420f;
    private const float ChoiceMaxFontGrowth = 1.45f;
    private const float PeekSideMargin = 24f;
    private const float PeekBottomMargin = 16f;
    private const float PeekSize = 128f;
    private const float PotionPopupGap = 12f;
    private const float EdgeMargin = 16f;
    private const float InspectTickboxBottomMargin = 4f;

    private sealed class ChoiceButtonState(PortraitControlSnapshot snapshot, Vector2 minSize, Vector2 pivot)
    {
        public readonly PortraitControlSnapshot Snapshot = snapshot;
        public readonly Vector2 MinSize = minSize;
        public readonly Vector2 Pivot = pivot;
        public float LabelLeft, LabelRight;
        public int LabelMaxFont;
        public Vector2 Applied;

        public Vector2 BaseSize => MinSize is { X: > 1f, Y: > 1f } ? MinSize : ChoiceButtonBaseSize;
    }

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _labelFonts = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    private readonly HashSet<ulong> _chooseCardScreens = new();
    private readonly HashSet<ulong> _choiceButtonIds = new();
    private readonly Dictionary<ulong, ChoiceButtonState> _choiceButtons = new();
    private readonly Dictionary<ulong, (Vector2 Centre, float Width)> _buttonRows = new();
    private readonly HashSet<ulong> _liftedBanners = new();
    private readonly HashSet<ulong> _peekButtons = new();
    private readonly HashSet<ulong> _potionPopups = new();
    private readonly Dictionary<ulong, (Vector2 Position, Vector2 Scale)> _fittedPopups = new();
    private readonly HashSet<ulong> _verticalPopups = new();
    private readonly HashSet<ulong> _inspectTickboxes = new();

    internal static LandscapeOverlayLayout? Instance { get; private set; }

    public LandscapeOverlayLayout() => Instance = this;

    internal static (Vector2 Centre, float Width)? ChoiceButtonRow(Control screen)
    {
        if (Instance is not { } layout || SafeAreaCanvas.IsPortrait) return null;
        ulong id = screen.GetInstanceId();
        if (!layout._buttonRows.ContainsKey(id) && screen.GetType().FullName == ChooseCardTypeName &&
            WindowOf(screen) is { } window)
        {
            layout.LayoutChooseCard(screen, LandscapeSafeArea.Measure(window));
        }
        return layout._buttonRows.TryGetValue(id, out (Vector2 Centre, float Width) row) ? row : null;
    }

    internal static Vector2? GrowChoiceButtonNow(Control button)
    {
        if (Instance is not { } layout || SafeAreaCanvas.IsPortrait || WindowOf(button) is not { } window) return null;
        return layout.GrowChoiceButton(button, LandscapeSafeArea.Measure(window));
    }

    public bool Track(Node node, Window? root)
    {
        if (node is not Control control) return false;
        string? typeName = control.GetType().FullName;
        if (typeName == null) return false;

        ulong id = control.GetInstanceId();
        bool tracked = false;
        switch (typeName)
        {
            case ChooseCardTypeName:
                _chooseCardScreens.Add(id);
                tracked = true;
                break;
            case AlternativeButtonTypeName or SkipButtonTypeName:
                _choiceButtonIds.Add(id);
                tracked = true;
                break;
            case PeekButtonTypeName:
                if (control.GetParent()?.GetType().Namespace == CardSelectionNamespace)
                {
                    _peekButtons.Add(id);
                    tracked = true;
                }
                break;
            case PotionPopupTypeName:
                _potionPopups.Add(id);
                tracked = true;
                break;
            case VerticalPopupTypeName:
                _verticalPopups.Add(id);
                tracked = true;
                break;
            case UpgradeTickboxTypeName:
                if (control.GetParent()?.GetType().FullName == InspectCardScreenTypeName)
                {
                    _inspectTickboxes.Add(id);
                    tracked = true;
                }
                break;
            default:
                return false;
        }

        if (!tracked || SafeAreaCanvas.IsPortrait) return tracked;
        Window? window = root != null && GodotObject.IsInstanceValid(root) ? root : WindowOf(control);
        if (window == null) return true;
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(window);

        // Size Choose/Skip and Choose-a-Card before _Ready so opening tweens measure the final landscape row.
        if (typeName == ChooseCardTypeName) LayoutChooseCard(control, safe);
        else if (typeName is AlternativeButtonTypeName or SkipButtonTypeName) GrowChoiceButton(control, safe);
        else if (typeName == PeekButtonTypeName) PlacePeekButton(control, safe);
        return true;
    }

    public void Apply(Window root)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        UpdateAll(safe);
    }

    public void OnProcessFrame(Window root)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        UpdateAll(safe);
    }

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontSizes(_labelFonts);

        foreach ((ulong id, ChoiceButtonState state) in _choiceButtons)
            if (GodotObject.InstanceFromId(id) is Control button && GodotObject.IsInstanceValid(button))
                RestoreChoiceButton(button, state);
        _choiceButtons.Clear();
        _buttonRows.Clear();

        PortraitBetweenLayout.RestoreBanners(_liftedBanners);
        _liftedBanners.Clear();

        foreach ((ulong id, (Vector2 pos, Vector2 scale)) in _fittedPopups)
            if (GodotObject.InstanceFromId(id) is Control popup && GodotObject.IsInstanceValid(popup))
            {
                popup.Scale = scale;
                popup.Position = pos;
                PlacePopupTips(popup);
            }
        _fittedPopups.Clear();

        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();
    }

    public void Detach()
    {
        Restore();
        _chooseCardScreens.Clear();
        _choiceButtonIds.Clear();
        _peekButtons.Clear();
        _potionPopups.Clear();
        _verticalPopups.Clear();
        _inspectTickboxes.Clear();
    }

    public void PruneDead()
    {
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (ulong id in _labelFonts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _labelFonts.Remove(id);
        foreach (ulong id in _choiceButtons.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _choiceButtons.Remove(id);
        foreach (ulong id in _buttonRows.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _buttonRows.Remove(id);
        foreach (ulong id in _fittedPopups.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _fittedPopups.Remove(id);
        foreach (HashSet<ulong> set in new[]
        {
            _hitTargets, _hitHolders, _chooseCardScreens, _choiceButtonIds, _liftedBanners,
            _peekButtons, _potionPopups, _verticalPopups, _inspectTickboxes
        })
            set.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
    }

    private void UpdateAll(LandscapeSafeBounds safe)
    {
        foreach (ulong id in _chooseCardScreens)
            if (GetLive(id) is { } screen) LayoutChooseCard(screen, safe);
        foreach (ulong id in _choiceButtonIds)
            if (GetLive(id) is { } button) GrowChoiceButton(button, safe);
        foreach (ulong id in _peekButtons)
            if (GetLive(id) is { } peek) PlacePeekButton(peek, safe);
        foreach (ulong id in _potionPopups)
            if (GetLive(id) is { } popup) FitPotionPopup(popup, safe);
        foreach (ulong id in _verticalPopups)
            if (GetLive(id) is { } popup) LayoutVerticalPopup(popup, safe);
        foreach (ulong id in _inspectTickboxes)
            if (GetLive(id) is { } tickbox) GrowInspectTickbox(tickbox, safe);
    }

    private void LayoutChooseCard(Control screen, LandscapeSafeBounds safe)
    {
        if (screen.GetNodeOrNull<Control>("CardRow") is not { } row) return;
        ulong screenId = screen.GetInstanceId();
        int holders = row.GetChildren().OfType<Control>().Count(h => !h.IsQueuedForDeletion());
        int count = holders > 0 ? holders : CountOf(screen, "_cards");
        if (count <= 0) return;

        Vector2 screenSize = ScreenSize(screen, new Vector2(safe.CanvasWidth, safe.CanvasHeight));
        Vector2 screenCentre = screenSize * 0.5f;
        bool peekVisible = PeekShown(screen);
        LandscapeChooseCardMetrics m = LandscapeLayoutMath.ComputeChooseCardLayout(
            safe, count, screenCentre.X, screenCentre.Y, peekVisible);

        PortraitBetweenLayout.LiftBanner(screen.GetNodeOrNull<Control>("Banner"), screenSize, m.BannerLift, _liftedBanners);
        if (screen.GetNodeOrNull<Control>("Banner/Label") is { } bannerTitle && bannerTitle.Size.X > 1f)
        {
            PortraitControlSnapshot snap = Capture(bannerTitle);
            Vector2 pivot = bannerTitle.Size * 0.5f;
            Vector2 titleScale = snap.InitialScale * 1.25f;
            if (!bannerTitle.PivotOffset.IsEqualApprox(pivot)) bannerTitle.PivotOffset = pivot;
            if (!bannerTitle.Scale.IsEqualApprox(titleScale)) bannerTitle.Scale = titleScale;
        }

        Capture(row);
        var scale = new Vector2(m.RowScale, m.RowScale);
        if (!row.Scale.IsEqualApprox(scale)) row.Scale = scale;
        if (MathF.Abs(row.OffsetLeft - m.RowOffsetX) > 0.25f || MathF.Abs(row.OffsetRight - m.RowOffsetX) > 0.25f)
        {
            row.OffsetLeft = m.RowOffsetX;
            row.OffsetRight = m.RowOffsetX;
        }
        if (MathF.Abs(row.OffsetTop - m.RowOffsetY) > 0.25f || MathF.Abs(row.OffsetBottom - m.RowOffsetY) > 0.25f)
        {
            row.OffsetTop = m.RowOffsetY;
            row.OffsetBottom = m.RowOffsetY;
        }

        _buttonRows[screenId] = (new Vector2(m.ButtonRowCentreXOffset, m.ButtonRowCentreYOffset), m.ButtonRowWidth);
    }

    private static bool PeekShown(Control screen)
    {
        if (screen.GetNodeOrNull<Control>("%PeekButton") is not { } peek) return false;
        if (screen.IsNodeReady()) return peek.Visible;
        try
        {
            Type? manager = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Combat.CombatManager");
            object? instance = manager?.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            if (instance != null && manager!.GetProperty("IsInProgress", InstAll)?.GetValue(instance) is bool fighting) return fighting;
        }
        catch (Exception)
        {
            // Keep the bottom-left corner clear when combat state is unavailable.
        }
        return true;
    }

    private Vector2 GrowChoiceButton(Control button, LandscapeSafeBounds safe)
    {
        ulong id = button.GetInstanceId();
        if (!_choiceButtons.TryGetValue(id, out ChoiceButtonState? state))
        {
            state = new ChoiceButtonState(new PortraitControlSnapshot(button, captureVisible: false), button.CustomMinimumSize, button.PivotOffset);
            if (button.GetNodeOrNull<Control>("Label") is { } text)
            {
                state.LabelLeft = text.OffsetLeft;
                state.LabelRight = text.OffsetRight;
                state.LabelMaxFont = text.GetType().GetProperty("MaxFontSize", InstAll)?.GetValue(text) is int max ? max : 0;
            }
            _choiceButtons[id] = state;
        }

        Vector2 size = ChoiceButtonSize(button, state, safe);
        if (button.CustomMinimumSize != size) button.CustomMinimumSize = size;
        if (button.PivotOffset != size * 0.5f) button.PivotOffset = size * 0.5f;
        if (state.Applied != size)
        {
            state.Applied = size;
            if (button.GetNodeOrNull<Control>("Label") is { } label)
            {
                float wider = size.X / state.BaseSize.X;
                int font = state.LabelMaxFont > 0 ? (int)MathF.Round(state.LabelMaxFont * Math.Min(wider, ChoiceMaxFontGrowth)) : 0;
                SetButtonLabel(label, font, state.LabelLeft * wider, state.LabelRight * wider);
            }
        }

        // Keep HBoxContainer rows (card reward alternatives) clear of the Home indicator after growing to 44 pt.
        if (button.GetParent() is HBoxContainer box && box.IsVisibleInTree())
        {
            Rect2 rect = box.GetGlobalRect();
            float overflow = rect.End.Y - (safe.Bottom - 12f);
            if (overflow > 1f)
            {
                Capture(box);
                box.OffsetTop -= overflow;
                box.OffsetBottom -= overflow;
            }
        }
        return size;
    }

    private Vector2 ChoiceButtonSize(Control button, ChoiceButtonState state, LandscapeSafeBounds safe)
    {
        Control? parent = button.GetParent() as Control;
        Vector2 scale = parent != null && parent.IsInsideTree() ? parent.GetGlobalTransformWithCanvas().Scale.Abs() : Vector2.One;
        float scaleX = Math.Max(scale.X, 0.01f);
        float scaleY = Math.Max(scale.Y, 0.01f);
        Vector2 baseSize = state.BaseSize;
        float height = Math.Max(baseSize.Y, LandscapeLayoutMath.MinTarget / scaleY);
        float width = Math.Min(ChoiceMaxWidth / scaleX, baseSize.X * height / baseSize.Y);
        float room;
        if (parent is HBoxContainer box)
        {
            int count = Math.Max(1, box.GetChildren().OfType<Control>().Count(c => c.Visible && !c.IsQueuedForDeletion()));
            room = (safe.Width / scaleX - 2f * ChoiceSideMargin - (count - 1) * box.GetThemeConstant("separation")) / count;
        }
        else
        {
            float rowW = parent != null && _buttonRows.TryGetValue(parent.GetInstanceId(), out (Vector2 Centre, float Width) given)
                ? given.Width
                : safe.Width / scaleX - 2f * ChoiceSideMargin;
            room = (rowW - PhoneChoiceConfirm.ButtonGap) * 0.5f;
        }
        width = Math.Max(baseSize.X, Math.Min(width, room));
        return new Vector2(MathF.Floor(width), MathF.Round(height));
    }

    private static void SetButtonLabel(Control label, int maxFont, float left, float right)
    {
        Type type = label.GetType();
        if (maxFont > 0) type.GetProperty("MaxFontSize", InstAll)?.SetValue(label, maxFont);
        label.OffsetLeft = left;
        label.OffsetRight = right;
        if (maxFont > 0 && label.IsInsideTree()) type.GetMethod("AdjustFontSize", InstAll, Type.EmptyTypes)?.Invoke(label, null);
    }

    private static void RestoreChoiceButton(Control button, ChoiceButtonState state)
    {
        if (state.Applied == default) return;
        state.Applied = default;
        if (button.GetParent() is Container container)
        {
            button.CustomMinimumSize = state.MinSize;
            button.PivotOffset = state.Pivot;
            container.QueueSort();
        }
        else
        {
            state.Snapshot.Restore(button);
        }
        if (button.GetNodeOrNull<Control>("Label") is { } label)
            SetButtonLabel(label, state.LabelMaxFont, state.LabelLeft, state.LabelRight);
    }

    private void PlacePeekButton(Control peek, LandscapeSafeBounds safe)
    {
        if (peek.GetParent()?.GetType().Namespace != CardSelectionNamespace) return;
        Capture(peek);
        float size = Math.Max(PeekSize, peek.OffsetRight - peek.OffsetLeft);
        float left = safe.Left + PeekSideMargin;
        float bottomInset = (safe.CanvasHeight - safe.Bottom) + PeekBottomMargin;
        if (peek.AnchorLeft != 0f || peek.AnchorRight != 0f || peek.AnchorTop != 1f || peek.AnchorBottom != 1f ||
            MathF.Abs(peek.OffsetLeft - left) > 0.5f || MathF.Abs(peek.OffsetBottom + bottomInset) > 0.5f)
        {
            peek.AnchorLeft = peek.AnchorRight = 0f;
            peek.AnchorTop = peek.AnchorBottom = 1f;
            peek.OffsetLeft = left;
            peek.OffsetRight = left + size;
            peek.OffsetBottom = -bottomInset;
            peek.OffsetTop = -bottomInset - size;
        }
        LandscapeSafeArea.EnsureHitPad(peek, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
    }

    private void FitPotionPopup(Control popup, LandscapeSafeBounds safe)
    {
        ulong id = popup.GetInstanceId();
        if (_fittedPopups.ContainsKey(id) || !popup.IsNodeReady()) return;
        Control? parent = popup.GetParent() as Control;
        Vector2 parentScale = parent?.GetGlobalTransformWithCanvas().Scale.Abs() ?? Vector2.One;
        float buttonHeight = popup.GetNodeOrNull<Control>("%UseButton") is { Size.Y: > 1f } use ? use.Size.Y : 86f;
        float grow = LandscapeLayoutMath.ComputePotionPopupScale(buttonHeight, parentScale.Y);
        _fittedPopups[id] = (popup.Position, popup.Scale);

        popup.Scale = new Vector2(grow, grow);
        if (parent is { Size.Y: > 1f }) popup.Position = new Vector2(popup.Position.X, parent.Size.Y + PotionPopupGap);

        Rect2 rect = popup.GetGlobalRect();
        float dx = 0f;
        float dy = 0f;
        if (rect.End.X > safe.Right - EdgeMargin) dx = (safe.Right - EdgeMargin) - rect.End.X;
        if (FindVisibleMapLegendPill() is { } legendPill)
        {
            Rect2 pillRect = legendPill.GetGlobalRect().Grow(8f);
            var shifted = new Rect2(rect.Position + new Vector2(dx, 0f), rect.Size);
            if (shifted.Intersects(pillRect))
                dx = Math.Min(dx, pillRect.Position.X - EdgeMargin - rect.End.X);
        }
        if (rect.Position.X + dx < safe.Left + EdgeMargin) dx = (safe.Left + EdgeMargin) - rect.Position.X;
        if (rect.End.Y > safe.Bottom - EdgeMargin) dy = (safe.Bottom - EdgeMargin) - rect.End.Y;
        if (rect.Position.Y + dy < safe.Top + EdgeMargin) dy = (safe.Top + EdgeMargin) - rect.Position.Y;

        if (MathF.Abs(dx) > 0.5f || MathF.Abs(dy) > 0.5f)
            popup.Position += new Vector2(dx / Math.Max(parentScale.X, 0.01f), dy / Math.Max(parentScale.Y, 0.01f));
        PlacePopupTips(popup);
    }

    private static Button? FindVisibleMapLegendPill()
    {
        PropertyInfo? instanceProp = typeof(NGame).Assembly
            .GetType(PortraitBetweenLayout.MapScreenTypeName)?
            .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (instanceProp?.GetValue(null) is not Control map || !GodotObject.IsInstanceValid(map) || !map.IsVisibleInTree())
            return null;
        Button? pill = LandscapeMapLegendLayout.LegendPill(map);
        return pill != null && GodotObject.IsInstanceValid(pill) && pill.IsVisibleInTree() ? pill : null;
    }

    private static void PlacePopupTips(Control popup)
    {
        try
        {
            if (popup.GetNodeOrNull<Control>("%HoverTipBounds") is not { } bounds || !bounds.IsInsideTree()) return;
            PropertyInfo? instance = typeof(NGame).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (instance?.GetValue(null) is not Node game || !GodotObject.IsInstanceValid(game)) return;
            if (typeof(NGame).GetProperty("HoverTipsContainer", InstAll)?.GetValue(game) is not Node container) return;
            foreach (Node set in container.GetChildren())
            {
                Type type = set.GetType();
                if (set.IsQueuedForDeletion() || !ReferenceEquals(type.GetField("_owner", InstAll)?.GetValue(set), bounds)) continue;
                MethodInfo? Align(Type first) => type.GetMethods(InstAll).FirstOrDefault(m => m.Name == "SetAlignment" &&
                    m.GetParameters() is { Length: 2 } p && p[0].ParameterType == first && p[1].ParameterType.IsEnum);
                Transform2D xform = bounds.GetGlobalTransform();
                var drawn = new Rect2(xform.Origin, bounds.Size * xform.Scale);
                if (Align(typeof(Rect2)) is { } byRect)
                {
                    byRect.Invoke(set, [drawn, Enum.Parse(byRect.GetParameters()[1].ParameterType, "Right")]);
                    return;
                }
                if (Align(typeof(Control)) is not { } byControl) return;
                byControl.Invoke(set, [bounds, Enum.Parse(byControl.GetParameters()[1].ParameterType, "Right")]);
                if (type.GetField("_textHoverTipContainer", InstAll)?.GetValue(set) is Control text)
                    text.GlobalPosition += new Vector2(drawn.Size.X - bounds.Size.X * bounds.Scale.X, 0f);
                return;
            }
        }
        catch (Exception)
        {
            // Leave the tip where PhoneHoverTips places it.
        }
    }

    private void LayoutVerticalPopup(Control popup, LandscapeSafeBounds safe)
    {
        if (!popup.IsVisibleInTree()) return;
        PortraitControlSnapshot snap = Capture(popup);
        float width = snap.InitialOffsetRight - snap.InitialOffsetLeft;
        float height = snap.InitialOffsetBottom - snap.InitialOffsetTop;
        if (width <= 1f || height <= 1f) return;

        float parentScale = popup.GetParent() is Control p && p.IsInsideTree() ? Math.Max(p.GetGlobalTransformWithCanvas().Scale.Abs().X, 0.01f) : 1f;
        float scale = LandscapeLayoutMath.ComputeVerticalPopupScale(safe, width, height, parentScale);
        var pivot = new Vector2(width, height) * 0.5f;
        if (!popup.PivotOffset.IsEqualApprox(pivot)) popup.PivotOffset = pivot;
        var targetScale = new Vector2(scale, scale);
        if (!popup.Scale.IsEqualApprox(targetScale)) popup.Scale = targetScale;

        Rect2 rect = popup.GetGlobalRect();
        if (rect.HasArea())
        {
            float dx = 0f;
            float dy = 0f;
            if (rect.Position.X < safe.Left + EdgeMargin) dx = (safe.Left + EdgeMargin) - rect.Position.X;
            else if (rect.End.X > safe.Right - EdgeMargin) dx = (safe.Right - EdgeMargin) - rect.End.X;
            if (rect.Position.Y < safe.Top + EdgeMargin) dy = (safe.Top + EdgeMargin) - rect.Position.Y;
            else if (rect.End.Y > safe.Bottom - EdgeMargin) dy = (safe.Bottom - EdgeMargin) - rect.End.Y;
            if (MathF.Abs(dx) > 0.5f || MathF.Abs(dy) > 0.5f)
                popup.GlobalPosition += new Vector2(dx, dy);
        }

        // The Yes and No buttons keep a 44 pt hit target even when the canvas height holds the popup below its largest scale (1.78).
        var stack = new Stack<Node>();
        stack.Push(popup);
        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            if (PhoneHitArea.IsPadNode(n)) continue;
            if (n is Control c && c != popup && PortraitAudit.IsTouchTarget(c))
                LandscapeSafeArea.EnsureHitPad(c, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            foreach (Node child in n.GetChildren()) stack.Push(child);
        }
    }

    private void GrowInspectTickbox(Control tickbox, LandscapeSafeBounds safe)
    {
        if (!tickbox.IsVisibleInTree()) return;
        PortraitControlSnapshot snap = Capture(tickbox);
        float parentScale = tickbox.GetParent() is Control parent ? Math.Max(parent.GetGlobalTransformWithCanvas().Scale.Abs().Y, 0.01f) : 1f;
        float height = MathF.Round(LandscapeLayoutMath.MinTarget / parentScale);
        if (height > snap.InitialOffsetBottom - snap.InitialOffsetTop)
        {
            var minimum = new Vector2(snap.InitialCustomMinimumSize.X, height);
            if (tickbox.CustomMinimumSize != minimum) tickbox.CustomMinimumSize = minimum;
            float top = snap.InitialOffsetTop;
            if (MathF.Abs(tickbox.OffsetTop - top) > 0.25f || MathF.Abs(tickbox.OffsetBottom - (top + height)) > 0.25f)
            {
                tickbox.OffsetTop = top;
                tickbox.OffsetBottom = top + height;
            }
        }

        if ((tickbox.GetNodeOrNull<Control>("Label") ?? tickbox.GetNodeOrNull<Control>("%Label")) is { } label)
            LandscapeSafeArea.SetFontSize(label, 32, _labelFonts);

        Rect2 rect = tickbox.GetGlobalRect();
        if (rect.HasArea())
        {
            float dx = 0f;
            float dy = 0f;
            if (rect.Position.X < safe.Left + EdgeMargin) dx = (safe.Left + EdgeMargin) - rect.Position.X;
            else if (rect.End.X > safe.Right - EdgeMargin) dx = (safe.Right - EdgeMargin) - rect.End.X;
            if (rect.End.Y > safe.Bottom - InspectTickboxBottomMargin) dy = (safe.Bottom - InspectTickboxBottomMargin) - rect.End.Y;
            if (MathF.Abs(dx) > 0.5f || MathF.Abs(dy) > 0.5f)
                tickbox.GlobalPosition += new Vector2(dx, dy);
        }

        LandscapeSafeArea.EnsureHitPad(tickbox, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
    }

    private PortraitControlSnapshot Capture(Control control)
    {
        ulong id = control.GetInstanceId();
        if (_snapshots.TryGetValue(id, out PortraitControlSnapshot? kept)) return kept;
        var created = new PortraitControlSnapshot(control, captureVisible: false);
        _snapshots[id] = created;
        return created;
    }

    private static Control? GetLive(ulong id) =>
        GodotObject.InstanceFromId(id) is Control c && GodotObject.IsInstanceValid(c) && c.IsInsideTree() && !c.IsQueuedForDeletion() ? c : null;

    private static Window? WindowOf(Node node)
    {
        for (Node? cur = node; cur != null; cur = cur.GetParent())
            if (cur.IsInsideTree() && cur.GetWindow() is { } win && GodotObject.IsInstanceValid(win))
                return win;
        return (Engine.GetMainLoop() as SceneTree)?.Root;
    }

    private static Vector2 ScreenSize(Control screen, Vector2 fallback)
    {
        if (screen.Size is { X: > 1f, Y: > 1f }) return screen.Size;
        return screen.GetParent() is Control { Size: { X: > 1f, Y: > 1f } } parent ? parent.Size : fallback;
    }

    private static int CountOf(Control screen, string field) =>
        screen.GetType().GetField(field, InstAll)?.GetValue(screen) is IEnumerable list ? list.Cast<object>().Count() : 0;
}
