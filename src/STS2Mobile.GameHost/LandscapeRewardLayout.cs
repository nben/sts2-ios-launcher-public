using System;
using System.Collections.Generic;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal sealed class LandscapeRewardLayout
{
    private const float ReadingScale = 1.3f;
    private const float OuterMargin = 32f;
    private readonly Dictionary<ulong, RewardScreen> _screens = new();

    public void Track(Node node)
    {
        if (node is not Control screen) return;
        if (_screens.Count > 0 && screen.GetType().Name == "NHoverTipSet")
        {
            // The game adds the set to the tree before assigning its owner and laying out the columns.
            Callable.From(() => TrackTip(screen)).CallDeferred();
            return;
        }
        if (screen.GetType().FullName != PortraitBetweenLayout.CardRewardTypeName) return;
        ulong id = screen.GetInstanceId();
        if (_screens.ContainsKey(id)) return;
        var reward = new RewardScreen(screen, () => _screens.Remove(id));
        _screens.Add(id, reward);
        screen.TreeExiting += reward.OnTreeExiting;
        // Apply before AfterOverlayOpened starts its opening tweens so cards and banner never jolt on frame 1.
        if (screen.IsNodeReady())
        {
            if (!SafeAreaCanvas.IsPortrait) reward.Apply();
        }
        else
        {
            screen.Connect(Node.SignalName.Ready, Callable.From(() =>
            {
                if (!SafeAreaCanvas.IsPortrait && GodotObject.IsInstanceValid(screen) && screen.IsInsideTree())
                    reward.Apply();
            }), (uint)GodotObject.ConnectFlags.OneShot);
        }
    }

    private void TrackTip(Control set)
    {
        if (!GodotObject.IsInstanceValid(set) || !set.IsInsideTree() || set.IsQueuedForDeletion() ||
            set.Get("_owner").AsGodotObject() is not Control owner || owner.GetParent() is not Control row ||
            row.Name != "CardRow" || row.GetParent()?.GetParent() is not Control screen ||
            !_screens.TryGetValue(screen.GetInstanceId(), out RewardScreen? reward) ||
            owner.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) return;
        reward.SetTip(set, hitbox);
    }

    public void Apply()
    {
        foreach (RewardScreen reward in _screens.Values) reward.Apply();
    }

    public void Restore()
    {
        foreach (RewardScreen reward in _screens.Values) reward.Restore();
    }

    public void Detach()
    {
        foreach (RewardScreen reward in _screens.Values) reward.Detach();
        _screens.Clear();
    }

    private sealed class RewardScreen(Control screen, Action remove)
    {
        private readonly HashSet<ulong> _liftedBanners = new();
        private Control? _row;
        private Control? _banner;
        private Control? _title;
        private Control? _tips, _hitbox, _tipAnchor;
        private (Vector2 Canvas, Vector2 Title, int Offers, ScreenFit Fit) _geometry;
        private Vector2 _rowScale;
        private float _sideMargin;
        private float _rowTop, _rowBottom;
        private Vector2 _titleScale, _titlePivot;

        public void OnTreeExiting()
        {
            Detach();
            remove();
        }

        public void Detach()
        {
            Restore();
            if (GodotObject.IsInstanceValid(screen)) screen.TreeExiting -= OnTreeExiting;
        }

        public void Apply()
        {
            if (!GodotObject.IsInstanceValid(screen) || !screen.IsNodeReady() || !screen.IsVisibleInTree() || screen.Size.X <= screen.Size.Y) return;
            if (_row == null)
            {
                if (screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row ||
                    screen.GetNodeOrNull<Control>("UI/Banner") is not { } banner ||
                    banner.GetNodeOrNull<Control>("Label") is not { } title) return;
                _row = row;
                _banner = banner;
                _title = title;
                _rowScale = row.Scale;
                _rowTop = row.OffsetTop;
                _rowBottom = row.OffsetBottom;
                _titleScale = title.Scale;
                _titlePivot = title.PivotOffset;
            }

            if (!GodotObject.IsInstanceValid(_row) || !GodotObject.IsInstanceValid(_banner) || !GodotObject.IsInstanceValid(_title)) return;
            int offers = 0;
            foreach (Node child in _row.GetChildren())
                if (!child.IsQueuedForDeletion()) offers++;
            if (offers == 0) return;
            var geometry = (screen.Size, _title!.Size, offers, SafeAreaCanvas.ScreenFit);
            if (geometry == _geometry) return;
            float inset = SafeAreaCanvas.ScreenFit == ScreenFit.FullScreen
                ? screen.Size.X * (float)SafeAreaCanvas.SideInset() : 0f;
            _sideMargin = inset + OuterMargin;
            float width = screen.Size.X - 2f * _sideMargin;
            if (width <= 0f) return;

            // The game spaces reward centers 350 units apart. Include the selected card's 328-unit outline.
            float rowWidth = (350f * (offers - 1) + 328f) * _rowScale.X;
            if (rowWidth <= 0f) return;
            Vector2 scale = _rowScale * Math.Min(ReadingScale, width / rowWidth);
            if (_row.Scale != scale) _row.Scale = scale;

            // The 450-unit selection outline needs clearance above the alternatives' resting top at center + 344.
            float lift = Math.Max(0f, _rowTop + 225f * scale.Y + 16f - 344f);
            if (_row.OffsetTop != _rowTop - lift) _row.OffsetTop = _rowTop - lift;
            if (_row.OffsetBottom != _rowBottom - lift) _row.OffsetBottom = _rowBottom - lift;

            Control titleLabel = _title!;
            Vector2 pivot = titleLabel.Size * 0.5f;
            Vector2 titleScale = _titleScale * ReadingScale;
            if (titleLabel.PivotOffset != pivot) titleLabel.PivotOffset = pivot;
            if (titleLabel.Scale != titleScale) titleLabel.Scale = titleScale;
            // Reserve room for the full localized title above the selected card at its largest hover size.
            float titleBottom = -PortraitBetweenLayout.BannerTopOffset + titleLabel.Position.Y +
                pivot.Y + (titleLabel.Size.Y - pivot.Y) * titleScale.Y;
            float cardTop = _rowTop - lift - 225f * scale.Y;
            PortraitBetweenLayout.LiftBanner(_banner, screen.Size, Math.Max(0f, titleBottom + 18f - cardTop), _liftedBanners);
            _geometry = geometry;
            AlignTip();
        }

        public void SetTip(Control set, Control hitbox)
        {
            if (_tips != set) _tipAnchor = null;
            _tips = set;
            _hitbox = hitbox;
            if (_row != null && !SafeAreaCanvas.IsPortrait) AlignTip();
        }

        private void AlignTip()
        {
            if (!GodotObject.IsInstanceValid(_tips) || !_tips!.IsInsideTree() || _tips.IsQueuedForDeletion() ||
                !GodotObject.IsInstanceValid(_hitbox) || !_hitbox!.IsInsideTree() ||
                !_tips.HasMethod("SetAlignment")) return;
            // SetAlignment reads the anchor's local width. The reward hitbox inherits its width from two scaled parents.
            if (_tipAnchor == null)
            {
                _tipAnchor = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
                _tips.AddChild(_tipAnchor);
            }
            Rect2 bounds = _hitbox.GetGlobalRect().Grow(20f);
            _tipAnchor.Size = bounds.Size;
            _tipAnchor.GlobalPosition = bounds.Position;
            Rect2 view = screen.GetGlobalRect();
            float leftRoom = bounds.Position.X - view.Position.X - _sideMargin;
            float rightRoom = view.End.X - bounds.End.X - _sideMargin;
            var text = _tips.GetNodeOrNull<FlowContainer>("textHoverTipContainer");
            float needed = text?.Size.X ?? 0f;
            // Put the keyword beside the outside card when that margin can hold it, leaving the other offers visible.
            bool left = leftRoom < rightRoom ? leftRoom >= needed : rightRoom < needed;
            if (text != null) text.ReverseFill = left;
            const int alignLeft = 1, alignRight = 2;
            _tips.Call("SetAlignment", _tipAnchor, left ? alignLeft : alignRight);
            if (text == null) return;
            float textX = left ? bounds.Position.X - needed : bounds.End.X;
            text.GlobalPosition = new Vector2(textX, text.GlobalPosition.Y);

            if (_tips.GetNodeOrNull<Control>("cardHoverTipContainer") is not { } cards || cards.GetChildCount() == 0) return;
            Vector2 size = cards.Size;
            float x = left ? bounds.End.X : bounds.Position.X - size.X;
            float y = cards.GlobalPosition.Y;
            if (size.X > (left ? rightRoom : leftRoom))
            {
                // A generated card at the display edge goes under its keyword, or alongside a tall keyword list.
                const float gap = 8f;
                float below = text.GetGlobalRect().End.Y + gap;
                if (below + size.Y <= bounds.End.Y)
                {
                    x = left ? bounds.Position.X - size.X : bounds.End.X;
                    y = below;
                }
                else
                    x = left ? textX - gap - size.X : textX + needed + gap;
            }
            cards.GlobalPosition = new Vector2(x, y);
        }

        public void Restore()
        {
            if (_row == null) return;
            if (GodotObject.IsInstanceValid(_row))
            {
                _row.Scale = _rowScale;
                _row.OffsetTop = _rowTop;
                _row.OffsetBottom = _rowBottom;
            }
            if (GodotObject.IsInstanceValid(_title))
            {
                _title!.Scale = _titleScale;
                _title.PivotOffset = _titlePivot;
            }
            PortraitBetweenLayout.RestoreBanners(_liftedBanners);
            if (GodotObject.IsInstanceValid(_tipAnchor)) _tipAnchor!.QueueFree();
            _tipAnchor = null;
            if (GodotObject.IsInstanceValid(_tips) && _tips!.IsInsideTree() && !_tips.IsQueuedForDeletion() &&
                GodotObject.IsInstanceValid(_hitbox) && _hitbox!.IsInsideTree() &&
                _tips.HasMethod("SetAlignmentForCardHolder"))
                _tips.Call("SetAlignmentForCardHolder", _hitbox.GetParent());
            _geometry = default;
            _row = null;
            _banner = null;
            _title = null;
        }
    }
}
