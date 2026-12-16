using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Phone-sized landscape layouts for between-fight screens: Rewards, Shop, Relic/Treasure choices,
/// Deck/Pile/Selection Card Grids (including sort row and footer controls), Events and Ancients,
/// Rest Site, and Back/Proceed safe-area touch pads. Captures desktop originals so Portrait Mode
/// switches restore them without scaling anything twice.
/// </summary>
internal sealed class LandscapeBetweenLayout
{
    public const string DeckViewTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NDeckViewScreen";
    public const string CardPileTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NCardPileScreen";
    public const string ChooseRelicTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NChooseARelicSelection";
    public const string TreasureRelicTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection";
    private const string CardGridSelectionBaseName = "NCardGridSelectionScreen";

    private const float ShopContentLeft = 210f;
    private const float ShopContentRight = 1580f;
    private const float ShopContentTop = 150f;
    private const float ShopContentHeight = 660f;
    private const float ShopOpenY = 80f;
    private const float ShopClosedY = -1000f;
    private const float ShopHiddenY = -2200f;
    private const float ShopDialogueLeftReach = 182f;
    private const float ShopDialogueRightReach = 98f;
    private const float ShopItemPadWidth = 116f;
    private const float ShopItemPadHeight = 112f;
    private const float ShopPriceUnits = 32f;
    private const float RewardsBannerTopOverhang = 28f;
    private const float RelicChoiceScale = 1.32f;
    private const int EventTextFontSize = 36;
    private const float AncientOptionMinHeight = 134f;
    private const float AncientDialogueWiden = 120f;
    private const float ProceedLabelWiden = 12f;
    private const float RestChoicesMaxScale = 1.26f;
    private const float RestChoicesMinScale = 0.72f;
    private const float SortRowGap = 8f;
    private const float SortButtonPad = 24f;
    private const float GridHoverScale = 0.88f;
    private const float EventTextRightMargin = 28f;
    private const ulong EventFitSettleFrames = 3;

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _labelFonts = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _richFonts = new();
    private readonly Dictionary<ulong, int> _minFontSizes = new();
    private readonly Dictionary<ulong, int> _maxFontSizes = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    private readonly HashSet<ulong> _rewards = new();
    private readonly HashSet<ulong> _shops = new();
    private readonly Dictionary<ulong, bool> _hiddenMerchantHands = new();
    private readonly Dictionary<ulong, (LandscapeSafeBounds Safe, float TopBand, int SlotSignature)> _shopCache = new();
    private readonly HashSet<ulong> _relicChoices = new();
    private readonly HashSet<ulong> _treasureRelics = new();
    private readonly HashSet<ulong> _grids = new();
    private readonly HashSet<ulong> _gridHosts = new();
    private readonly HashSet<ulong> _events = new();
    private readonly HashSet<ulong> _ancients = new();
    private readonly HashSet<ulong> _restSites = new();
    private readonly HashSet<ulong> _backButtons = new();
    private readonly HashSet<ulong> _proceedButtons = new();
    private readonly Dictionary<ulong, bool> _gridClipContents = new();
    private readonly Dictionary<ulong, float> _ancientContentLifts = new();
    private readonly Dictionary<ulong, (ulong TweenId, float TargetY, ulong StartTicks)> _ancientTweens = new();
    private readonly HashSet<ulong> _wiredReady = new();
    private readonly Dictionary<ulong, (string Text, EventTextFit Fit, ulong ReadyFrame)> _eventFits = new();
    private readonly Dictionary<ulong, (bool FitContent, bool ScrollActive, Control.MouseFilterEnum Filter, Control.GuiInputEventHandler Drag)> _scrollingDescriptions = new();

    public bool Track(Node node)
    {
        if (node is not Control control) return false;
        string? fullName = control.GetType().FullName;
        if (fullName == null) return false;

        switch (fullName)
        {
            case PortraitBetweenLayout.RewardsScreenTypeName:
                _rewards.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.MerchantInventoryTypeName:
            case PortraitBetweenLayout.FakeMerchantInventoryTypeName:
                _shops.Add(control.GetInstanceId());
                return true;
            case ChooseRelicTypeName:
                _relicChoices.Add(control.GetInstanceId());
                return true;
            case TreasureRelicTypeName:
                _treasureRelics.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.CardGridTypeName:
                _grids.Add(control.GetInstanceId());
                return true;
            case DeckViewTypeName:
            case CardPileTypeName:
                _gridHosts.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.EventLayoutTypeName:
                _events.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.AncientLayoutTypeName:
                _ancients.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.RestSiteRoomTypeName:
                _restSites.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.BackButtonTypeName:
                _backButtons.Add(control.GetInstanceId());
                return true;
            case PortraitBetweenLayout.ProceedButtonTypeName:
                _proceedButtons.Add(control.GetInstanceId());
                return true;
        }

        if (control.GetType().BaseType?.Name == CardGridSelectionBaseName)
        {
            _gridHosts.Add(control.GetInstanceId());
            return true;
        }
        return false;
    }

    public bool LayoutOnAdd(Control control, Window? root = null, float relicsBottomY = 0f)
    {
        string? fullName = control.GetType().FullName;
        if (fullName == PortraitBetweenLayout.AncientDialogueLineTypeName)
        {
            LayoutAncientDialogueLine(control);
            return true;
        }
        if (fullName == PortraitBetweenLayout.EventOptionTypeName)
        {
            LayoutEventOption(control);
            return true;
        }
        if (control is Label && control.Name == "Epithet" && control.GetParent()?.GetType().Name == "NAncientNameBanner")
        {
            LayoutAncientEpithet(control);
            return true;
        }
        if (fullName == PortraitBetweenLayout.RewardsScreenTypeName)
        {
            // Apply resting scale and offsets on Ready, before NOverlayStack.Push calls AfterOverlayShown,
            // so the game's opening slide-in targets the final landscape position instead of desktop y.
            ulong id = control.GetInstanceId();
            if (_wiredReady.Add(id))
            {
                control.Connect(Node.SignalName.Ready, Callable.From(() =>
                {
                    if (SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(control) || !control.IsInsideTree()) return;
                    Window? win = root != null && GodotObject.IsInstanceValid(root) ? root : control.GetWindow();
                    if (win == null) return;
                    float topBand = Math.Max(LandscapeLayoutMath.RelicBandBottom, relicsBottomY);
                    LayoutRewards(control, LandscapeSafeArea.Measure(win), topBand);
                }), (uint)GodotObject.ConnectFlags.OneShot);
            }
            return true;
        }
        if (fullName == PortraitBetweenLayout.AncientLayoutTypeName)
        {
            // Lift ContentContainer right after _Ready captures _originalContentContainerHeight and before
            // SetDialogueLineAndAnimate computes its slide-in target.
            ulong id = control.GetInstanceId();
            if (_wiredReady.Add(id))
            {
                control.Connect(Node.SignalName.Ready, Callable.From(() =>
                {
                    if (SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(control) || !control.IsInsideTree()) return;
                    Window? win = root != null && GodotObject.IsInstanceValid(root) ? root : control.GetWindow();
                    if (win == null) return;
                    LiftAncientContentBox(control, LandscapeSafeArea.Measure(win));
                }), (uint)GodotObject.ConnectFlags.OneShot);
            }
            return true;
        }
        return false;
    }

