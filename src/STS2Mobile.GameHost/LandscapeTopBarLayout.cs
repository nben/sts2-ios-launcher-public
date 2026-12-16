using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Phone-sized landscape layout for <c>NTopBar</c> (including inline potions and Safe Area / Full Screen notch clearance)
/// and <c>NRelicInventory</c>. Captures desktop snapshots before modifying controls so switching to Portrait Mode restores
/// the exact desktop baseline first.
/// </summary>
internal sealed class LandscapeTopBarLayout
{
    public const string TopBarTypeName = "MegaCrit.Sts2.Core.Nodes.CommonUi.NTopBar";
    public const string RelicInventoryTypeName = "MegaCrit.Sts2.Core.Nodes.Relics.NRelicInventory";
    private const string PotionTypeName = "MegaCrit.Sts2.Core.Nodes.Potions.NPotion";
    private const float DesktopRelicSize = 68f;
    private const int TopBarNumberFontSize = 36;
    private const float TopBarIconWidth = 48f;
    private const float PortraitTipSize = 88f;
    private const float PortraitFaceScale = 1.25f;
    private const float AscensionBadgeSize = 48f;
    private const float AscensionBadgeScale = 1.35f;
    private const float AscensionBadgeGap = 6f;

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _fontSizes = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _richFontSizes = new();
    private readonly Dictionary<ulong, (int Min, int Max)> _fontLimits = new();
    private readonly Dictionary<ulong, Vector2> _relicOriginalPos = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    private readonly HashSet<ulong> _wiredTopBars = new();
    private readonly HashSet<ulong> _wiredPotionHolders = new();
    private readonly HashSet<ulong> _wiredInventories = new();
    private ulong _topBarId;
    private ulong _relicsId;
    private Action? _onQueueApply;

    public void SetQueueApply(Action queueApply) => _onQueueApply = queueApply;

    public void Track(Node node)
    {
        if (node is not Control control) return;
        string? fullName = control.GetType().FullName;
        if (fullName == TopBarTypeName) _topBarId = control.GetInstanceId();
        else if (fullName == RelicInventoryTypeName) _relicsId = control.GetInstanceId();
    }