    public void Apply(Window root, float relicsBottomY)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        float topBand = Math.Max(LandscapeLayoutMath.RelicBandBottom, relicsBottomY);

        foreach (ulong id in _rewards)
            if (GetLive(id) is { } screen) LayoutRewards(screen, safe, topBand);
        foreach ((ulong id, bool wasVisible) in _hiddenMerchantHands)
            if (GodotObject.InstanceFromId(id) is CanvasItem hand && GodotObject.IsInstanceValid(hand))
                hand.Visible = wasVisible;
        _hiddenMerchantHands.Clear();
        _shopCache.Clear();

        foreach (ulong id in _shops)
            if (GetLive(id) is { } shop) LayoutShop(shop, safe, topBand);
        foreach (ulong id in _relicChoices)
            if (GetLive(id) is { } screen) LayoutRelicChoice(screen);
        foreach (ulong id in _treasureRelics)
            if (GetLive(id) is { } screen) LayoutTreasureRelic(screen);
        foreach (ulong id in _grids)
            if (GetLive(id) is { } grid) LayoutCardGrid(grid, safe, topBand);
        foreach (ulong id in _gridHosts)
            if (GetLive(id) is { } host) LayoutGridHostFooter(host, safe);
        foreach (ulong id in _events)
            if (GetLive(id) is { } ev) LayoutEvent(ev, safe, topBand);
        foreach (ulong id in _ancients)
            if (GetLive(id) is { } ancient) LayoutAncient(ancient, safe);
        foreach (ulong id in _restSites)
            if (GetLive(id) is { } rest) LayoutRestSite(rest, safe);
        foreach (ulong id in _backButtons)
            if (GetLive(id) is { } back) LayoutBackButton(back, safe);
        foreach (ulong id in _proceedButtons)
            if (GetLive(id) is { } proceed) LayoutProceedButton(proceed);
    }

    public void OnProcessFrame(Window root, float relicsBottomY)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        float topBand = Math.Max(LandscapeLayoutMath.RelicBandBottom, relicsBottomY);

        foreach (ulong id in _rewards)
            if (GetVisible(id) is { } screen) LayoutRewards(screen, safe, topBand);
        foreach ((ulong id, bool wasVisible) in _hiddenMerchantHands)
            if (GodotObject.InstanceFromId(id) is CanvasItem hand && GodotObject.IsInstanceValid(hand))
                hand.Visible = wasVisible;
        _hiddenMerchantHands.Clear();
        _shopCache.Clear();

        foreach (ulong id in _shops)
            if (GetVisible(id) is { } shop) UpdateShopFrame(shop, safe, topBand);
        foreach (ulong id in _grids)
            if (GetVisible(id) is { } grid) KeepGridColumns(grid, safe, topBand);
        foreach (ulong id in _gridHosts)
            if (GetVisible(id) is { } host) LayoutGridHostFooter(host, safe);
        foreach (ulong id in _events)
            if (GetVisible(id) is { } ev) KeepEventTextOnScreen(ev, safe, topBand);
        foreach (ulong id in _ancients)
            if (GetVisible(id) is { } ancient) KeepAncientOptionsInside(ancient, safe);
        foreach (ulong id in _restSites)
            if (GetVisible(id) is { } rest) LayoutRestSite(rest, safe);
        foreach (ulong id in _backButtons)
            if (GetVisible(id) is { } back) LayoutBackButton(back, safe);
        foreach (ulong id in _proceedButtons)
            if (GetVisible(id) is { } proceed) LayoutProceedButton(proceed);
    }

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontSizes(_labelFonts);
        LandscapeSafeArea.RestoreRichFontSizes(_richFonts);

        foreach ((ulong id, int minSize) in _minFontSizes)
            if (GodotObject.InstanceFromId(id) is Control label && GodotObject.IsInstanceValid(label))
                label.Set("MinFontSize", minSize);
        _minFontSizes.Clear();

        foreach ((ulong id, int maxSize) in _maxFontSizes)
            if (GodotObject.InstanceFromId(id) is Control label && GodotObject.IsInstanceValid(label))
                label.Set("MaxFontSize", maxSize);
        _maxFontSizes.Clear();

        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();

        foreach ((ulong id, bool wasVisible) in _hiddenMerchantHands)
            if (GodotObject.InstanceFromId(id) is CanvasItem hand && GodotObject.IsInstanceValid(hand))
                hand.Visible = wasVisible;
        _hiddenMerchantHands.Clear();
        _shopCache.Clear();

        foreach (ulong id in _shops)
        {
            if (GetLive(id) is not { } shop || shop.GetNodeOrNull<Control>("%SlotsContainer") is not { } slots) continue;
            bool open = shop.GetType().GetProperty("IsOpen")?.GetValue(shop) is true;
            slots.Position = new Vector2(slots.Position.X, open ? ShopOpenY : ShopClosedY);
        }

        foreach ((ulong id, float lift) in _ancientContentLifts)
            if (GodotObject.InstanceFromId(id) is Control box && GodotObject.IsInstanceValid(box))
                box.Position += new Vector2(0f, lift);
        _ancientContentLifts.Clear();
        _ancientTweens.Clear();

        foreach ((ulong id, var original) in _scrollingDescriptions)
            if (GodotObject.InstanceFromId(id) is RichTextLabel description && GodotObject.IsInstanceValid(description))
                StopDescriptionScroll(description, original);
        _scrollingDescriptions.Clear();
        _eventFits.Clear();

        foreach (ulong id in _grids)
            if (GetLive(id) is { } grid)
            {
                if (_gridClipContents.TryGetValue(id, out bool origClip)) grid.ClipContents = origClip;
                grid.GetType().GetField("_needsReinit", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(grid, true);
            }
        _gridClipContents.Clear();
    }

    public void Detach()
    {
        Restore();
        _rewards.Clear();
        _shops.Clear();
        _relicChoices.Clear();
        _treasureRelics.Clear();
        _grids.Clear();
        _gridHosts.Clear();
        _events.Clear();
        _ancients.Clear();
        _restSites.Clear();
        _backButtons.Clear();
        _proceedButtons.Clear();
        _wiredReady.Clear();
    }

    public void PruneDead()
    {
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (HashSet<ulong> set in new[]
        {
            _hitTargets, _hitHolders, _rewards, _shops, _relicChoices, _treasureRelics,
            _grids, _gridHosts, _events, _ancients, _restSites, _backButtons, _proceedButtons, _wiredReady
        })
            set.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _gridClipContents.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _gridClipContents.Remove(id);
        foreach (ulong id in _ancientContentLifts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _ancientContentLifts.Remove(id);
        foreach (ulong id in _eventFits.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _eventFits.Remove(id);
        foreach (ulong id in _scrollingDescriptions.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _scrollingDescriptions.Remove(id);
        foreach (ulong id in _ancientTweens.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _ancientTweens.Remove(id);
        foreach (ulong id in _hiddenMerchantHands.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _hiddenMerchantHands.Remove(id);
        foreach (ulong id in _shopCache.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _shopCache.Remove(id);
    }

    private void LayoutRewards(Control screen, LandscapeSafeBounds safe, float topBand)
    {
        if (screen.GetNodeOrNull<Control>("Rewards") is not { } window) return;
        bool fading = IsRewardsFading(screen);
        // Never capture a baseline while AfterOverlayShown's opening tween has pushed Rewards down by +100.
        if (fading && !_snapshots.ContainsKey(window.GetInstanceId())) return;

        // The game's size, not the current one: the rows below widen the window, and the scale must not follow that.
        PortraitControlSnapshot snap = Capture(window);
        float width = snap.InitialOffsetRight - snap.InitialOffsetLeft;
        float height = snap.InitialOffsetBottom - snap.InitialOffsetTop;
        if (width <= 1f || height <= 1f) return;
        LandscapeRewardsMetrics m = LandscapeLayoutMath.ComputeRewardsLayout(
            safe, width, height, RewardsBannerTopOverhang,
            snap.InitialOffsetTop, snap.InitialOffsetBottom, topBand);

        LandscapeRewardRows rows = LandscapeLayoutMath.ComputeRewardRows(m.Scale);
        WidenBy(window, snap, rows.ExtraWidth);
        if (window.GetNodeOrNull<Control>("RewardContainerMask") is { } mask) WidenBy(mask, Capture(mask), rows.ExtraWidth);
        if (window.GetNodeOrNull<Control>("RewardContainerMask/RewardsContainer") is { } list)
        {
            var rewardRows = new List<Control>();
            CollectRewardRows(list, rewardRows, depth: 0);
            foreach (Control row in rewardRows)
                GrowRewardRow(row, rows);
        }

        var pivot = new Vector2((width + rows.ExtraWidth) * 0.5f, height * 0.5f);
        if (!window.PivotOffset.IsEqualApprox(pivot)) window.PivotOffset = pivot;
        var scale = new Vector2(m.Scale, m.Scale);
        if (!window.Scale.IsEqualApprox(scale)) window.Scale = scale;

        // Leave vertical offsets untouched while AfterOverlayShown animates position:y; LayoutOnAdd places them beforehand.
        if (!fading && (MathF.Abs(window.OffsetTop - m.OffsetTop) > 0.5f || MathF.Abs(window.OffsetBottom - m.OffsetBottom) > 0.5f))
        {
            window.OffsetTop = m.OffsetTop;
            window.OffsetBottom = m.OffsetBottom;
        }
    }

    private static void CollectRewardRows(Node node, List<Control> rows, int depth)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is not Control control || control.IsQueuedForDeletion()) continue;
            if (control.GetType().Name == "NRewardButton") rows.Add(control);
            else if (depth < 4) CollectRewardRows(control, rows, depth + 1);
        }
    }

    private static void WidenBy(Control control, PortraitControlSnapshot snap, float extra)
    {
        float left = snap.InitialOffsetLeft - extra * 0.5f;
        float right = snap.InitialOffsetRight + extra * 0.5f;
        if (MathF.Abs(control.OffsetLeft - left) > 0.5f) control.OffsetLeft = left;
        if (MathF.Abs(control.OffsetRight - right) > 0.5f) control.OffsetRight = right;
    }

    /// <summary>
    /// One loot row grown evenly to a full touch target: its box, icon, label and selection frame together. The game
    /// lays the row's parts out by its 402 by 86 box, so each part's place is grown with it.
    /// </summary>
    private void GrowRewardRow(Control row, LandscapeRewardRows rows)
    {
        var size = new Vector2(rows.RowWidth, rows.RowHeight);
        if (row.CustomMinimumSize.IsEqualApprox(size)) return;
        Capture(row);
        row.CustomMinimumSize = size;
        float grow = rows.Grow;
        if (row.GetNodeOrNull<Control>("%Icon") is { } icon)
        {
            PortraitControlSnapshot snap = Capture(icon);
            icon.PivotOffset = Vector2.Zero;
            icon.Scale = snap.InitialScale * grow;
            icon.OffsetLeft = snap.InitialOffsetLeft * grow;
            icon.OffsetTop = snap.InitialOffsetTop * grow;
            icon.OffsetRight = icon.OffsetLeft + (snap.InitialOffsetRight - snap.InitialOffsetLeft);
            icon.OffsetBottom = icon.OffsetTop + (snap.InitialOffsetBottom - snap.InitialOffsetTop);
        }
        if (row.GetNodeOrNull<Control>("LabelContainer") is { } labels)
            labels.OffsetLeft = Capture(labels).InitialOffsetLeft * grow;
        if (row.GetNodeOrNull<Control>("%Label") is { } label)
        {
            LandscapeSafeArea.SetRichFontSize(label, rows.FontSize, _richFonts);
            SetFontLimits(label, rows.FontSize, rows.FontSize);
        }
        if (row.GetNodeOrNull<Control>("%SelectionReticle") is { } reticle)
        {
            PortraitControlSnapshot snap = Capture(reticle);
            reticle.OffsetLeft = snap.InitialOffsetLeft * grow;
            reticle.OffsetTop = snap.InitialOffsetTop * grow;
            reticle.OffsetRight = snap.InitialOffsetRight * grow;
            reticle.OffsetBottom = snap.InitialOffsetBottom * grow;
        }
    }

    private static bool IsRewardsFading(Control screen) =>
        screen.GetType().GetField("_fadeTween", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(screen) is Tween tw &&
        tw.IsValid() && tw.IsRunning();

    private void LayoutShop(Control inventory, LandscapeSafeBounds safe, float topBand)
    {
        if (inventory.GetNodeOrNull<Control>("%SlotsContainer") is not { } slots) return;
        HideMerchantHand(inventory);
        PortraitControlSnapshot snap = Capture(slots);
        float width = Math.Max(1747f, snap.InitialOffsetRight - snap.InitialOffsetLeft);
        LandscapeShopMetrics metrics = LandscapeLayoutMath.ComputeShopLayout(
            safe, width, ShopContentLeft, ShopContentRight, ShopContentTop, ShopContentHeight, ShopOpenY, topBand);

        slots.OffsetLeft = metrics.OffsetLeft;
        slots.OffsetRight = metrics.OffsetRight;
        slots.PivotOffset = new Vector2(metrics.PivotX, metrics.PivotY);
        slots.Scale = new Vector2(metrics.Scale, metrics.Scale);

        foreach (string group in new[] { "Relics", "Potions" })
        {
            if (slots.GetNodeOrNull<Control>(group) is not { } items) continue;
            foreach (Control item in items.GetChildren().OfType<Control>())
                if (item.GetNodeOrNull<Control>("Hitbox") is { } hitbox)
                    LandscapeSafeArea.EnsureHitPad(hitbox, ShopItemPadWidth, ShopItemPadHeight, _hitTargets, _hitHolders);
        }

        foreach (Node cost in slots.FindChildren("Cost", "HBoxContainer", recursive: true, owned: false))
            EnlargeShopPrice((Control)cost);

        if (inventory.GetNodeOrNull<Control>("%BackButton") is { } back)
            LayoutBackButton(back, safe);

        _shopCache[inventory.GetInstanceId()] = (safe, topBand, ShopSlotSignature(slots));
    }

    private void UpdateShopFrame(Control inventory, LandscapeSafeBounds safe, float topBand)
    {
        if (inventory.GetNodeOrNull<Control>("%SlotsContainer") is not { } slots) return;
        HideMerchantHand(inventory);
        int sig = ShopSlotSignature(slots);
        ulong id = inventory.GetInstanceId();
        if (!_shopCache.TryGetValue(id, out (LandscapeSafeBounds Safe, float TopBand, int SlotSignature) cached) ||
            cached.Safe != safe || MathF.Abs(cached.TopBand - topBand) > 0.5f || cached.SlotSignature != sig)
        {
            LayoutShop(inventory, safe, topBand);
        }

        // Keep closed shop panel out of sight above the top edge when scaled.
        if (slots.Position.Y > ShopClosedY - 1f && slots.Position.Y < ShopClosedY + 1f &&
            inventory.GetType().GetProperty("IsOpen")?.GetValue(inventory) is not true)
        {
            bool sliding = false;
            for (Type? t = inventory.GetType(); t != null; t = t.BaseType)
            {
                if (t.GetField("_inventoryTween", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is not { } field) continue;
                sliding = field.GetValue(inventory) is Tween { } tw && tw.IsValid() && tw.IsRunning();
                break;
            }
            if (!sliding) slots.Position = new Vector2(slots.Position.X, ShopHiddenY);
        }

        if (inventory.GetNodeOrNull<Node2D>("%Dialogue") is { } dialogue)
        {
            float x = Math.Clamp(dialogue.Position.X, safe.Left + ShopDialogueLeftReach + 12f, safe.Right - ShopDialogueRightReach - 12f);
            if (Math.Abs(x - dialogue.Position.X) > 0.5f) dialogue.Position = new Vector2(x, dialogue.Position.Y);
        }
    }

    private void HideMerchantHand(Control inventory)
    {
        if (inventory.GetNodeOrNull<CanvasItem>("MerchantHandContainer") is not { } hand) return;
        ulong id = hand.GetInstanceId();
        _hiddenMerchantHands.TryAdd(id, hand.Visible);
        if (hand.Visible) hand.Visible = false;
    }

    private static int ShopSlotSignature(Control slots)
    {
        int hash = slots.GetChildCount();
        foreach (string group in new[] { "Cards", "Relics", "Potions", "BlitzSlots" })
        {
            if (slots.GetNodeOrNull<Control>(group) is { } node)
                hash = hash * 31 + node.GetChildCount() * 2 + (node.Visible ? 1 : 0);
        }
        return hash;
    }

    private void EnlargeShopPrice(Control cost)
    {
        if (cost.GetNodeOrNull<Label>("CostLabel") is not { } label || !label.IsInsideTree()) return;
        float scale = label.GetGlobalTransformWithCanvas().Scale.Y;
        if (scale < 0.01f) return;
        int gameFont = LandscapeSafeArea.OriginalFontSize(label, _labelFonts);
        int font = (int)MathF.Ceiling(ShopPriceUnits / scale);
        if (font <= gameFont) return;
        LandscapeSafeArea.SetFontSize(label, font, _labelFonts);
        SetFontLimits(label, font, font);
        foreach (TextureRect icon in cost.GetChildren().OfType<TextureRect>())
        {
            PortraitControlSnapshot snap = Capture(icon);
            icon.CustomMinimumSize = snap.InitialCustomMinimumSize * ((float)font / gameFont);
        }
    }

    private void LayoutRelicChoice(Control screen)
    {
        if (screen.GetNodeOrNull<Control>("RelicRow") is not { } row || row.Size.X <= 0f) return;
        Capture(row);
        row.PivotOffset = row.Size * 0.5f;
        row.Scale = new Vector2(RelicChoiceScale, RelicChoiceScale);
    }

    private void LayoutTreasureRelic(Control screen)
    {
        if (screen.GetNodeOrNull<Control>("Container") is not { } container || container.Size.X <= 0f) return;
        Capture(container);
        container.PivotOffset = container.Size * 0.5f;
        container.Scale = new Vector2(RelicChoiceScale, RelicChoiceScale);
    }

    private void LayoutCardGrid(Control grid, LandscapeSafeBounds safe, float topBand)
    {
        if (grid.GetType().FullName != PortraitBetweenLayout.CardGridTypeName) return;
        bool isDeck = HasAncestorType(grid, DeckViewTypeName);
        bool isPile = HasAncestorType(grid, CardPileTypeName);
        Control? scroll = GridScroll(grid);
        bool hasSorting = scroll?.GetNodeOrNull<Control>("SortingOptions") != null;
        float footer = isDeck || isPile ? 64f : 92f;
        LandscapeGridMetrics metrics = LandscapeLayoutMath.ComputeCardGrid(safe, topBand, footer, hasSorting);

        Capture(grid);
        Vector2 parentOrigin = grid.GetParent() is Control parent ? parent.GlobalPosition : Vector2.Zero;
        float localLeft = metrics.Left - parentOrigin.X;
        float localTop = metrics.Top - parentOrigin.Y;

        grid.AnchorLeft = 0f;
        grid.AnchorTop = 0f;
        grid.AnchorRight = 0f;
        grid.AnchorBottom = 0f;
        grid.PivotOffset = Vector2.Zero;
        grid.Scale = new Vector2(metrics.Scale, metrics.Scale);
        grid.OffsetLeft = localLeft;
        grid.OffsetTop = localTop;
        grid.OffsetRight = localLeft + metrics.VirtualWidth;
        grid.OffsetBottom = localTop + metrics.VirtualHeight;
        _gridClipContents.TryAdd(grid.GetInstanceId(), grid.ClipContents);
        grid.ClipContents = true;

        if (scroll != null)
        {
            Capture(scroll);
            scroll.OffsetLeft = metrics.ScrollInsetLeft;
            scroll.OffsetRight = -metrics.ScrollInsetRight;
            if (scroll.GetNodeOrNull<Control>("SortingOptions") is { } sorting)
                LayoutSortRow(sorting, metrics.VirtualWidth - metrics.ScrollInsetLeft - metrics.ScrollInsetRight, metrics.SortRowTop, metrics.SortRowHeight);
        }

        if (grid.GetNodeOrNull<Control>("Scrollbar") is { } scrollbar)
        {
            Capture(scrollbar);
            scrollbar.OffsetLeft = -40f;
            scrollbar.OffsetRight = -8f;
            scrollbar.OffsetTop = hasSorting ? metrics.SortRowTop + 10f : 20f;
            scrollbar.OffsetBottom = -20f;
        }
    }

    private void LayoutSortRow(Control sorting, float width, float rowTop, float rowHeight)
    {
        Capture(sorting);
        sorting.Scale = Vector2.One;
        sorting.PivotOffset = Vector2.Zero;
        sorting.OffsetLeft = 0f;
        sorting.OffsetRight = 0f;
        sorting.OffsetTop = rowTop;
        sorting.OffsetBottom = rowTop + rowHeight;
        if (sorting.GetNodeOrNull<Control>("HBoxContainer") is not { } row) return;
        Capture(row);
        row.OffsetTop = -rowHeight * 0.5f;
        row.OffsetBottom = rowHeight * 0.5f;
        row.AddThemeConstantOverride("separation", (int)SortRowGap);

        List<Control> buttons = row.GetChildren().OfType<Control>().Where(b => b.Visible).ToList();
        if (buttons.Count == 0) return;
        // A button holds its label, 12u gap, 36u sort arrow, 8u inset, and touch padding.
        float Need(Control button, int font)
        {
            if (button.GetNodeOrNull<Label>("%Label") is not { } label) return 140f;
            Font? face = label.GetThemeFont("font");
            float text = face?.GetStringSize(label.Text, HorizontalAlignment.Left, -1, font).X ?? label.Text.Length * font * 0.55f;
            return Math.Max(140f, text + 12f + 36f + 8f + SortButtonPad);
        }
        float room = width - SortRowGap * (buttons.Count - 1);
        int fontSize = 30;
        while (fontSize > 16 && buttons.Sum(b => Need(b, fontSize)) > room) fontSize--;
        float totalNeed = buttons.Sum(b => Need(b, fontSize));
        float spare = Math.Max(0f, room - totalNeed) / buttons.Count;
        foreach (Control button in buttons)
        {
            Capture(button);
            float buttonW = MathF.Floor(Need(button, fontSize) + spare);
            button.CustomMinimumSize = new Vector2(buttonW, rowHeight);
            LandscapeSafeArea.EnsureHitPad(button, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            if (button.GetNodeOrNull<Label>("%Label") is { } label)
                LandscapeSafeArea.SetFontSize(label, fontSize, _labelFonts);
        }
    }

    private void KeepGridColumns(Control grid, LandscapeSafeBounds safe, float topBand)
    {
        if (GridScroll(grid) is not { } scroll) return;
        // Cap hovered card holders from above so rightmost cards stay clear of the scrollbar gutter without breaking tweens.
        foreach (Node child in scroll.GetChildren())
            if (child is Control holder && holder.Scale.X > GridHoverScale && holder.GetType().Name == "NGridCardHolder")
                holder.Scale = new Vector2(GridHoverScale, GridHoverScale);

        bool isDeck = HasAncestorType(grid, DeckViewTypeName);
        bool isPile = HasAncestorType(grid, CardPileTypeName);
        bool hasSorting = scroll.GetNodeOrNull<Control>("SortingOptions") != null;
        float footer = isDeck || isPile ? 64f : 92f;
        LandscapeGridMetrics metrics = LandscapeLayoutMath.ComputeCardGrid(safe, topBand, footer, hasSorting);
        Vector2 parentOrigin = grid.GetParent() is Control parent ? parent.GlobalPosition : Vector2.Zero;
        float localTop = metrics.Top - parentOrigin.Y;
        if (MathF.Abs(grid.OffsetTop - localTop) > 1f ||
            MathF.Abs(grid.OffsetBottom - (localTop + metrics.VirtualHeight)) > 1f)
        {
            LayoutCardGrid(grid, safe, topBand);
        }

        float target = grid.Size.X - metrics.ScrollInsetLeft - metrics.ScrollInsetRight;
        if (Math.Abs(scroll.Size.X - target) < 1f) return;
        scroll.OffsetLeft = metrics.ScrollInsetLeft;
        scroll.OffsetRight = -metrics.ScrollInsetRight;
        scroll.Size = new Vector2(target, scroll.Size.Y);
        grid.GetType().GetField("_needsReinit", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(grid, true);
    }

    private void LayoutGridHostFooter(Control host, LandscapeSafeBounds safe)
    {
        if (host.GetNodeOrNull<Control>("%BottomLabel") is { } bottomLabel && bottomLabel.IsVisibleInTree())
        {
            LandscapeSafeArea.SetRichFontSize(bottomLabel, 32, _richFonts);
            Control footerBox = bottomLabel.GetParent() is Control p1 && p1.GetParent() is Control p2 && p2 != host
                ? p2
                : bottomLabel;
            LiftAboveSafeBottom(footerBox, safe, margin: 10f);
        }

        if (host.GetNodeOrNull<Control>("%ViewUpgradesLabel") is { } upgradesLabel && upgradesLabel.IsVisibleInTree())
        {
            int readable = LandscapeSafeArea.ReadableFontSize(upgradesLabel);
            SetFontLimits(upgradesLabel, readable, readable);
            LandscapeSafeArea.SetFontSize(upgradesLabel, readable, _labelFonts);
            if (upgradesLabel.GetParent() is Control toggleRow && toggleRow != host)
            {
                LandscapeSafeArea.EnsureHitPad(toggleRow, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
                InsetIntoSafe(toggleRow, safe, 20f, 10f);
            }
        }

        foreach (string path in new[] { "ConfirmButton", "%ConfirmButton", "CloseButton", "%CloseButton" })
        {
            if (host.GetNodeOrNull<Control>(path) is { } btn && btn.IsVisibleInTree())
            {
                if (btn.GetType().GetProperty("IsEnabled")?.GetValue(btn) is false) continue;
                LandscapeSafeArea.EnsureHitPad(btn, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
                InsetIntoSafe(btn, safe, 18f, 12f);
            }
        }
    }

    private void LayoutEvent(Control layout, LandscapeSafeBounds safe, float topBand)
    {
        _eventFits.Remove(layout.GetInstanceId());
        KeepEventTextOnScreen(layout, safe, topBand);

        foreach (Node child in layout.FindChildren("*", "", recursive: true, owned: false))
            if (child is Control opt && opt.GetType().FullName == PortraitBetweenLayout.EventOptionTypeName)
                LayoutEventOption(opt);
    }

    /// <summary>
    /// The text block is lifted toward the relic strip when it would pass the safe bottom. A page that still does not fit is
    /// fitted one step at a time (<see cref="LandscapeLayoutMath.NextEventTextFit"/>), waiting a few frames after each step for
    /// the containers to measure the new size. A new page starts again from the full-size layout.
    /// </summary>
    private void KeepEventTextOnScreen(Control layout, LandscapeSafeBounds safe, float topBand)
    {
        if (layout.GetNodeOrNull<Control>("VBoxContainer") is not { } text ||
            layout.GetNodeOrNull<RichTextLabel>("%EventDescription") is not { } description) return;
        ulong id = layout.GetInstanceId();
        ulong frame = Engine.GetProcessFrames();
        if (!_eventFits.TryGetValue(id, out var state) || state.Text != description.Text)
        {
            state = (description.Text, new EventTextFit(Wide: false, EventTextFontSize, ScrollHeight: 0f), frame + EventFitSettleFrames);
            ApplyEventTextFit(layout, text, description, state.Fit, safe);
            _eventFits[id] = state;
        }

        PortraitControlSnapshot snap = Capture(text);
        float scaleY = Math.Max(0.01f, MathF.Abs(text.GetGlobalTransformWithCanvas().Scale.Y));
        float originY = text.GlobalPosition.Y - text.OffsetTop * scaleY;
        float height = text.GetCombinedMinimumSize().Y;
        float top = LandscapeLayoutMath.ComputeEventTextOffsetTop(snap.InitialOffsetTop, originY, scaleY, height, topBand, safe.Bottom);
        if (MathF.Abs(text.OffsetTop - top) > 0.5f)
            text.OffsetTop = top;
        if (frame < state.ReadyFrame) return;

        float overflow = LandscapeLayoutMath.ComputeEventTextOverflow(originY, scaleY, top, height, safe.Bottom);
        EventTextFit next = LandscapeLayoutMath.NextEventTextFit(state.Fit, overflow, description.Size.Y, scaleY);
        if (next == state.Fit) return;
        ApplyEventTextFit(layout, text, description, next, safe);
        _eventFits[id] = (state.Text, next, frame + EventFitSettleFrames);
    }

    private void ApplyEventTextFit(Control layout, Control text, RichTextLabel description, EventTextFit fit, LandscapeSafeBounds safe)
    {
        PortraitControlSnapshot snap = Capture(text);
        // The column's offsets count from its anchor on the layout, the middle of the screen.
        float safeRight = safe.Right - EventTextRightMargin - layout.GlobalPosition.X - layout.Size.X * text.AnchorRight;
        text.OffsetRight = fit.Wide ? Math.Max(snap.InitialOffsetRight, safeRight) : Math.Min(snap.InitialOffsetRight, safeRight);
        if (text.GetNodeOrNull<Control>("Spacer") is { } spacer)
        {
            PortraitControlSnapshot spacerSnap = Capture(spacer);
            spacer.CustomMinimumSize = fit.Wide ? new Vector2(spacerSnap.InitialCustomMinimumSize.X, 0f) : spacerSnap.InitialCustomMinimumSize;
        }
        LandscapeSafeArea.SetRichFontSize(description, fit.FontSize, _richFonts);

        PortraitControlSnapshot descriptionSnap = Capture(description);
        ulong id = description.GetInstanceId();
        if (!fit.Scrolls)
        {
            if (_scrollingDescriptions.Remove(id, out var original)) StopDescriptionScroll(description, original);
            description.CustomMinimumSize = descriptionSnap.InitialCustomMinimumSize;
            return;
        }
        if (!_scrollingDescriptions.ContainsKey(id))
        {
            Control.GuiInputEventHandler drag = input => DragDescription(description, input);
            _scrollingDescriptions[id] = (description.FitContent, description.ScrollActive, description.MouseFilter, drag);
            description.GuiInput += drag;
            description.FitContent = false;
            description.ScrollActive = true;
            description.MouseFilter = Control.MouseFilterEnum.Stop;
        }
        description.CustomMinimumSize = new Vector2(descriptionSnap.InitialCustomMinimumSize.X, fit.ScrollHeight);
    }

    private static void StopDescriptionScroll(
        RichTextLabel description,
        (bool FitContent, bool ScrollActive, Control.MouseFilterEnum Filter, Control.GuiInputEventHandler Drag) original)
    {
        description.GuiInput -= original.Drag;
        description.FitContent = original.FitContent;
        description.ScrollActive = original.ScrollActive;
        description.MouseFilter = original.Filter;
    }

    /// <summary>A finger's drag arrives as a mouse motion with the left button held; the label scrolls only by wheel on its own.</summary>
    private static void DragDescription(RichTextLabel description, InputEvent input)
    {
        if (input is not InputEventMouseMotion motion || (motion.ButtonMask & MouseButtonMask.Left) == 0) return;
        description.GetVScrollBar().Value -= motion.Relative.Y;
        description.AcceptEvent();
    }

    private void LayoutAncient(Control layout, LandscapeSafeBounds safe)
    {
        LiftAncientContentBox(layout, safe);

        if (layout.GetNodeOrNull<Control>("%FakeNextButtonContainer/FakeNextButton") is { } next)
        {
            PortraitControlSnapshot snap = Capture(next);
            float rightLimit = safe.Right - safe.CanvasWidth * 0.5f - 28f;
            float shift = Math.Max(0f, snap.InitialOffsetRight - rightLimit);
            next.OffsetLeft = snap.InitialOffsetLeft - shift;
            next.OffsetRight = snap.InitialOffsetRight - shift;
        }

        foreach (Node child in layout.FindChildren("*", "", recursive: true, owned: false))
        {
            if (child is not Control c) continue;
            string? full = c.GetType().FullName;
            if (full == PortraitBetweenLayout.EventOptionTypeName) LayoutEventOption(c);
            else if (full == PortraitBetweenLayout.AncientDialogueLineTypeName) LayoutAncientDialogueLine(c);
        }
    }

    private void LiftAncientContentBox(Control layout, LandscapeSafeBounds safe)
    {
        if (layout.GetNodeOrNull<Control>("%ContentContainer") is not { } box) return;
        ulong id = box.GetInstanceId();
        float applied = _ancientContentLifts.TryGetValue(id, out float prev) ? prev : 0f;
        float origHeight = layout.GetType().GetField("_originalContentContainerHeight", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(layout) is float h && h > 1f
            ? h
            : Math.Max(box.Size.Y, box.OffsetBottom - box.OffsetTop);
        if (origHeight <= 1f) return;

        float unliftedTopY = box.GlobalPosition.Y + applied;
        float targetLift = LandscapeLayoutMath.ComputeAncientContentLift(unliftedTopY, origHeight, safe.Bottom, margin: 10f);
        float delta = targetLift - applied;
        if (MathF.Abs(delta) > 0.5f)
        {
            box.Position -= new Vector2(0f, delta);
            _ancientContentLifts[id] = targetLift;
        }
    }

    private void KeepAncientOptionsInside(Control layout, LandscapeSafeBounds safe)
    {
        LiftAncientContentBox(layout, safe);
        Type type = layout.GetType();
        object? lastLine = type.GetProperty("IsDialogueOnLastLine", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(layout);
        FieldInfo? tweenField = type.GetField("_contentTween", BindingFlags.Instance | BindingFlags.NonPublic);
        if (tweenField?.GetValue(layout) is not Tween tween) return;
        Control? box = layout.GetNodeOrNull<Control>("%ContentContainer");
        Control? content = box?.GetNodeOrNull<Control>("Content");
        if (lastLine is not true || box == null || content == null) return;

        float contentHeight = Math.Max(content.Size.Y, content.GetCombinedMinimumSize().Y);
        if (contentHeight <= 1f || box.Size.Y <= 1f) return;
        float desiredY = LandscapeLayoutMath.ComputeAncientContentTargetY(box.Size.Y, box.GlobalPosition.Y, contentHeight, safe.Bottom, margin: 10f);

        ulong layoutId = layout.GetInstanceId();
        bool sliding = tween.IsValid() && tween.IsRunning();
        if (sliding)
        {
            // Retarget the game's 1-second slide-in immediately when grown option rows or the lifted container
            // shift the final Y, so all three options slide in together rather than the third popping in after 1s.
            ulong tweenId = tween.GetInstanceId();
            ulong now = Time.GetTicksMsec();
            bool alreadyTargeted = _ancientTweens.TryGetValue(layoutId, out (ulong TweenId, float TargetY, ulong StartTicks) tracked) &&
                tracked.TweenId == tweenId;
            if (!alreadyTargeted || MathF.Abs(tracked.TargetY - desiredY) > 1f)
            {
                ulong startTicks = alreadyTargeted ? tracked.StartTicks : now;
                double elapsed = Math.Max(0.0, (now - startTicks) / 1000.0);
                double remaining = Math.Clamp(1.0 - elapsed, 0.25, 1.0);
                double focusDelay = Math.Max(0.0, 0.8 - elapsed);

                tween.Kill();
                Tween retargeted = layout.CreateTween();
                retargeted.TweenProperty(content, "position", new Vector2(content.Position.X, desiredY), remaining)
                    .SetEase(Tween.EaseType.Out)
                    .SetTrans(Tween.TransitionType.Expo);
                retargeted.Parallel()
                    .TweenCallback(Callable.From(() => EnableAncientOptionFocus(layout)))
                    .SetDelay(focusDelay);
                tweenField.SetValue(layout, retargeted);
                _ancientTweens[layoutId] = (retargeted.GetInstanceId(), desiredY, startTicks);
            }
            return;
        }

        _ancientTweens.Remove(layoutId);
        if (content.Position.Y > desiredY + 0.5f)
            content.Position = new Vector2(content.Position.X, desiredY);
    }

    private static void EnableAncientOptionFocus(Control layout)
    {
        if (!GodotObject.IsInstanceValid(layout) || !layout.IsInsideTree()) return;
        if (layout.GetNodeOrNull<Control>("%OptionsContainer") is { } options)
        {
            foreach (Control child in options.GetChildren().OfType<Control>())
                child.FocusMode = Control.FocusModeEnum.All;
        }
    }

    private void LayoutEventOption(Control option)
    {
        bool inDefault = HasAncestorType(option, PortraitBetweenLayout.EventLayoutTypeName);
        bool inAncient = HasAncestorType(option, PortraitBetweenLayout.AncientLayoutTypeName);
        if (!inDefault && !inAncient) return;

        PortraitControlSnapshot snap = Capture(option);
        float targetHeight = inAncient ? AncientOptionMinHeight : LandscapeLayoutMath.MinTarget;
        float grow = targetHeight - snap.InitialCustomMinimumSize.Y;
        option.CustomMinimumSize = new Vector2(snap.InitialCustomMinimumSize.X, Math.Max(snap.InitialCustomMinimumSize.Y, targetHeight));
        GrowOptionFlashes(option, grow);

        if (inDefault)
        {
            foreach (string name in new[] { "Shadow", "Outline" })
            {
                if (option.GetNodeOrNull<Control>(name) is not { } frame) continue;
                Capture(frame);
                frame.OffsetTop = -targetHeight * 0.5f;
                frame.OffsetBottom = targetHeight * 0.5f;
            }
            if (option.GetNodeOrNull<Control>("%Text") is { } label)
            {
                SetFontLimits(label, 24, EventTextFontSize);
                LandscapeSafeArea.SetRichFontSize(label, EventTextFontSize, _richFonts);
                PortraitControlSnapshot textSnap = Capture(label);
                label.AnchorRight = 1f;
                label.AnchorBottom = 1f;
                label.OffsetLeft = textSnap.InitialOffsetLeft;
                label.OffsetTop = textSnap.InitialOffsetTop;
                label.OffsetRight = -32f;
                label.OffsetBottom = -12f;
                if (label.HasMethod("RefreshSize")) label.Call("RefreshSize");
            }
        }
        else if (grow > 0f)
        {
            if (option.GetNodeOrNull<Control>("Outline") is { } outline)
            {
                PortraitControlSnapshot oSnap = Capture(outline);
                outline.OffsetTop = oSnap.InitialOffsetTop - grow * 0.5f;
                outline.OffsetBottom = oSnap.InitialOffsetBottom + grow * 0.5f;
            }
            if (option.GetNodeOrNull<Control>("HBoxContainer") is { } row)
            {
                PortraitControlSnapshot rSnap = Capture(row);
                row.OffsetBottom = rSnap.InitialOffsetBottom + grow;
            }
            if (option.GetNodeOrNull<Control>("%Text") is { } label)
            {
                PortraitControlSnapshot textSnap = Capture(label);
                label.CustomMinimumSize = new Vector2(
                    Math.Max(textSnap.InitialCustomMinimumSize.X, 860f),
                    Math.Max(textSnap.InitialCustomMinimumSize.Y, 74f + grow));
                SetFontLimits(label, 24, EventTextFontSize);
                LandscapeSafeArea.SetRichFontSize(label, EventTextFontSize, _richFonts);
                if (label.HasMethod("RefreshSize")) label.Call("RefreshSize");
            }
        }
    }

    /// <summary>
    /// An option's red glow (shown while the option would kill the player) and its blue glow (shown when it is chosen) are
    /// fixed-size rects centred on the row and drawn behind its frame. Unless they grow with the row, the taller frame
    /// covers them and the warning cannot be seen.
    /// </summary>
    private void GrowOptionFlashes(Control option, float grow)
    {
        if (grow <= 0f) return;
        foreach (string name in new[] { "RedFlash", "BlueFlash" })
        {
            if (option.GetNodeOrNull<Control>(name) is not { } flash) continue;
            PortraitControlSnapshot flashSnap = Capture(flash);
            flash.OffsetTop = flashSnap.InitialOffsetTop - grow * 0.5f;
            flash.OffsetBottom = flashSnap.InitialOffsetBottom + grow * 0.5f;
        }
    }

    private void LayoutAncientDialogueLine(Control line)
    {
        foreach (string path in new[] { ".", "DialogueContainer", "DialogueContainer/TextContainer/Text" })
        {
            if (line.GetNodeOrNull<Control>(path) is not { } part) continue;
            PortraitControlSnapshot snap = Capture(part);
            part.CustomMinimumSize = new Vector2(snap.InitialCustomMinimumSize.X + AncientDialogueWiden, snap.InitialCustomMinimumSize.Y);
        }
        if (line.GetNodeOrNull<Control>("DialogueContainer/TextContainer/Text") is not { } text) return;
        SetFontLimits(text, EventTextFontSize, EventTextFontSize);
        LandscapeSafeArea.SetRichFontSize(text, EventTextFontSize, _richFonts);
        if (text.HasMethod("RefreshSize")) text.Call("RefreshSize");
    }

    /// <summary>
    /// The banner that names an ancient as it appears: the epithet is drawn at 22 units (7.6 pt), with the 72-unit name
    /// 42 units above its centre. The name moves up by half of what the epithet grows, or the two outlines would touch.
    /// </summary>
    private void LayoutAncientEpithet(Control epithet)
    {
        int gameSize = LandscapeSafeArea.OriginalFontSize(epithet, _labelFonts);
        int readable = (int)LandscapeLayoutMath.MinReadableFontUnits;
        if (gameSize >= readable) return;
        LandscapeSafeArea.SetFontSize(epithet, readable, _labelFonts);
        if (epithet.GetNodeOrNull<Control>("Title") is not { } title) return;
        PortraitControlSnapshot snap = Capture(title);
        float rise = (readable - gameSize) * 0.5f;
        title.OffsetTop = snap.InitialOffsetTop - rise;
        title.OffsetBottom = snap.InitialOffsetBottom - rise;
    }

    private void LayoutRestSite(Control room, LandscapeSafeBounds safe)
    {
        if (room.GetNodeOrNull<Control>("%ChoicesContainer") is not { } choices) return;
        float width = choices.GetCombinedMinimumSize().X;
        float scale = Math.Clamp(
            PortraitBetweenMath.FitScale(width, safe.Width - 120f, RestChoicesMaxScale),
            RestChoicesMinScale, RestChoicesMaxScale);
        var pivot = new Vector2(choices.Size.X * 0.5f, 80f);
        if (Mathf.IsEqualApprox(choices.Scale.X, scale) && choices.PivotOffset.IsEqualApprox(pivot)) return;
        Capture(choices);
        choices.PivotOffset = pivot;
        choices.Scale = new Vector2(scale, scale);
    }

    private void LayoutBackButton(Control back, LandscapeSafeBounds safe)
    {
        // Leave Character Select's Back/Unready buttons to LandscapeMenuLayout, and never touch disabled
        // off-screen NBackButtons (such as multiplayer UnreadyButton parked at _hidePos in singleplayer).
        if (HasAncestorType(back, PortraitMenuLayout.CharacterSelectTypeName) ||
            HasAncestorType(back, PortraitMenuLayout.BlitzTypeName))
            return;
        if (back.GetType().GetProperty("IsEnabled")?.GetValue(back) is not true)
        {
            if (_hitTargets.Remove(back.GetInstanceId()))
                PhoneHitArea.Remove(back);
            return;
        }
        LandscapeSafeArea.EnsureHitPad(back, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
        if (!back.IsVisibleInTree()) return;
        if (back.GetType().GetField("_animTween", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(back) is Tween tw &&
            tw.IsValid() && tw.IsRunning())
            return;
        if (HasAncestorType(back, DeckViewTypeName) || HasAncestorType(back, CardPileTypeName))
        {
            Rect2 rect = back.GetGlobalRect();
            if (rect.HasArea())
            {
                float targetX = Math.Max(rect.Position.X, safe.Left + 14f);
                float targetBottomY = safe.Bottom - 92f;
                float dx = targetX - rect.Position.X;
                float dy = targetBottomY - rect.End.Y;
                if (MathF.Abs(dx) > 1f || MathF.Abs(dy) > 1f)
                {
                    Capture(back);
                    back.GlobalPosition += new Vector2(dx, dy);
                }
            }
            return;
        }
        InsetIntoSafe(back, safe, 14f, 12f);
    }

    private void LayoutProceedButton(Control proceed)
    {
        LandscapeSafeArea.EnsureHitPad(proceed, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
        // The game fits the label to a 179-unit box between 24 and 34 units, so "Skip Rewards" would be drawn at 29 (10 pt).
        // The box widens into the button's picture so that label fits at 11 pt; a longer one stays at 11 pt and runs past it.
        if (proceed.GetNodeOrNull<Control>("%Label") is not { } label) return;
        PortraitControlSnapshot snap = Capture(label);
        float left = snap.InitialOffsetLeft - ProceedLabelWiden;
        if (label.OffsetLeft == left) return;
        label.OffsetLeft = left;
        label.OffsetRight = snap.InitialOffsetRight + ProceedLabelWiden;
        int readable = (int)LandscapeLayoutMath.MinReadableFontUnits;
        SetFontLimits(label, readable, Math.Max(readable, label.Get("MaxFontSize").AsInt32()));
        if (label.HasMethod("RefreshSize")) label.Call("RefreshSize");
    }

    public void OnFramePreDraw(Window root)
    {
        if (_proceedButtons.Count == 0) return;
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        foreach (ulong id in _proceedButtons)
            if (GetVisible(id) is { } proceed) SlideProceedButton(proceed, safe);
    }

    private static void SlideProceedButton(Control proceed, LandscapeSafeBounds safe)
    {
        // The treasure room's button sits in PhoneChoiceConfirm's Skip/Choose row, and the combat room's is
        // LandscapeCombatLayout's.
        if (HasAncestorType(proceed, PortraitBetweenLayout.TreasureRoomTypeName) ||
            HasAncestorType(proceed, PortraitCombatLayout.CombatRoomTypeName) ||
            ProceedButtonSlide.GameShowPos(proceed) is not { } show)
            return;
        // The game's ShowPos can reach past the safe area's right and bottom edges.
        if (proceed.GetParent() is not CanvasItem parent) return;
        Vector2 end = parent.GetGlobalTransformWithCanvas() * (show + proceed.Size);
        Vector2 inside = new(Math.Min(0f, safe.Right - 14f - end.X), Math.Min(0f, safe.Bottom - 12f - end.Y));
        ProceedButtonSlide.Step(proceed, show + inside, (float)proceed.GetProcessDeltaTime());
    }

    private void LiftAboveSafeBottom(Control control, LandscapeSafeBounds safe, float margin)
    {
        Rect2 rect = control.GetGlobalRect();
        float overflow = rect.End.Y - (safe.Bottom - margin);
        if (overflow > 1f)
        {
            Capture(control);
            control.GlobalPosition -= new Vector2(0f, overflow);
        }
    }

    private void InsetIntoSafe(Control control, LandscapeSafeBounds safe, float sideMargin, float bottomMargin)
    {
        Rect2 rect = control.GetGlobalRect();
        if (!rect.HasArea()) return;
        // Skip off-screen hidden buttons waiting outside the canvas to slide in.
        if (rect.End.X < -40f || rect.Position.X > safe.CanvasWidth + 40f) return;
        float dx = 0f, dy = 0f;
        if (rect.Position.X < safe.Left + sideMargin) dx = (safe.Left + sideMargin) - rect.Position.X;
        else if (rect.End.X > safe.Right - sideMargin) dx = (safe.Right - sideMargin) - rect.End.X;
        if (rect.End.Y > safe.Bottom - bottomMargin) dy = (safe.Bottom - bottomMargin) - rect.End.Y;
        if (MathF.Abs(dx) > 1f || MathF.Abs(dy) > 1f)
        {
            Capture(control);
            control.GlobalPosition += new Vector2(dx, dy);
        }
    }

    private void SetMaxFontSize(Control label, int size)
    {
        ulong id = label.GetInstanceId();
        if (label.Get("MaxFontSize").VariantType != Variant.Type.Int) return;
        if (!_maxFontSizes.ContainsKey(id)) _maxFontSizes[id] = label.Get("MaxFontSize").AsInt32();
        label.Set("MaxFontSize", size);
    }

    private void SetFontLimits(Control label, int minSize, int maxSize)
    {
        ulong id = label.GetInstanceId();
        if (label.Get("MinFontSize").VariantType == Variant.Type.Int)
        {
            if (!_minFontSizes.ContainsKey(id)) _minFontSizes[id] = label.Get("MinFontSize").AsInt32();
            label.Set("MinFontSize", minSize);
        }
        SetMaxFontSize(label, maxSize);
    }

    private static Control? GridScroll(Control grid) =>
        grid.GetNodeOrNull<Control>("%ScrollContainer") ?? grid.GetNodeOrNull<Control>("ScrollContainer");

    private static bool HasAncestorType(Node node, string fullTypeName)
    {
        for (Node? p = node.GetParent(); p != null; p = p.GetParent())
            if (p.GetType().FullName == fullTypeName) return true;
        return false;
    }

    private static Control? GetLive(ulong id) =>
        GodotObject.InstanceFromId(id) is Control c && GodotObject.IsInstanceValid(c) && c.IsInsideTree() ? c : null;

    private static Control? GetVisible(ulong id) =>
        GetLive(id) is { } c && c.IsVisibleInTree() ? c : null;

    private PortraitControlSnapshot Capture(Control control)
    {
        ulong id = control.GetInstanceId();
        if (_snapshots.TryGetValue(id, out PortraitControlSnapshot? existing)) return existing;
        var created = new PortraitControlSnapshot(control, captureVisible: false);
        _snapshots[id] = created;
        return created;
    }
}