    public void Apply(Window root)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        if (_topBarId != 0 && GodotObject.InstanceFromId(_topBarId) is Control topBar &&
            GodotObject.IsInstanceValid(topBar) && topBar.IsInsideTree())
        {
            LayoutTopBar(topBar, safe);
        }
        if (_relicsId != 0 && GodotObject.InstanceFromId(_relicsId) is FlowContainer relics &&
            GodotObject.IsInstanceValid(relics) && relics.IsInsideTree())
        {
            LayoutRelicInventory(relics, safe);
        }
    }

    public void OnProcessFrame()
    {
        // Keep the hidden top bar and relic strip wholly off the top edge when desktop slides them up by desktop heights.
        if (_topBarId != 0 && GodotObject.InstanceFromId(_topBarId) is Control topBar &&
            GodotObject.IsInstanceValid(topBar) && topBar.IsInsideTree() &&
            topBar.Position.Y < -50f && topBar.Position.Y > -150f)
        {
            FieldInfo? tweenField = topBar.GetType().GetField("_hideTween", BindingFlags.Instance | BindingFlags.NonPublic);
            if (tweenField?.GetValue(topBar) is not Tween tween || !tween.IsValid() || !tween.IsRunning())
                topBar.Position = new Vector2(topBar.Position.X, -160f);
        }
        if (_relicsId != 0 && GodotObject.InstanceFromId(_relicsId) is Control relics &&
            GodotObject.IsInstanceValid(relics) && relics.IsInsideTree() &&
            relics.Position.Y < 20f && relics.Position.Y > -240f)
        {
            FieldInfo? tweenField = relics.GetType().GetField("_hideTween", BindingFlags.Instance | BindingFlags.NonPublic);
            if (tweenField?.GetValue(relics) is not Tween tween || !tween.IsValid() || !tween.IsRunning())
                relics.Position = new Vector2(relics.Position.X, -260f);
        }
    }

    public float CurrentRelicsBottomY()
    {
        if (_relicsId != 0 && GodotObject.InstanceFromId(_relicsId) is FlowContainer relics &&
            GodotObject.IsInstanceValid(relics) && relics.IsInsideTree() && relics.IsVisibleInTree())
        {
            float bottom = LandscapeLayoutMath.TopBarHeight + 8f;
            foreach (Node child in relics.GetChildren())
            {
                if (child is Control holder && holder.IsVisibleInTree() && !holder.IsQueuedForDeletion())
                    bottom = Math.Max(bottom, holder.GetGlobalRect().End.Y);
            }
            return bottom;
        }
        return LandscapeLayoutMath.RelicBandBottom;
    }

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontSizes(_fontSizes);
        LandscapeSafeArea.RestoreRichFontSizes(_richFontSizes);
        LandscapeSafeArea.RestoreFontLimits(_fontLimits);

        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();

        if (_topBarId != 0 && GodotObject.InstanceFromId(_topBarId) is Control topBar && GodotObject.IsInstanceValid(topBar))
        {
            if (topBar.GetNodeOrNull<HBoxContainer>("%PotionContainer/MarginContainer/PotionHolders") is { } holdersBox)
            {
                foreach (Node child in holdersBox.GetChildren())
                {
                    if (child is not Control holder) continue;
                    holder.CustomMinimumSize = new Vector2(60f, 60f);
                    ScaleChildPotions(holder, 0.9f);
                }
            }
        }

        if (_relicsId != 0 && GodotObject.InstanceFromId(_relicsId) is FlowContainer relics && GodotObject.IsInstanceValid(relics))
        {
            if (_relicOriginalPos.TryGetValue(_relicsId, out Vector2 origPos))
            {
                SetRelicOriginalPos(relics, origPos);
                if (relics.Position.Y >= 0f) relics.Position = origPos;
            }
            foreach (Control holder in GetRelicHolders(relics))
            {
                holder.CustomMinimumSize = new Vector2(DesktopRelicSize, DesktopRelicSize);
                if ((holder.GetNodeOrNull<Control>("%Relic") ?? holder.GetNodeOrNull<Control>("Relic")) is { } relicNode)
                {
                    relicNode.PivotOffset = Vector2.Zero;
                    relicNode.Scale = Vector2.One;
                }
            }
        }
        _relicOriginalPos.Clear();
    }

    public void Detach()
    {
        Restore();
        _wiredTopBars.Clear();
        _wiredPotionHolders.Clear();
        _wiredInventories.Clear();
        _topBarId = 0;
        _relicsId = 0;
    }

    public void PruneDead()
    {
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (ulong id in _fontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _fontSizes.Remove(id);
        foreach (ulong id in _richFontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _richFontSizes.Remove(id);
        foreach (ulong id in _fontLimits.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _fontLimits.Remove(id);
        foreach (ulong id in _relicOriginalPos.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _relicOriginalPos.Remove(id);
        _hitTargets.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _hitHolders.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _wiredTopBars.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _wiredPotionHolders.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _wiredInventories.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        if (_topBarId != 0 && !GodotObject.IsInstanceIdValid(_topBarId)) _topBarId = 0;
        if (_relicsId != 0 && !GodotObject.IsInstanceIdValid(_relicsId)) _relicsId = 0;
    }

    private void LayoutTopBar(Control topBar, LandscapeSafeBounds safe)
    {
        WireTopBarSignals(topBar);
        int potionCount = 3;
        if (topBar.GetNodeOrNull<HBoxContainer>("%PotionContainer/MarginContainer/PotionHolders") is { } holdersBox)
            potionCount = Math.Max(1, holdersBox.GetChildren().OfType<Control>().Count(c => !c.IsQueuedForDeletion()));
        bool hasTimer = topBar.GetNodeOrNull<Control>("%TimerContainer") is { Visible: true };
        LandscapeTopBarMetrics metrics = LandscapeLayoutMath.ComputeTopBar(safe, potionCount, hasTimer);

        if (topBar.GetNodeOrNull<Control>("%BgImage") is { } bgImage)
        {
            Capture(bgImage);
            bgImage.OffsetTop = -12f;
            bgImage.OffsetBottom = metrics.BgBottom;
        }

        if (topBar.GetNodeOrNull<HBoxContainer>("RightAlignedStuff") is { } rightBox)
        {
            Capture(rightBox);
            rightBox.AnchorLeft = 1f;
            rightBox.AnchorRight = 1f;
            rightBox.OffsetLeft = -(metrics.RightInset + metrics.RightWidth);
            rightBox.OffsetRight = -metrics.RightInset;
            rightBox.OffsetTop = 0f;
            rightBox.OffsetBottom = metrics.BarHeight;
            rightBox.AddThemeConstantOverride("separation", 4);

            foreach (string btnName in new[] { "%Map", "%Deck", "%PauseButton" })
            {
                if (topBar.GetNodeOrNull<Control>(btnName) is not { } btn) continue;
                Capture(btn);
                btn.CustomMinimumSize = new Vector2(metrics.ButtonWidth, metrics.BarHeight);
                if (btn.IsClass("MarginContainer"))
                {
                    // Keep the inner 64x64 icon box centred so the settings gear turns in place.
                    int spareX = (int)metrics.ButtonWidth - 64;
                    int spareY = (int)metrics.BarHeight - 64;
                    btn.AddThemeConstantOverride("margin_left", spareX / 2);
                    btn.AddThemeConstantOverride("margin_right", spareX - spareX / 2);
                    btn.AddThemeConstantOverride("margin_top", spareY / 2);
                    btn.AddThemeConstantOverride("margin_bottom", spareY - spareY / 2);
                }
                else if (btn.GetNodeOrNull<Control>("DeckCardCount") is { } deckCount)
                {
                    int orig = LandscapeSafeArea.OriginalFontSize(deckCount, _fontSizes);
                    LandscapeSafeArea.SetFontSize(deckCount, (int)MathF.Round(orig * 1.2f), _fontSizes);
                }
                LandscapeSafeArea.EnsureHitPad(btn, metrics.ButtonWidth, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
            }
        }

        if (topBar.GetNodeOrNull<HBoxContainer>("LeftAlignedStuff") is { } leftBox)
        {
            Capture(leftBox);
            leftBox.AnchorLeft = 0f;
            leftBox.AnchorRight = 1f;
            leftBox.OffsetLeft = metrics.LeftOffset;
            leftBox.OffsetRight = -(metrics.RightInset + metrics.RightWidth + 12f);
            leftBox.OffsetTop = 0f;
            leftBox.OffsetBottom = metrics.BarHeight;
            leftBox.AddThemeConstantOverride("separation", 10);

            LayoutPortrait(topBar, leftBox);

            if (topBar.GetNodeOrNull<Control>("%TopBarHp") is { } hpBox)
            {
                Capture(hpBox);
                hpBox.CustomMinimumSize = new Vector2(0f, metrics.BarHeight);
                hpBox.AddThemeConstantOverride("separation", 4);
                if (hpBox.GetNodeOrNull<Control>("HpIcon") is { } hpIcon)
                {
                    Capture(hpIcon);
                    hpIcon.CustomMinimumSize = new Vector2(TopBarIconWidth, metrics.BarHeight);
                }
                if (topBar.GetNodeOrNull<Control>("%HpLabel") is { } hpLabel)
                {
                    Capture(hpLabel);
                    hpLabel.CustomMinimumSize = new Vector2(0f, metrics.BarHeight);
                    LandscapeSafeArea.SetFontSize(hpLabel, TopBarNumberFontSize, _fontSizes);
                }
                LandscapeSafeArea.EnsureHitPad(hpBox, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
            }

            if (topBar.GetNodeOrNull<Control>("%TopBarGold") is { } goldBox)
            {
                Capture(goldBox);
                goldBox.CustomMinimumSize = new Vector2(LandscapeLayoutMath.MinTarget, metrics.BarHeight);
                goldBox.AddThemeConstantOverride("separation", 4);
                if (goldBox.GetNodeOrNull<Control>("GoldIcon") is { } goldIcon)
                {
                    Capture(goldIcon);
                    goldIcon.CustomMinimumSize = new Vector2(TopBarIconWidth, metrics.BarHeight);
                }
                if (topBar.GetNodeOrNull<Control>("%GoldLabel") is { } goldLabel)
                {
                    Capture(goldLabel);
                    goldLabel.CustomMinimumSize = new Vector2(0f, metrics.BarHeight);
                    LandscapeSafeArea.SetFontSize(goldLabel, TopBarNumberFontSize, _fontSizes);
                }
                LandscapeSafeArea.EnsureHitPad(goldBox, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
            }

            LayoutPotions(topBar, metrics);

            if (topBar.GetNodeOrNull<Control>("%RoomIcons") is { } roomIcons)
            {
                Capture(roomIcons);
                roomIcons.AddThemeConstantOverride("separation", 40);
                if (roomIcons.GetNodeOrNull<Control>("RoomIconResizer") is { } roomIconResizer)
                {
                    Capture(roomIconResizer, captureVisible: true);
                    roomIconResizer.Visible = false;
                }
                if (topBar.GetNodeOrNull<Control>("%FloorIcon") is { } floorIcon)
                {
                    Capture(floorIcon);
                    floorIcon.CustomMinimumSize = new Vector2(104f, metrics.BarHeight);
                    if (topBar.GetNodeOrNull<Control>("%FloorNumLabel") is { } floorLabel)
                    {
                        Capture(floorLabel);
                        LandscapeSafeArea.SetFontSize(floorLabel, TopBarNumberFontSize, _fontSizes);
                    }
                    LandscapeSafeArea.EnsureHitPad(floorIcon, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
                }
                if (topBar.GetNodeOrNull<Control>("%BossIcon") is { } bossIcon)
                {
                    Capture(bossIcon);
                    LandscapeSafeArea.EnsureHitPad(bossIcon, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
                }
            }
        }
    }

    /// <summary>
    /// A larger character portrait, with the Ascension badge beside it instead of over the face (the desktop corner badge
    /// covers most of the face at phone size). Room for the badge is kept only while it shows.
    /// </summary>
    private void LayoutPortrait(Control topBar, Control leftBox)
    {
        if (topBar.GetNodeOrNull<Control>("%TopBarPortraitTip") is not { } portraitTip) return;
        Capture(portraitTip);
        portraitTip.CustomMinimumSize = new Vector2(PortraitTipSize, PortraitTipSize);
        LandscapeSafeArea.EnsureHitPad(portraitTip, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);

        if (topBar.GetNodeOrNull<Control>("%TopBarPortrait") is { } face)
        {
            Capture(face);
            face.PivotOffset = face.Size * 0.5f;
            face.Scale = new Vector2(PortraitFaceScale, PortraitFaceScale);
        }

        float badgeRoom = 0f;
        if (topBar.GetNodeOrNull<Control>("%AscensionIcon") is { } badge)
        {
            Capture(badge);
            badge.AnchorLeft = 1f;
            badge.AnchorRight = 1f;
            badge.AnchorTop = 0.5f;
            badge.AnchorBottom = 0.5f;
            badge.OffsetLeft = AscensionBadgeGap;
            badge.OffsetRight = AscensionBadgeGap + AscensionBadgeSize;
            badge.OffsetTop = -AscensionBadgeSize * 0.5f;
            badge.OffsetBottom = AscensionBadgeSize * 0.5f;
            badge.PivotOffset = new Vector2(0f, AscensionBadgeSize * 0.5f);
            badge.Scale = new Vector2(AscensionBadgeScale, AscensionBadgeScale);
            if (badge.Visible) badgeRoom = AscensionBadgeGap + AscensionBadgeSize * AscensionBadgeScale;
            if (topBar.GetNodeOrNull<Control>("%AscensionLabel") is { } level)
            {
                // Two digits at 11 pt would run past the game's number box, 28 units of the 48-unit badge.
                Capture(level);
                level.OffsetLeft = 2f;
                level.OffsetRight = -2f;
                LandscapeSafeArea.EnsureReadableLabel(level, _fontSizes, _richFontSizes, _fontLimits);
            }
        }

        if (leftBox.GetNodeOrNull<Control>("PortraitContainer") is { } portraitContainer)
        {
            Capture(portraitContainer);
            portraitContainer.AddThemeConstantOverride("margin_left", 4);
            portraitContainer.AddThemeConstantOverride("margin_right", 14 + (int)MathF.Ceiling(badgeRoom));
            portraitContainer.AddThemeConstantOverride("margin_top", 8);
            portraitContainer.AddThemeConstantOverride("margin_bottom", 8);
        }
    }

    private void LayoutPotions(Control topBar, LandscapeTopBarMetrics metrics)
    {
        if (topBar.GetNodeOrNull<Control>("%PotionContainer") is { } potionContainer)
        {
            Capture(potionContainer);
            potionContainer.CustomMinimumSize = new Vector2(0f, metrics.BarHeight);
            potionContainer.AddThemeConstantOverride("margin_top", 2);
            potionContainer.AddThemeConstantOverride("margin_bottom", 2);
        }
        if (topBar.GetNodeOrNull<Control>("%PotionContainer/MarginContainer") is { } trayMargin)
        {
            Capture(trayMargin);
            trayMargin.AddThemeConstantOverride("margin_left", 8);
            trayMargin.AddThemeConstantOverride("margin_right", 8);
            trayMargin.AddThemeConstantOverride("margin_top", 0);
            trayMargin.AddThemeConstantOverride("margin_bottom", 0);
        }
        if (topBar.GetNodeOrNull<HBoxContainer>("%PotionContainer/MarginContainer/PotionHolders") is not { } holdersBox) return;
        Capture(holdersBox);
        float slot = metrics.PotionSlotSize;
        holdersBox.AddThemeConstantOverride("separation", (int)MathF.Ceiling(LandscapeLayoutMath.MinTarget - slot));
        foreach (Node child in holdersBox.GetChildren())
        {
            if (child is not Control holder || holder.IsQueuedForDeletion()) continue;
            Capture(holder);
            holder.CustomMinimumSize = new Vector2(slot, slot);
            holder.Size = new Vector2(slot, slot);
            WirePotionHolder(holder);
            if (holder.GetNodeOrNull<Control>("%EmptyIcon") is { } emptyIcon)
            {
                Capture(emptyIcon);
                emptyIcon.AnchorLeft = emptyIcon.AnchorRight = emptyIcon.AnchorTop = emptyIcon.AnchorBottom = 0.5f;
                emptyIcon.OffsetLeft = emptyIcon.OffsetTop = -30f;
                emptyIcon.OffsetRight = emptyIcon.OffsetBottom = 30f;
            }
            ScaleChildPotions(holder, metrics.PotionPictureScale);
            LandscapeSafeArea.EnsureHitPad(holder, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
        }
    }

    private void LayoutRelicInventory(FlowContainer inventory, LandscapeSafeBounds safe)
    {
        WireRelicInventorySignals(inventory);
        Capture(inventory);
        SaveRelicOriginalPos(inventory);

        LandscapeTopBarMetrics metrics = LandscapeLayoutMath.ComputeTopBar(safe, potionCount: 3, hasTimer: false);
        inventory.AnchorLeft = 0f;
        inventory.AnchorRight = 1f;
        inventory.AnchorTop = 0f;
        inventory.AnchorBottom = 0f;
        inventory.OffsetLeft = metrics.RelicLeftOffset;
        inventory.OffsetRight = -metrics.RelicRightInset;
        inventory.OffsetTop = metrics.RelicTopY;
        inventory.OffsetBottom = metrics.RelicTopY + 2f * metrics.RelicSize + 2f * LandscapeLayoutMath.RelicGap;
        inventory.AddThemeConstantOverride("h_separation", (int)LandscapeLayoutMath.RelicGap);
        inventory.AddThemeConstantOverride("v_separation", (int)LandscapeLayoutMath.RelicGap);

        var origin = new Vector2(metrics.RelicLeftOffset, metrics.RelicTopY);
        SetRelicOriginalPos(inventory, origin);
        if (inventory.Position.Y >= 0f)
            inventory.Position = origin;

        float scale = metrics.RelicSize / DesktopRelicSize;
        foreach (Control holder in GetRelicHolders(inventory))
        {
            holder.CustomMinimumSize = new Vector2(metrics.RelicSize, metrics.RelicSize);
            if ((holder.GetNodeOrNull<Control>("%Relic") ?? holder.GetNodeOrNull<Control>("Relic")) is { } relicNode)
            {
                relicNode.PivotOffset = Vector2.Zero;
                relicNode.Scale = new Vector2(scale, scale);
            }
            LandscapeSafeArea.EnsureHitPad(holder, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true, topLimit: metrics.RelicTopY - 4f);
        }
    }

    private void WireTopBarSignals(Control topBar)
    {
        if (!_wiredTopBars.Add(topBar.GetInstanceId())) return;
        if (topBar.GetNodeOrNull<Control>("%PotionContainer/MarginContainer/PotionHolders") is { } holdersBox)
            holdersBox.ChildOrderChanged += () => _onQueueApply?.Invoke();
        if (topBar.GetNodeOrNull<Control>("%AscensionIcon") is { } badge)
            badge.VisibilityChanged += () => _onQueueApply?.Invoke();
        if (topBar.GetNodeOrNull<Control>("%TimerContainer") is { } timer)
            timer.VisibilityChanged += () => _onQueueApply?.Invoke();
        if (topBar.GetNodeOrNull<Control>("%BossIcon") is { } bossIcon)
            bossIcon.VisibilityChanged += () => _onQueueApply?.Invoke();
        if (topBar.GetNodeOrNull<Control>("%BossIcon/Icon") is { } bossTexture)
        {
            foreach (CanvasItem existing in bossTexture.GetChildren().OfType<CanvasItem>())
                existing.VisibilityChanged += () => _onQueueApply?.Invoke();
            bossTexture.ChildEnteredTree += child =>
            {
                if (child is CanvasItem item) item.VisibilityChanged += () => _onQueueApply?.Invoke();
                _onQueueApply?.Invoke();
            };
        }
    }

    private void WirePotionHolder(Control holder)
    {
        if (!_wiredPotionHolders.Add(holder.GetInstanceId())) return;
        holder.ChildOrderChanged += () => _onQueueApply?.Invoke();
    }

    private void WireRelicInventorySignals(FlowContainer inventory)
    {
        if (!_wiredInventories.Add(inventory.GetInstanceId())) return;
        inventory.ChildOrderChanged += () => _onQueueApply?.Invoke();
        if (inventory.HasSignal("RelicsChanged"))
            inventory.Connect("RelicsChanged", Callable.From(() => _onQueueApply?.Invoke()));
    }

    private static void ScaleChildPotions(Control holder, float scale)
    {
        var potionScale = new Vector2(scale, scale);
        holder.GetType().GetField("_potionScale", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(holder, potionScale);
        if (holder.GetNodeOrNull<Control>("%EmptyIcon") is { } emptyIcon)
        {
            emptyIcon.PivotOffset = new Vector2(30f, 30f);
            emptyIcon.Scale = potionScale;
        }
        foreach (Node child in holder.GetChildren())
        {
            if (child is Control control && control.GetType().FullName == PotionTypeName)
            {
                control.PivotOffset = new Vector2(30f, 30f);
                control.Scale = potionScale;
            }
        }
    }

    private static List<Control> GetRelicHolders(FlowContainer inventory)
    {
        var list = new List<Control>();
        foreach (Node child in inventory.GetChildren())
            if (child is Control control && !control.IsQueuedForDeletion() && control.Name != "PortraitRelicPager")
                list.Add(control);
        return list;
    }

    private void SaveRelicOriginalPos(FlowContainer inventory)
    {
        ulong id = inventory.GetInstanceId();
        if (_relicOriginalPos.ContainsKey(id)) return;
        if (inventory.GetType().GetField("_originalPos", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(inventory) is Vector2 pos)
            _relicOriginalPos[id] = pos;
    }

    private static void SetRelicOriginalPos(FlowContainer inventory, Vector2 pos) =>
        inventory.GetType().GetField("_originalPos", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(inventory, pos);

    private PortraitControlSnapshot Capture(Control control, bool captureVisible = false)
    {
        ulong id = control.GetInstanceId();
        if (_snapshots.TryGetValue(id, out PortraitControlSnapshot? existing)) return existing;
        var created = new PortraitControlSnapshot(control, captureVisible);
        _snapshots[id] = created;
        return created;
    }
}
