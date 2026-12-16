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
/// Portrait layout for the between-fight screens: the Spire Map, spoils and card rewards, card grids (deck, piles and
/// card selection), events, the shop, the rest site and the treasure room. Every edit is captured first so turning Portrait Mode
/// off restores the desktop layout live.
/// </summary>
internal sealed class PortraitBetweenLayout
{
    public const string MapScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen";
    public const string ProceedButtonTypeName = "MegaCrit.Sts2.Core.Nodes.CommonUi.NProceedButton";
    public const string RewardsScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NRewardsScreen";
    public const string CardRewardTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardSelectionScreen";
    public const string CardGridTypeName = "MegaCrit.Sts2.Core.Nodes.Cards.NCardGrid";
    public const string CardPileScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NCardPileScreen";
    public const string MerchantInventoryTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantInventory";
    public const string FakeMerchantInventoryTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Shops.NFakeMerchantInventory";
    public const string EventLayoutTypeName = "MegaCrit.Sts2.Core.Nodes.Events.NEventLayout";
    public const string MapFtueTypeName = "MegaCrit.Sts2.Core.Nodes.Ftue.NMapSelectFtue";
    public const string AncientLayoutTypeName = "MegaCrit.Sts2.Core.Nodes.Events.NAncientEventLayout";
    public const string BackButtonTypeName = "MegaCrit.Sts2.Core.Nodes.CommonUi.NBackButton";
    public const string EventOptionTypeName = "MegaCrit.Sts2.Core.Nodes.Events.NEventOptionButton";
    public const string RestSiteRoomTypeName = "MegaCrit.Sts2.Core.Nodes.Rooms.NRestSiteRoom";
    public const string TreasureRoomTypeName = "MegaCrit.Sts2.Core.Nodes.Rooms.NTreasureRoom";
    public const string AncientDialogueLineTypeName = "MegaCrit.Sts2.Core.Nodes.Events.NAncientDialogueLine";
    public const string TreasureRelicTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection";
    public const string AncientNameBannerTypeName = "MegaCrit.Sts2.Core.Nodes.NAncientNameBanner";

    public static readonly HashSet<string> WatchedTypeNames = new(StringComparer.Ordinal)
    {
        MapScreenTypeName, ProceedButtonTypeName, RewardsScreenTypeName, CardRewardTypeName, CardGridTypeName,
        MerchantInventoryTypeName, FakeMerchantInventoryTypeName, EventLayoutTypeName, MapFtueTypeName, AncientLayoutTypeName,
        BackButtonTypeName, EventOptionTypeName, RestSiteRoomTypeName, AncientDialogueLineTypeName, TreasureRelicTypeName,
        AncientNameBannerTypeName,
    };

    // Full-width card grids in portrait (deck, draw/discard/exhaust piles, card view and card selection): three 240-unit
    // cards per row at canvasWidth / 900 (1.2 on a 1080 canvas -> 288 units / 100 points wide) with two 40-unit gaps and
    // space on the right for the scrollbar. A hovered holder caps at 0.88 so the rightmost card and its glow stay clear
    // of the scrollbar.
    private const float GridScrollInsetLeft = 20f;
    private const float GridScrollInsetRight = 56f;
    private const float GridScrollbarLeft = -34f;
    private const float GridScrollbarRight = -4f;
    private const float GridHoverScale = 0.88f;
    // The bottom controls of grid screens (a selection's Confirm 346 canvas units above the bottom and Peek 278, the deck's Back
    // and View Upgrades) sit under the grid: it ends above them and clips its cards there, so no card is drawn under a control
    // and the last row scrolls fully above them.
    private const float GridFooterHeight = 370f;
    private const int GridBottomFontSize = 34;
    private const float AncientContentLift = 150f;
    private const float AncientNextEdgeMargin = 40f;
    // The ancients' dialogue lines are 800 wide in a 1000 wide column; in portrait they take the column's width.
    private const float AncientDialogueWiden = 200f;

    // The shop's slot panel is 1747 wide, but its slots sit between about x 300 and 1600 (panel-local) from y 150.
    private const float ShopContentLeft = 210f;
    private const float ShopContentRight = 1580f;
    internal const float ShopContentTop = 150f;
    private const float ShopOpenY = 80f;

    // Event art keeps its subject left of centre on the desktop; this brings it to the middle of the portrait canvas.
    private const float EventArtShiftX = 320f;
    private const float EventArtCentreY = 44f;

    private const string LegendPillName = "PortraitLegendPill";

    // Sizes for a finger. 127 units are 44 points and a font of 32 units is 11 points (PortraitBands).
    private const string HitPadHolderName = PhoneHitArea.HolderName;
    private const float LegendPillWidth = 230f;
    private const int LegendPillFontSize = 34;
    private const int ReadableFontSize = 32;
    private const float ProceedLabelWiden = 12f;
    private const float MapLegendScale = 1.28f;
    private const float MapPointScale = 1.25f;
    private const float DrawingToolsScale = PortraitBands.MinTarget / 60f;
    private const float RewardsScale = 1.5f;
    private const float RewardsPivotY = 400f;
    private const float TreasureRelicSingleScale = 1.45f;
    private const float TreasureRelicGroupMaxScale = 1.40f;
    private const int EventTextFontSize = 32;
    private const float EventBottomMargin = 60f;
    private const float EventMaxLift = 400f;
    private const float ShopItemPadWidth = 112f;
    private const float ShopItemPadHeight = 108f;
    // A shop price's number on the screen, in canvas units: 32 is 11 points on a 375 point wide phone.
    private const float ShopPriceUnits = 32f;
    private const float RestChoicesMaxScale = 1.35f;
    private const float RestChoicesMinScale = 0.6f;
    private const float RestChoicesPivotY = 80f;
    private static readonly string[] RichFontSizeNames =
        ["normal_font_size", "bold_font_size", "bold_italics_font_size", "italics_font_size", "mono_font_size"];
    private const float CardRowSpacing = 350f;
    private const float RewardCardWidth = 300f;
    private const float RewardCardHeight = 422f;
    // The shared banner ("Choose a Card") is 162 units tall, 172 to 334 above the screen's middle; in portrait it rises to just
    // under the relic strip so the cards under it can grow.
    internal const float BannerTopOffset = 334f;
    internal const float BannerBottomOffset = 172f;
    private const float BannerContentGap = 16f;

    private static readonly Color PillFillColor = new(24f / 255f, 37f / 255f, 45f / 255f, 0.96f);
    private static readonly Color PillPressedFillColor = new(18f / 255f, 29f / 255f, 36f / 255f, 0.98f);
    private static readonly Color PillActiveFillColor = new(31f / 255f, 52f / 255f, 62f / 255f, 0.98f);
    private static readonly Color PillBorderColor = new(152f / 255f, 174f / 255f, 186f / 255f, 0.92f);
    private static readonly Color PillActiveBorderColor = new(235f / 255f, 240f / 255f, 242f / 255f, 0.98f);
    private static readonly Color PillTextColor = new(239f / 255f, 200f / 255f, 81f / 255f, 1f);
    private static readonly Color PillShadowColor = new(0f, 0f, 0f, 0.55f);

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly HashSet<ulong> _maps = new();
    private readonly Dictionary<ulong, (ulong First, int Count, float Width, float Shift)> _mapShifts = new();
    private readonly HashSet<ulong> _proceedButtons = new();
    private readonly HashSet<ulong> _cardRewards = new();
    private readonly Dictionary<ulong, List<ulong>> _laidOutRewardHolders = new();
    private readonly HashSet<ulong> _mapFtues = new();
    private readonly HashSet<ulong> _grids = new();
    private readonly Dictionary<ulong, (Label Title, int MaxFont, Callable Leaving)> _gridTitles = new();
    private readonly Dictionary<ulong, Callable> _pileInspectHandlers = new();
    private readonly Dictionary<ulong, TextureRect.StretchModeEnum> _stretchModes = new();
    private readonly HashSet<ulong> _hitAreaTargets = new();
    private readonly HashSet<ulong> _liftedAncientContents = new();
    private readonly HashSet<ulong> _liftedBanners = new();
    private readonly HashSet<ulong> _shops = new();
    private readonly HashSet<ulong> _fakeShops = new();
    private readonly HashSet<ulong> _hitPadHolders = new();
    private readonly Dictionary<ulong, (ulong First, int Count)> _mapPointLayouts = new();
    private readonly HashSet<ulong> _scaledMapPoints = new();
    private readonly HashSet<ulong> _events = new();
    private readonly HashSet<ulong> _restSites = new();
    private readonly HashSet<ulong> _restTwoRowContainers = new();
    private readonly HashSet<ulong> _treasureRelics = new();
    private readonly Dictionary<ulong, (ulong TweenId, float TargetY, ulong StartTicks)> _ancientTweens = new();
    private readonly Dictionary<ulong, int> _labelMaxFontSizes = new();
    private readonly Dictionary<ulong, int> _labelMinFontSizes = new();
    private readonly HashSet<ulong> _ancients = new();
    private readonly Dictionary<ulong, (bool Had, int Size)> _labelFontSizes = new();
    private readonly Dictionary<ulong, (bool Had, int Size)[]> _richFontSizes = new();
    private readonly Dictionary<ulong, TextServer.AutowrapMode> _richWrapModes = new();
    private readonly Dictionary<ulong, bool> _hiddenMerchantHands = new();
    // Labels whose font limits portrait raises, refitted once the game's limits are back.
    private readonly HashSet<ulong> _refitLabels = new();
    private readonly HashSet<ulong> _ancientBanners = new();
    // An ancient's name over its epithet: where the game put it and where it is drawn in portrait.
    private readonly Dictionary<ulong, (float GameY, float PortraitY)> _ancientTitles = new();
    private bool _legendOpen;

    public static Button? LegendPill(Control map) => map.GetNodeOrNull<Button>(LegendPillName);

    public void ApplyNode(
        Control control,
        string typeName,
        float capHeight,
        float canvasHeight,
        float canvasWidth,
        float relicBandHeight = PortraitBands.RelicBandHeight)
    {
        switch (typeName)
        {
            case MapScreenTypeName:
                LayoutMapPortrait(control, canvasHeight, canvasWidth);
                _maps.Add(control.GetInstanceId());
                break;
            case ProceedButtonTypeName:
                _proceedButtons.Add(control.GetInstanceId());
                EnsureHitPad(control, 0f, PortraitBands.MinTarget);
                LayoutProceedLabel(control);
                break;
            case BackButtonTypeName:
                EnsureHitPad(control, 0f, PortraitBands.MinTarget);
                break;
            case EventOptionTypeName:
                LayoutEventOptionPortrait(control);
                break;
            case AncientDialogueLineTypeName:
                LayoutAncientDialogueLinePortrait(control);
                break;
            case RestSiteRoomTypeName:
                _restSites.Add(control.GetInstanceId());
                break;
            case RewardsScreenTypeName:
                LayoutRewardsPortrait(control, canvasHeight);
                break;
            case TreasureRelicTypeName:
                _treasureRelics.Add(control.GetInstanceId());
                UpdateTreasureRelicPortrait(control, canvasWidth);
                break;
            case CardRewardTypeName:
                TrackCardReward(control);
                break;
            case CardGridTypeName:
                LayoutCardGridPortrait(control, capHeight, canvasHeight, canvasWidth, relicBandHeight);
                if (control.GetType().FullName == CardGridTypeName) _grids.Add(control.GetInstanceId());
                break;
            case AncientLayoutTypeName:
                LayoutAncientPortrait(control, canvasWidth);
                _ancients.Add(control.GetInstanceId());
                break;
            case MerchantInventoryTypeName:
                _shops.Add(control.GetInstanceId());
                UpdateShopPortrait(control, capHeight, new Vector2(canvasWidth, canvasHeight), relicBandHeight);
                break;
            case FakeMerchantInventoryTypeName:
                LayoutMerchantInventoryPortrait(control, capHeight, canvasWidth, relicBandHeight);
                HideMerchantHandPortrait(control);
                _fakeShops.Add(control.GetInstanceId());
                break;
            case EventLayoutTypeName:
                LayoutEventPortrait(control, capHeight, canvasHeight, canvasWidth);
                break;
            case MapFtueTypeName:
                _mapFtues.Add(control.GetInstanceId());
                break;
            case AncientNameBannerTypeName:
                _ancientBanners.Add(control.GetInstanceId());
                KeepAncientEpithetReadable(control);
                break;
        }
    }

    /// <summary>
    /// Called as a node is added, before the game sets its screen up: an ancient's option rows and dialogue lines get their
    /// portrait size here, because the game measures them for the column's slide in the frame they are added.
    /// Returns whether it changed anything.
    /// </summary>
    public bool LayoutOnAdd(Control control, Window? root = null)
    {
        string? typeName = control.GetType().FullName;
        if (typeName == AncientDialogueLineTypeName)
        {
            LayoutAncientDialogueLinePortrait(control);
            return true;
        }
        if (typeName == EventOptionTypeName && IsInLayout(control, AncientLayoutTypeName))
        {
            LayoutAncientOptionPortrait(control);
            return true;
        }
        if (typeName == CardRewardTypeName)
        {
            TrackCardReward(control);
            return true;
        }
        if (typeName == RewardsScreenTypeName && control.GetNodeOrNull<Control>("Rewards") is { } rewardsWindow)
        {
            // Capture and size before NOverlayStack.Push calls AfterOverlayShown, which starts the position:y slide-in
            // tween; applying at Ready ensures the panel opens at its full height without jumping later.
            Capture(rewardsWindow, captureVisible: false);
            if (rewardsWindow.GetNodeOrNull<Control>("%RewardContainerMask") is { } mask)
                Capture(mask, captureVisible: false);
            ulong screenId = control.GetInstanceId();
            ulong rootId = root != null && GodotObject.IsInstanceValid(root) ? root.GetInstanceId() : 0;
            void ApplyRewardsReady()
            {
                if (!SafeAreaCanvas.IsPortrait) return;
                if (GodotObject.InstanceFromId(screenId) is not Control scr || !GodotObject.IsInstanceValid(scr) || !scr.IsInsideTree()) return;
                Window? win = rootId != 0 && GodotObject.InstanceFromId(rootId) is Window w && GodotObject.IsInstanceValid(w) ? w : scr.GetWindow();
                float height = win != null ? Math.Max(win.GetVisibleRect().Size.Y, SafeAreaCanvas.MinPortraitHeight) : SafeAreaCanvas.MinPortraitHeight;
                LayoutRewardsPortrait(scr, height);
            }
            if (control.IsNodeReady()) ApplyRewardsReady();
            else control.Connect(Node.SignalName.Ready, Callable.From(ApplyRewardsReady), (uint)GodotObject.ConnectFlags.OneShot);
            return true;
        }
        return false;
    }

    private static bool IsInLayout(Node node, string layoutTypeName)
    {
        for (Node? parent = node.GetParent(); parent != null; parent = parent.GetParent())
            if (parent.GetType().FullName == layoutTypeName) return true;
        return false;
    }

    public void OnProcessFrame(Window root, float capHeight, float relicBandHeight = PortraitBands.RelicBandHeight)
    {
        Vector2 canvas = root.GetVisibleRect().Size;
        foreach (ulong id in _maps)
            if (GodotObject.InstanceFromId(id) is Control map && GodotObject.IsInstanceValid(map) && map.IsVisibleInTree())
                UpdateMapPortrait(map, root, canvas, capHeight, relicBandHeight);
        foreach (ulong id in _cardRewards)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) && screen.IsInsideTree())
                UpdateCardRewardPortrait(screen, canvas, capHeight, relicBandHeight);
        foreach (ulong id in _grids)
            if (GodotObject.InstanceFromId(id) is Control grid && GodotObject.IsInstanceValid(grid) && grid.IsVisibleInTree())
                KeepGridColumnsPortrait(grid, capHeight, canvas.Y, canvas.X, relicBandHeight);
        foreach (ulong id in _mapFtues)
            if (GodotObject.InstanceFromId(id) is Control ftue && GodotObject.IsInstanceValid(ftue) && ftue.IsVisibleInTree())
                KeepMapFtueOnScreen(ftue, canvas);
        foreach (ulong id in _events)
            if (GodotObject.InstanceFromId(id) is Control layout && GodotObject.IsInstanceValid(layout) && layout.IsVisibleInTree())
                KeepEventTextOnScreen(layout, capHeight, canvas);
        foreach (ulong id in _restSites)
            if (GodotObject.InstanceFromId(id) is Control room && GodotObject.IsInstanceValid(room) && room.IsVisibleInTree())
                UpdateRestSitePortrait(room, canvas);
        foreach (ulong id in _ancients)
            if (GodotObject.InstanceFromId(id) is Control ancient && GodotObject.IsInstanceValid(ancient) && ancient.IsVisibleInTree())
                KeepAncientOptionsInside(ancient, canvas.Y);
        foreach (ulong id in _treasureRelics)
            if (GodotObject.InstanceFromId(id) is Control treasure && GodotObject.IsInstanceValid(treasure) && treasure.IsVisibleInTree())
                UpdateTreasureRelicPortrait(treasure, canvas.X);
        foreach (ulong id in _ancientBanners)
            if (GodotObject.InstanceFromId(id) is Control banner && GodotObject.IsInstanceValid(banner) && banner.IsInsideTree())
                KeepAncientEpithetReadable(banner);
        foreach (ulong id in _shops)
            if (GodotObject.InstanceFromId(id) is Control shop && GodotObject.IsInstanceValid(shop) && shop.IsVisibleInTree())
                UpdateShopPortrait(shop, capHeight, canvas, relicBandHeight);
        foreach (ulong id in _fakeShops)
            if (GodotObject.InstanceFromId(id) is Control shop && GodotObject.IsInstanceValid(shop) && shop.IsInsideTree())
            {
                HideMerchantHandPortrait(shop);
                if (shop.GetNodeOrNull<Control>("%SlotsContainer") is { } slots)
                    KeepClosedShopOutOfSight(shop, slots);
            }
    }

    public void RestoreLandscape()
    {
        foreach ((ulong id, List<ulong> order) in _laidOutRewardHolders)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen))
                RestoreCardRewardLandscape(screen, order);
        _laidOutRewardHolders.Clear();

        foreach (ulong id in _gridTitles.Keys.ToArray()) RestoreGridCardTitle(id);
        foreach (ulong id in _pileInspectHandlers.Keys.ToArray()) UnwirePileInspect(id);
        foreach (ulong id in _grids)
            if (GodotObject.InstanceFromId(id) is Control grid && grid.GetParent() is Control host)
                host.GetNodeOrNull<PortraitDeckSort>(PortraitDeckSort.NodeName)?.Restore(grid);

        foreach ((ulong id, PortraitControlSnapshot snapshot) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snapshot.Restore(control);
        foreach (ulong id in _restTwoRowContainers)
            if (GodotObject.InstanceFromId(id) is Container container && GodotObject.IsInstanceValid(container))
                container.QueueSort();
        _restTwoRowContainers.Clear();
        _ancientTweens.Clear();
        foreach ((ulong id, TextureRect.StretchModeEnum mode) in _stretchModes)
            if (GodotObject.InstanceFromId(id) is TextureRect rect && GodotObject.IsInstanceValid(rect))
                rect.StretchMode = mode;

        foreach (ulong id in _maps)
        {
            if (GodotObject.InstanceFromId(id) is not Control map || !GodotObject.IsInstanceValid(map)) continue;
            if (map.GetNodeOrNull<CanvasItem>(LegendPillName) is { } pill) pill.Visible = false;
            if (map.GetType().GetField("_targetDragPos", BindingFlags.Instance | BindingFlags.NonPublic) is { } targetField &&
                targetField.GetValue(map) is Vector2 target)
                targetField.SetValue(map, new Vector2(0f, target.Y));
            if (map.GetNodeOrNull<Control>("TheMap") is { } theMap)
                theMap.Position = new Vector2(0f, theMap.Position.Y);
            if (map.GetNodeOrNull<Control>("%MapLegend") is { } legend)
            {
                legend.Visible = true;
                legend.Position = new Vector2(map.Size.X * 0.8f, legend.Position.Y);
            }
        }

        foreach (ulong id in _proceedButtons)
            if (GodotObject.InstanceFromId(id) is Control button && GodotObject.IsInstanceValid(button))
                RestoreProceedButtonLandscape(button);

        // The larger hit areas, the map points' size and the larger text go back to the game's own.
        foreach (ulong id in _hitAreaTargets)
            if (GodotObject.InstanceFromId(id) is Control target && GodotObject.IsInstanceValid(target))
                PhoneHitArea.Remove(target);
        _hitAreaTargets.Clear();
        RestoreBanners(_liftedBanners);
        foreach (ulong id in _shops.Concat(_fakeShops))
            if (GodotObject.InstanceFromId(id) is Control shop && GodotObject.IsInstanceValid(shop))
                RestoreShopLandscape(shop);
        foreach ((ulong id, bool wasVisible) in _hiddenMerchantHands)
            if (GodotObject.InstanceFromId(id) is CanvasItem hand && GodotObject.IsInstanceValid(hand))
                hand.Visible = wasVisible;
        _hiddenMerchantHands.Clear();
        foreach (ulong id in _liftedAncientContents)
            if (GodotObject.InstanceFromId(id) is Control content && GodotObject.IsInstanceValid(content))
                content.Position += new Vector2(0f, AncientContentLift);
        _liftedAncientContents.Clear();
        foreach (ulong id in _hitPadHolders)
        {
            if (GodotObject.InstanceFromId(id) is not Control holder || !GodotObject.IsInstanceValid(holder)) continue;
            holder.GetParent()?.RemoveChild(holder);
            holder.QueueFree();
        }
        _hitPadHolders.Clear();
        foreach (ulong id in _scaledMapPoints)
            if (GodotObject.InstanceFromId(id) is Control point && GodotObject.IsInstanceValid(point))
                point.Scale = Vector2.One;
        _scaledMapPoints.Clear();
        _mapPointLayouts.Clear();
        foreach ((ulong id, int size) in _labelMaxFontSizes)
            if (GodotObject.InstanceFromId(id) is Control label && GodotObject.IsInstanceValid(label))
                label.Set("MaxFontSize", size);
        _labelMaxFontSizes.Clear();
        foreach ((ulong id, int size) in _labelMinFontSizes)
            if (GodotObject.InstanceFromId(id) is Control label && GodotObject.IsInstanceValid(label))
                label.Set("MinFontSize", size);
        _labelMinFontSizes.Clear();
        foreach ((ulong id, (bool had, int size)) in _labelFontSizes)
        {
            if (GodotObject.InstanceFromId(id) is not Control label || !GodotObject.IsInstanceValid(label)) continue;
            if (had) label.AddThemeFontSizeOverride("font_size", size);
            else label.RemoveThemeFontSizeOverride("font_size");
        }
        _labelFontSizes.Clear();
        foreach ((ulong id, (bool Had, int Size)[] sizes) in _richFontSizes)
        {
            if (GodotObject.InstanceFromId(id) is not Control label || !GodotObject.IsInstanceValid(label)) continue;
            for (int i = 0; i < RichFontSizeNames.Length; i++)
            {
                if (sizes[i].Had) label.AddThemeFontSizeOverride(RichFontSizeNames[i], sizes[i].Size);
                else label.RemoveThemeFontSizeOverride(RichFontSizeNames[i]);
            }
        }
        _richFontSizes.Clear();
        foreach ((ulong id, TextServer.AutowrapMode mode) in _richWrapModes)
            if (GodotObject.InstanceFromId(id) is RichTextLabel label && GodotObject.IsInstanceValid(label))
                label.AutowrapMode = mode;
        _richWrapModes.Clear();
        foreach ((ulong id, (float GameY, float PortraitY) placed) in _ancientTitles)
            if (GodotObject.InstanceFromId(id) is Control title && GodotObject.IsInstanceValid(title))
                title.Position = new Vector2(title.Position.X, placed.GameY);
        _ancientTitles.Clear();
        foreach (ulong id in _refitLabels)
            if (GodotObject.InstanceFromId(id) is Control label && GodotObject.IsInstanceValid(label) && label.IsInsideTree())
                label.Call("AdjustFontSize");
        _refitLabels.Clear();
    }

    public void PruneDead()
    {
        foreach (ulong id in _snapshots.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _snapshots.Remove(id);
        _maps.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _mapShifts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _mapShifts.Remove(id);
        _proceedButtons.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _cardRewards.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _mapFtues.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _grids.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _gridTitles.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _gridTitles.Remove(id);
        foreach (ulong id in _pileInspectHandlers.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _pileInspectHandlers.Remove(id);
        foreach (ulong id in _stretchModes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _stretchModes.Remove(id);
        foreach (ulong id in _laidOutRewardHolders.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _laidOutRewardHolders.Remove(id);
        _hitAreaTargets.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _liftedAncientContents.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _liftedBanners.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _shops.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _fakeShops.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _shopModes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _shopModes.Remove(id);
        foreach (ulong id in _shopGroupFilters.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _shopGroupFilters.Remove(id);
        _hitPadHolders.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _scaledMapPoints.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _events.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _restSites.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _restTwoRowContainers.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _treasureRelics.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _ancients.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _ancientTweens.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _ancientTweens.Remove(id);
        foreach (ulong id in _mapPointLayouts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _mapPointLayouts.Remove(id);
        foreach (ulong id in _labelMaxFontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _labelMaxFontSizes.Remove(id);
        foreach (ulong id in _labelMinFontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _labelMinFontSizes.Remove(id);
        foreach (ulong id in _labelFontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _labelFontSizes.Remove(id);
        foreach (ulong id in _richFontSizes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _richFontSizes.Remove(id);
        foreach (ulong id in _richWrapModes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _richWrapModes.Remove(id);
        _refitLabels.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _ancientBanners.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _ancientTitles.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _ancientTitles.Remove(id);
    }

    private void LayoutMapPortrait(Control map, float canvasHeight, float canvasWidth)
    {
        float shiftY = PortraitBetweenMath.MapBackgroundShift(canvasHeight);
        if (map.GetNodeOrNull<Control>("TheMap/MapBg") is { } bg)
        {
            PortraitControlSnapshot snap = Capture(bg, captureVisible: false);
            bg.OffsetTop = snap.InitialOffsetTop + shiftY;
            bg.OffsetBottom = snap.InitialOffsetBottom + shiftY;
            // Wider on both sides, so the parchment still covers the screen when the map is moved sideways to centre it and
            // its centre (what multiplayer map positions are measured from) stays where it was.
            bg.OffsetLeft = snap.InitialOffsetLeft - PortraitBetweenMath.MaxMapCentreShift;
            bg.OffsetRight = snap.InitialOffsetRight + PortraitBetweenMath.MaxMapCentreShift;
            // Each parchment tile is a 1080-tall slice of desktop-wide art: cover the narrow tile instead of fitting inside it,
            // which would leave black bands between the tiles.
            foreach (TextureRect tile in bg.GetChildren().OfType<TextureRect>())
            {
                _stretchModes.TryAdd(tile.GetInstanceId(), tile.StretchMode);
                tile.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
            }
        }
        if (map.GetNodeOrNull<Control>("TheMap/Drawings") is { } drawings)
        {
            PortraitControlSnapshot snap = Capture(drawings, captureVisible: false);
            float shiftX = (canvasWidth - 1920f) / 2f;
            drawings.OffsetLeft = snap.InitialOffsetLeft + shiftX;
            drawings.OffsetRight = snap.InitialOffsetRight + shiftX;
            drawings.OffsetTop = snap.InitialOffsetTop + shiftY;
            drawings.OffsetBottom = snap.InitialOffsetBottom + shiftY;
        }
        if (map.GetNodeOrNull<Control>("%MapLegend") is { } legend)
        {
            Capture(legend, captureVisible: true);
            legend.PivotOffset = Vector2.Zero;
            legend.Scale = new Vector2(MapLegendScale, MapLegendScale);
            legend.Visible = _legendOpen;
        }
        EnsureLegendPill(map).Visible = true;
        UpdateDrawingToolsPortrait(map, canvasHeight);
    }

    private void UpdateDrawingToolsPortrait(Control map, float canvasHeight)
    {
        // The draw, erase and clear buttons are 60 units (21 points) in a bar at the bottom left: scale up from its
        // bottom-left corner until each button is 44 points, lifted above the Home indicator.
        if (map.GetNodeOrNull<Control>("%DrawingTools") is not { } tools) return;
        PortraitControlSnapshot snap = Capture(tools, captureVisible: false);
        float safeBottom = SafeCanvasBottom(tools, canvasHeight);
        float bottomInset = Math.Max(0f, canvasHeight - safeBottom);
        float bottomMargin = Math.Max(-snap.InitialOffsetBottom, bottomInset + 10f);
        float height = snap.InitialOffsetBottom - snap.InitialOffsetTop;
        tools.PivotOffset = new Vector2(0f, tools.Size.Y > 1f ? tools.Size.Y : height);
        tools.Scale = new Vector2(DrawingToolsScale, DrawingToolsScale);
        float targetBottom = -bottomMargin;
        float targetTop = targetBottom - height;
        if (Math.Abs(tools.OffsetBottom - targetBottom) > 0.5f || Math.Abs(tools.OffsetTop - targetTop) > 0.5f)
        {
            tools.OffsetTop = targetTop;
            tools.OffsetBottom = targetBottom;
        }
    }

    private void UpdateMapPortrait(Control map, Window root, Vector2 canvas, float capHeight, float relicBandHeight)
    {
        // The game's scroll limits (-600..1800) were made for a 1080-tall canvas; keep its target inside the portrait range.
        MapScrollRange range = MapScrollLimits(map, root);
        Type type = map.GetType();
        bool dragging = type.GetField("_isDragging", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(map) is true;
        FieldInfo? targetField = type.GetField("_targetDragPos", BindingFlags.Instance | BindingFlags.NonPublic);
        // The game keeps the map container at x = 0 and writes that back whenever it opens or scrolls the map; it follows this
        // target on both axes, so the sideways shift that centres the room points is held in the target as well.
        float shiftX = MapCentreShift(map, canvas.X);
        if (targetField?.GetValue(map) is Vector2 target)
        {
            float targetY = target.Y;
            if (!dragging)
            {
                float clamped = PortraitBetweenMath.ClampMapScroll(target.Y, range);
                if (!Mathf.IsEqualApprox(clamped, target.Y))
                    targetY = Mathf.Lerp(target.Y, clamped, (float)Math.Min(1.0, map.GetProcessDeltaTime() * 12.0));
            }
            if (targetY != target.Y || target.X != shiftX)
                targetField.SetValue(map, new Vector2(shiftX, targetY));
        }
        if (map.GetNodeOrNull<Control>("TheMap") is { } theMap && theMap.Position.X != shiftX)
            theMap.Position = new Vector2(shiftX, theMap.Position.Y);
        UpdateMapPointsPortrait(map);
        MapRouteContrast.Apply(map);
        // The Share button sets its own scale whenever it is touched, so it keeps its picture and gets a taller hit area.
        // Done here and not when the map is laid out: the layout runs as the map enters the tree, before its children have.
        if (map.GetNodeOrNull<Control>("%ShareButton") is { } share && share.IsVisibleInTree())
        {
            EnsureHitPad(share, 0f, PortraitBands.MinTarget);
            // "Share" fits its 112-unit box at 11 pt; a longer word widens the button.
            if (share.GetNodeOrNull<Control>("%Label") is { } shareLabel)
                SetFontLimits(shareLabel, ReadableFontSize, ReadableFontSize);
        }

        float pillTop = capHeight + PortraitBands.RunContentTopForRelics(relicBandHeight) + 12f;
        Button pill = EnsureLegendPill(map);
        ApplyLegendPillStyle(pill, _legendOpen);
        pill.Visible = true;
        pill.Position = new Vector2(canvas.X - pill.Size.X - 20f, pillTop);
        if (map.GetNodeOrNull<Control>("%MapLegend") is { } legend)
        {
            legend.Visible = _legendOpen;
            legend.Scale = new Vector2(MapLegendScale, MapLegendScale);
            legend.Position = new Vector2(canvas.X - legend.Size.X * MapLegendScale - 16f, pill.Position.Y + pill.Size.Y + 13f);
        }
        UpdateDrawingToolsPortrait(map, canvas.Y);
    }

    /// <summary>
    /// Room points for a finger, done once for each act's points. A room point is 56 units (19 points) with a
    /// picture of 96, and the points sit about 150 units apart with some jitter. Each point is drawn a quarter larger around
    /// its own centre, which leaves the centres, the paths and the centring measure where they were, and gets a square hit
    /// area of up to 44 points: never more than half the way to the nearest other room point (measured along the longer
    /// axis, so two hit areas cannot overlap) and never reaching a boss or the starting point.
    /// </summary>
    private void UpdateMapPointsPortrait(Control map)
    {
        if (map.GetNodeOrNull<Control>("TheMap/Points") is not { } points) return;
        int count = points.GetChildCount();
        ulong first = count > 0 ? points.GetChild(0).GetInstanceId() : 0;
        ulong id = map.GetInstanceId();
        if (_mapPointLayouts.TryGetValue(id, out (ulong First, int Count) known) && known.First == first && known.Count == count)
            return;
        _mapPointLayouts[id] = (first, count);

        var rooms = new List<Control>();
        var others = new List<Rect2>();
        foreach (Control point in points.GetChildren().OfType<Control>())
        {
            if (point.IsQueuedForDeletion()) continue;
            string name = point.GetType().Name;
            if (name == "NNormalMapPoint") rooms.Add(point);
            else if (name.EndsWith("MapPoint", StringComparison.Ordinal)) others.Add(point.GetRect());
        }
        var centres = rooms.Select(p => p.Position + p.PivotOffset).ToList();
        for (int i = 0; i < rooms.Count; i++)
        {
            Control point = rooms[i];
            Vector2 centre = centres[i];
            float half = PortraitBands.MinTarget / 2f;
            for (int j = 0; j < rooms.Count; j++)
            {
                if (j == i) continue;
                Vector2 apart = (centres[j] - centre).Abs();
                half = Math.Min(half, Math.Max(apart.X, apart.Y) / 2f);
            }
            foreach (Rect2 other in others)
            {
                float gap = Math.Max(
                    Math.Max(other.Position.X - centre.X, centre.X - other.End.X),
                    Math.Max(other.Position.Y - centre.Y, centre.Y - other.End.Y));
                half = Math.Min(half, gap);
            }
            point.Scale = new Vector2(MapPointScale, MapPointScale);
            _scaledMapPoints.Add(point.GetInstanceId());
            if (half * 2f > Math.Max(point.Size.X, point.Size.Y) * MapPointScale + 1f)
                EnsureHitPad(point, half * 2f, half * 2f);
        }
    }

    /// <summary>
    /// The sideways shift that centres this map's room points, measured again only when the points change (a new act).
    /// </summary>
    private float MapCentreShift(Control map, float canvasWidth)
    {
        if (map.GetNodeOrNull<Control>("TheMap/Points") is not { } points) return 0f;
        int count = points.GetChildCount();
        ulong first = count > 0 ? points.GetChild(0).GetInstanceId() : 0;
        ulong id = map.GetInstanceId();
        if (_mapShifts.TryGetValue(id, out (ulong First, int Count, float Width, float Shift) known) &&
            known.First == first && known.Count == count && known.Width == canvasWidth)
            return known.Shift;

        float left = float.MaxValue, right = float.MinValue;
        foreach (Control point in points.GetChildren().OfType<Control>())
        {
            if (point.GetType().Name != "NNormalMapPoint" || point.IsQueuedForDeletion()) continue;
            left = Math.Min(left, point.Position.X);
            right = Math.Max(right, point.Position.X + point.Size.X);
        }
        float shift = left <= right ? PortraitBetweenMath.MapCentreShift(left, right, canvasWidth) : 0f;
        _mapShifts[id] = (first, count, canvasWidth, shift);
        return shift;
    }

    private Button EnsureLegendPill(Control map)
    {
        if (map.GetNodeOrNull<Button>(LegendPillName) is { } existing) return existing;
        var pill = new Button
        {
            Name = LegendPillName,
            CustomMinimumSize = new Vector2(LegendPillWidth, PortraitBands.MinTarget),
            Size = new Vector2(LegendPillWidth, PortraitBands.MinTarget),
            FocusMode = Control.FocusModeEnum.None,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        ApplyLegendPillStyle(pill, _legendOpen);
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
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.72f));
        label.AddThemeConstantOverride("outline_size", 8);
        label.AddThemeFontSizeOverride("font_size", LegendPillFontSize);
        if (ResourceLoader.Exists("res://themes/kreon_bold_glyph_space_one.tres") &&
            ResourceLoader.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres") is { } kreon)
            label.AddThemeFontOverride("font", kreon);
        pill.AddChild(label);
        pill.Pressed += () =>
        {
            _legendOpen = !_legendOpen;
            ApplyLegendPillStyle(pill, _legendOpen);
            PhoneHaptics.LightTap();
        };
        map.AddChild(pill);
        return pill;
    }

    private static void ApplyLegendPillStyle(Button pill, bool open)
    {
        Color bg = open ? PillActiveFillColor : PillFillColor;
        Color border = open ? PillActiveBorderColor : PillBorderColor;
        StyleBoxFlat normalBox = MakeLegendBox(bg, border, open ? 3 : 2);
        StyleBoxFlat pressedBox = MakeLegendBox(PillPressedFillColor, PillActiveBorderColor, 3);
        pill.AddThemeStyleboxOverride("normal", normalBox);
        pill.AddThemeStyleboxOverride("hover", normalBox);
        pill.AddThemeStyleboxOverride("pressed", pressedBox);
        pill.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        pill.AddThemeStyleboxOverride("disabled", normalBox);
    }

    private static StyleBoxFlat MakeLegendBox(Color bg, Color border, int borderWidth) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = 20,
        CornerRadiusTopRight = 20,
        CornerRadiusBottomLeft = 20,
        CornerRadiusBottomRight = 20,
        ShadowColor = PillShadowColor,
        ShadowSize = 8,
    };

    private static void UpdateProceedButtonPortrait(Control button, Vector2 canvas)
    {
        // The combat room's button is PortraitCombatLayout's, and the treasure room's Skip sits in PhoneChoiceConfirm's
        // Skip/Choose row.
        if (IsInLayout(button, PortraitCombatLayout.CombatRoomTypeName) ||
            (IsInLayout(button, TreasureRoomTypeName) && button.GetType().GetProperty("IsSkip")?.GetValue(button) is true))
            return;
        // ShowPos is a fraction of the canvas (1583/1920 across), which leaves the button partly off the narrow portrait edge.
        float y = ProceedButtonSlide.GameShowPos(button)?.Y ?? button.Position.Y;
        ProceedButtonSlide.Step(button, new Vector2(canvas.X - button.Size.X - 24f, y), (float)button.GetProcessDeltaTime());
    }

    /// <summary>
    /// The game fits the label to a 179-unit box between 24 and 34 units, so "Skip Rewards" would be drawn at 29 (10 pt). The box
    /// widens into the button's picture so that label fits at 11 pt; a longer one stays at 11 pt and runs past it.
    /// </summary>
    private void LayoutProceedLabel(Control button)
    {
        if (button.GetNodeOrNull<Control>("%Label") is not { } label || label.Get("MaxFontSize").VariantType != Variant.Type.Int) return;
        PortraitControlSnapshot snap = Capture(label, captureVisible: false);
        label.OffsetLeft = snap.InitialOffsetLeft - ProceedLabelWiden;
        label.OffsetRight = snap.InitialOffsetRight + ProceedLabelWiden;
        int gameMax = _labelMaxFontSizes.TryGetValue(label.GetInstanceId(), out int kept) ? kept : label.Get("MaxFontSize").AsInt32();
        SetFontLimits(label, ReadableFontSize, Math.Max(ReadableFontSize, gameMax));
    }

    internal static void RestoreProceedButtonLandscape(Control button)
    {
        bool enabled = button.GetType().GetProperty("IsEnabled")?.GetValue(button) is true;
        PropertyInfo? pos = button.GetType().GetProperty(enabled ? "ShowPos" : "HidePos", BindingFlags.Instance | BindingFlags.NonPublic);
        if (pos?.GetValue(button) is Vector2 target)
            button.Position = target;
    }

    private void LayoutRewardsPortrait(Control screen, float canvasHeight)
    {
        if (screen.GetNodeOrNull<Control>("Rewards") is not { } window) return;
        PortraitControlSnapshot snap = Capture(window, captureVisible: false);
        // The Loot panel is 526 wide with a 652 wide banner and rows of 402 x 86 units: at 1.5 the banner is 978 of the
        // canvas's 1080 and a row is 129 units (44 points) with 12 point text. Extend the panel and its mask downward into
        // the spare portrait height above ProceedButton so 5+ reward rows show unclipped.
        float baseHeight = snap.InitialOffsetBottom - snap.InitialOffsetTop;
        float safeBottom = SafeCanvasBottom(screen, canvasHeight);
        float extra = PortraitBetweenMath.ComputePortraitRewardsExtraHeight(
            canvasHeight, safeBottom, RewardsScale, baseHeight, snap.InitialOffsetTop, RewardsPivotY);
        if (extra > 0.5f)
        {
            // Preserve window.OffsetTop so an active position:y slide-in tween keeps the full extended height.
            window.OffsetBottom = window.OffsetTop + baseHeight + extra;
            if (window.GetNodeOrNull<Control>("%RewardContainerMask") is { } mask)
            {
                PortraitControlSnapshot maskSnap = Capture(mask, captureVisible: false);
                // The mask is centred vertically on Rewards, so extending Rewards's bottom by extra shifts its centre down by extra/2.
                mask.OffsetTop = maskSnap.InitialOffsetTop - extra * 0.5f;
                mask.OffsetBottom = maskSnap.InitialOffsetBottom + extra * 0.5f;
            }
        }
        float width = window.Size.X > 1f ? window.Size.X : snap.InitialOffsetRight - snap.InitialOffsetLeft;
        window.PivotOffset = new Vector2(width / 2f, RewardsPivotY);
        window.Scale = new Vector2(RewardsScale, RewardsScale);
    }

    private void UpdateTreasureRelicPortrait(Control screen, float canvasWidth)
    {
        if (screen.GetNodeOrNull<Control>("Container") is not { } container || container.Size.X <= 1f) return;
        float scale = TreasureRelicSingleScale;
        if (container.GetNodeOrNull<Control>("Layout4") is { Visible: true })
            scale = Math.Min(TreasureRelicGroupMaxScale, (canvasWidth - 80f) / 776f);
        else if (container.GetNodeOrNull<Control>("Layout3") is { Visible: true })
            scale = Math.Min(TreasureRelicGroupMaxScale, (canvasWidth - 80f) / 551f);
        else if (container.GetNodeOrNull<Control>("Layout2") is { Visible: true })
            scale = Math.Min(TreasureRelicGroupMaxScale, (canvasWidth - 80f) / 486f);

        Capture(container, captureVisible: false);
        Vector2 pivot = container.Size * 0.5f;
        var target = new Vector2(scale, scale);
        if (!container.PivotOffset.IsEqualApprox(pivot)) container.PivotOffset = pivot;
        if (!container.Scale.IsEqualApprox(target)) container.Scale = target;
    }

    private void UpdateCardRewardPortrait(Control screen, Vector2 canvas, float capHeight, float relicBandHeight)
    {
        Type type = screen.GetType();
        if (type.GetField("_completionSource", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(screen) is { } source &&
            source.GetType().GetProperty("Task")?.GetValue(source) is System.Threading.Tasks.Task { IsCompleted: true })
            return;
        if (screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row) return;
        List<Control> holders = row.GetChildren().OfType<Control>().Where(h => !h.IsQueuedForDeletion()).ToList();
        if (holders.Count == 0) return;

        float centreY = canvas.Y / 2f;
        float lift = BannerLift(canvas, capHeight, relicBandHeight);
        LiftBanner(screen.GetNodeOrNull<Control>("UI/Banner"), canvas, lift, _liftedBanners);
        float bannerBottom = centreY - BannerBottomOffset - lift;
        // Choose and Skip are 44 points tall in portrait (PortraitOverlayLayout grows them); keep clear of the Home indicator.
        float altHeight = PortraitBands.MinTarget;
        float safeBottom = SafeCanvasBottom(screen, canvas.Y);
        PortraitRewardLayout layout = PortraitBetweenMath.ComputePortraitRewardLayout(
            holders.Count, canvas.X, canvas.Y, bannerBottom, safeBottom, altHeight, RewardCardWidth, RewardCardHeight);
        float holderScale = 0.8f;
        float rowScale = layout.CardScale / holderScale;

        Capture(row, captureVisible: false);
        row.Scale = new Vector2(rowScale, rowScale);
        row.OffsetTop = layout.BlockCentreY - centreY;
        row.OffsetBottom = row.OffsetTop;

        // A card keeps its slot: the game moves a hovered card to the end of the row so it draws on top, so the
        // row's child order is not the cards' order. Slots follow the game's options (the card each holder shows), and a holder
        // the options do not name keeps the place it was first seen in.
        ulong screenId = screen.GetInstanceId();
        if (!_laidOutRewardHolders.TryGetValue(screenId, out List<ulong>? order))
            _laidOutRewardHolders[screenId] = order = new List<ulong>();
        bool fresh = UpdateRewardHolderOrder(screen, holders, order);
        IReadOnlyList<GridSlot> slots = PortraitBetweenMath.RewardSlots(
            order.Count, RewardCardWidth * layout.CardScale, RewardCardHeight * layout.CardScale, layout.GapX, layout.GapY);
        PortraitCardGrid.Place(screen, holders, order, slots, rowScale, fresh, Tween.TransitionType.Quart);
    }

    public void OnFramePreDraw(Window root)
    {
        Vector2 canvas = root.GetVisibleRect().Size;
        foreach (ulong id in _proceedButtons)
            if (GodotObject.InstanceFromId(id) is Control button && GodotObject.IsInstanceValid(button) && button.IsVisibleInTree())
                UpdateProceedButtonPortrait(button, canvas);
        if (_cardRewards.Count == 0) return;
        float height = canvas.Y;
        foreach (ulong id in _cardRewards)
            if (GodotObject.InstanceFromId(id) is Control screen && screen.IsVisibleInTree())
                PlaceRewardFooter(screen, height);
    }

    private void TrackCardReward(Control screen)
    {
        ulong id = screen.GetInstanceId();
        if (!_cardRewards.Add(id)) return;
        if (screen.GetNodeOrNull<Control>("UI/RewardAlternatives") is { } footer)
            Capture(footer, captureVisible: false);
        screen.TreeExiting += () => _cardRewards.Remove(id);
    }

    private void PlaceRewardFooter(Control screen, float canvasHeight)
    {
        if (screen.GetNodeOrNull<Control>("UI/RewardAlternatives") is not { } footer) return;
        Capture(footer, captureVisible: false);
        float height = PortraitBands.MinTarget;
        float top = PortraitBetweenMath.RewardAlternativesTop(canvasHeight, SafeCanvasBottom(screen, canvasHeight), height)
            - canvasHeight / 2f;
        if (!Mathf.IsEqualApprox(footer.OffsetTop, top)) footer.OffsetTop = top;
        if (!Mathf.IsEqualApprox(footer.OffsetBottom, top + height)) footer.OffsetBottom = top + height;
    }

    internal static float SafeCanvasBottom(Control control, float canvasHeight)
    {
        if (control.GetWindow() is not { } window) return canvasHeight;
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = control.GetViewportRect().Intersection(window.GetFinalTransform().AffineInverse() * display);
        return safe.HasArea() ? safe.End.Y : canvasHeight;
    }

    private static bool UpdateRewardHolderOrder(Control screen, List<Control> holders, List<ulong> order)
    {
        order.RemoveAll(id => !holders.Any(h => h.GetInstanceId() == id));
        bool fresh = false;
        foreach (Control holder in holders
                     .Select(h => (Holder: h, Option: PhoneCardRewardChoice.OptionIndexOf(screen, h)))
                     .OrderBy(p => p.Option < 0 ? int.MaxValue : p.Option)
                     .ThenBy(p => p.Holder.GetInstanceId())
                     .Select(p => p.Holder))
        {
            if (order.Contains(holder.GetInstanceId())) continue;
            order.Add(holder.GetInstanceId());
            fresh = true;
        }
        return fresh;
    }

    private static void RestoreCardRewardLandscape(Control screen, List<ulong> order)
    {
        if (screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row) return;
        List<Control> holders = row.GetChildren().OfType<Control>().Where(h => !h.IsQueuedForDeletion()).ToList();
        UpdateRewardHolderOrder(screen, holders, order);
        var tween = screen.GetType().GetField("_cardTween", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(screen) as Tween;
        bool moving = tween != null && tween.IsValid() && tween.IsRunning();
        if (moving) tween!.Kill();
        foreach (Control holder in holders)
        {
            int slot = order.IndexOf(holder.GetInstanceId());
            holder.Position = new Vector2((slot - (holders.Count - 1) / 2f) * CardRowSpacing, 0f);
            if (moving) holder.Modulate = Colors.White;
        }
    }

    /// <summary>How far the shared banner rises in portrait: its top comes to just under the top bar and active relic strip.</summary>
    internal static float BannerLift(Vector2 canvas, float capHeight, float relicBandHeight = PortraitBands.RelicBandHeight) =>
        Math.Max(0f, canvas.Y / 2f - BannerTopOffset - (capHeight + PortraitBands.RunContentTopForRelics(relicBandHeight) + BannerContentGap));

    /// <summary>
    /// Moves a screen's banner (NCommonBanner) up by <paramref name="lift"/>. The banner keeps where it shows and where it slides
    /// in from, measured from the middle of the screen, and goes back there when the window changes; so both are set here, and a
    /// slide that is under way is started again towards the new place.
    /// </summary>
    internal static void LiftBanner(Control? banner, Vector2 canvas, float lift, HashSet<ulong> lifted)
    {
        // Before its _Ready the banner has not measured where it stands (its image offset), and moving it then would be
        // measured as the game's own place, and the banner would end off the screen.
        if (banner == null || !GodotObject.IsInstanceValid(banner) || !banner.IsNodeReady()) return;
        Type type = banner.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        if (type.GetField("_imgOffset", flags)?.GetValue(banner) is not Vector2 imgOffset ||
            type.GetField("_showPos", flags) is not { } showField || type.GetField("_hidePos", flags) is not { } hideField ||
            showField.GetValue(banner) is not Vector2 shown)
            return;
        Vector2 target = canvas / 2f - imgOffset - new Vector2(0f, lift);
        if (shown.DistanceSquaredTo(target) < 0.25f) return;
        showField.SetValue(banner, target);
        hideField.SetValue(banner, target + new Vector2(0f, 50f));
        lifted.Add(banner.GetInstanceId());
        if (type.GetField("_tween", flags)?.GetValue(banner) is Tween { } tween && tween.IsValid() && tween.IsRunning())
            banner.Call("AnimateIn");
        else
            banner.Position = target;
    }

    /// <summary>Puts lifted banners back where the game shows them (it works that out again from the window).</summary>
    internal static void RestoreBanners(HashSet<ulong> lifted)
    {
        foreach (ulong id in lifted)
            if (GodotObject.InstanceFromId(id) is Control banner && GodotObject.IsInstanceValid(banner) &&
                banner.IsInsideTree() && !banner.IsQueuedForDeletion() && banner.HasMethod("OnWindowChange"))
                banner.Call("OnWindowChange");
        lifted.Clear();
    }

    private void LayoutCardGridPortrait(Control grid, float capHeight, float canvasHeight, float canvasWidth, float relicBandHeight)
    {
        if (grid.GetType().FullName != CardGridTypeName) return;
        PortraitControlSnapshot snap = Capture(grid, captureVisible: false);
        var (localTop, bottom, scale) = GridBounds(grid, capHeight, canvasHeight, canvasWidth, relicBandHeight, snap);
        grid.AnchorLeft = 0f;
        grid.AnchorTop = 0f;
        grid.AnchorRight = 0f;
        grid.AnchorBottom = 0f;
        grid.PivotOffset = Vector2.Zero;
        grid.Scale = new Vector2(scale, scale);
        grid.OffsetLeft = 0f;
        grid.OffsetTop = localTop;
        grid.OffsetRight = canvasWidth / scale;
        grid.OffsetBottom = bottom;
        grid.ClipContents = true;

        // The deck view instances the grid with editable children, so the unique name does not resolve from the grid there.
        if (GridScroll(grid) is { } scroll)
        {
            Capture(scroll, captureVisible: false);
            scroll.OffsetLeft = GridScrollInsetLeft;
            scroll.OffsetRight = -GridScrollInsetRight;
            if (grid.GetParent() is Control deck && deck.GetType().FullName == LandscapeBetweenLayout.DeckViewTypeName &&
                scroll.GetNodeOrNull<Control>("SortingOptions") is { } sorting)
            {
                Capture(sorting, captureVisible: true);
                PortraitDeckSort.Layout(deck, grid, sorting, localTop - PortraitDeckSort.BandHeight, canvasWidth);
            }
        }
        if (grid.GetNodeOrNull<Control>("Scrollbar") is { } scrollbar)
        {
            Capture(scrollbar, captureVisible: false);
            scrollbar.OffsetLeft = GridScrollbarLeft;
            scrollbar.OffsetRight = GridScrollbarRight;
        }
        if (grid.GetParent() is Control pileScreen && pileScreen.GetType().FullName == CardPileScreenTypeName)
            WirePileInspect(pileScreen, grid);
        LayoutGridHostFooterPortrait(grid, canvasWidth, canvasHeight);
    }

    private static (float Top, float Bottom, float Scale) GridBounds(Control grid, float capHeight, float canvasHeight,
        float canvasWidth, float relicBandHeight, PortraitControlSnapshot snapshot)
    {
        float parentTop = grid.GetParent() is Control parent ? parent.GlobalPosition.Y : 0f;
        float top = Math.Max(capHeight + PortraitBands.RunContentTopForRelics(relicBandHeight) + 8f - parentTop, snapshot.InitialOffsetTop);
        float inset = Math.Max(0f, canvasHeight - SafeCanvasBottom(grid, canvasHeight));
        float footer = Math.Max(GridFooterHeight, inset + 272f);
        if (grid.GetParent()?.GetType().FullName == LandscapeBetweenLayout.DeckViewTypeName)
            top += PortraitDeckSort.BandHeight;
        // Three 240-unit cards, two 40-unit gaps and space for the scrollbar.
        float scale = canvasWidth / 900f;
        return (top, top + (canvasHeight - footer - parentTop - top) / scale, scale);
    }

    private static Control? GridScroll(Control grid) =>
        grid.GetNodeOrNull<Control>("%ScrollContainer") ?? grid.GetNodeOrNull<Control>("ScrollContainer");

    private void KeepGridColumnsPortrait(Control grid, float capHeight, float canvasHeight, float canvasWidth, float relicBandHeight)
    {
        if (GridScroll(grid) is not { } scroll) return;
        // A hovered holder is set straight to its hover scale and tweens back down when it loses the hover, so capping it from
        // above leaves the tween alone.
        foreach (Node child in scroll.GetChildren())
        {
            if (child is not Control holder || holder.GetType().Name != "NGridCardHolder") continue;
            if (holder.Scale.X > GridHoverScale) holder.Scale = new Vector2(GridHoverScale, GridHoverScale);
            SizeGridCardTitle(holder);
        }

        if (!_snapshots.TryGetValue(grid.GetInstanceId(), out PortraitControlSnapshot? snap)) return;
        var (top, bottom, scale) = GridBounds(grid, capHeight, canvasHeight, canvasWidth, relicBandHeight, snap);
        if (Math.Abs(grid.OffsetTop - top) > 1f || Math.Abs(grid.OffsetBottom - bottom) > 1f ||
            Math.Abs(grid.Scale.X - scale) > 0.001f)
            LayoutCardGridPortrait(grid, capHeight, canvasHeight, canvasWidth, relicBandHeight);
        else
            LayoutGridHostFooterPortrait(grid, canvasWidth, canvasHeight);

        // The grid sizes its scroll container itself after laying out cards, which can put back the old width. Columns follow
        // that width, so hold the portrait width and ask the grid to lay out again when it drifts.
        float target = grid.Size.X - GridScrollInsetLeft - GridScrollInsetRight;
        if (Math.Abs(scroll.Size.X - target) < 1f) return;
        scroll.OffsetLeft = GridScrollInsetLeft;
        scroll.OffsetRight = -GridScrollInsetRight;
        scroll.Size = new Vector2(target, scroll.Size.Y);
        grid.GetType().GetField("_needsReinit", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(grid, true);
    }

    private void SizeGridCardTitle(Control holder)
    {
        if (holder.Get("CardNode").AsGodotObject() is not Control card ||
            card.GetNodeOrNull<Label>("%TitleLabel") is not { } title) return;
        ulong id = title.GetInstanceId();
        if (_gridTitles.ContainsKey(id)) return;
        const int maxFont = 33;
        int original = title.Get("MaxFontSize").AsInt32();
        if (original <= 0 || original >= maxFont) return;
        // A card can return to the game's pool and next appear in the hand or the inspector.
        Callable leaving = Callable.From(() => RestoreGridCardTitle(id));
        _gridTitles[id] = (title, original, leaving);
        title.Connect(Node.SignalName.TreeExiting, leaving);
        title.Set("MaxFontSize", maxFont);
        title.Call("AdjustFontSize");
    }

    private void RestoreGridCardTitle(ulong id)
    {
        if (!_gridTitles.Remove(id, out var saved) || !GodotObject.IsInstanceValid(saved.Title)) return;
        if (saved.Title.IsConnected(Node.SignalName.TreeExiting, saved.Leaving))
            saved.Title.Disconnect(Node.SignalName.TreeExiting, saved.Leaving);
        saved.Title.Set("MaxFontSize", saved.MaxFont);
        saved.Title.Call("AdjustFontSize");
    }

    private void WirePileInspect(Control pileScreen, Control grid)
    {
        ulong gridId = grid.GetInstanceId();
        if (_pileInspectHandlers.ContainsKey(gridId)) return;
        ulong screenId = pileScreen.GetInstanceId();
        Callable onPressed = Callable.From((Control holder) => OnPileCardPressed(screenId, gridId, holder));
        if (grid.Connect("HolderPressed", onPressed) != Error.Ok) return;
        _pileInspectHandlers[gridId] = onPressed;
        grid.Connect(Node.SignalName.TreeExiting, Callable.From(() => UnwirePileInspect(gridId)), (uint)GodotObject.ConnectFlags.OneShot);
    }

    private void UnwirePileInspect(ulong gridId)
    {
        if (!_pileInspectHandlers.Remove(gridId, out Callable onPressed)) return;
        if (GodotObject.InstanceFromId(gridId) is Control grid && GodotObject.IsInstanceValid(grid) &&
            grid.IsConnected("HolderPressed", onPressed))
            grid.Disconnect("HolderPressed", onPressed);
    }

    private static void OnPileCardPressed(ulong screenId, ulong gridId, Control holder)
    {
        if (!SafeAreaCanvas.IsPortrait) return;
        if (GodotObject.InstanceFromId(screenId) is not Control pileScreen || !GodotObject.IsInstanceValid(pileScreen) || !pileScreen.IsVisibleInTree()) return;
        if (GodotObject.InstanceFromId(gridId) is not Control grid || !GodotObject.IsInstanceValid(grid)) return;
        if (!GodotObject.IsInstanceValid(holder)) return;
        const BindingFlags instAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags statAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        object? cardModel = holder.GetType().GetProperty("CardModel", instAll)?.GetValue(holder);
        if (cardModel == null) return;
        Type? cardModelType = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Models.CardModel");
        object? game = typeof(NGame).GetProperty("Instance", statAll)?.GetValue(null);
        MethodInfo? getInspect = typeof(NGame).GetMethod("GetInspectCardScreen", instAll, Type.EmptyTypes);
        if (cardModelType == null || game == null || getInspect?.Invoke(game, null) is not Control inspect || !GodotObject.IsInstanceValid(inspect))
            return;
        MethodInfo? open = inspect.GetType().GetMethod("Open", instAll);
        if (open == null) return;

        IList cards = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(cardModelType))!;
        IEnumerable? displayed = grid.GetType().GetProperty("CurrentlyDisplayedCards", instAll)?.GetValue(grid) as IEnumerable
            ?? grid.GetType().GetProperty("SortedCards", instAll)?.GetValue(grid) as IEnumerable;
        int index = -1;
        if (displayed != null)
        {
            foreach (object? card in displayed)
            {
                if (card == null) continue;
                if (index < 0 && ReferenceEquals(card, cardModel)) index = cards.Count;
                cards.Add(card);
            }
        }
        if (index < 0)
        {
            index = cards.Count;
            cards.Add(cardModel);
        }

        Control? backButton = pileScreen.GetNodeOrNull<Control>("BackButton");
        if (backButton != null && GodotObject.IsInstanceValid(backButton) && backButton.HasMethod("Disable"))
            backButton.Call("Disable");
        open.Invoke(inspect, [cards, index, false]);

        ulong inspectId = inspect.GetInstanceId();
        ulong backId = backButton?.GetInstanceId() ?? 0;
        Callable onVisChanged = default;
        onVisChanged = Callable.From(() =>
        {
            if (GodotObject.InstanceFromId(inspectId) is not Control insp || !GodotObject.IsInstanceValid(insp)) return;
            if (insp.Visible) return;
            if (insp.IsConnected(CanvasItem.SignalName.VisibilityChanged, onVisChanged))
                insp.Disconnect(CanvasItem.SignalName.VisibilityChanged, onVisChanged);
            if (backId != 0 && GodotObject.InstanceFromId(backId) is Control btn && GodotObject.IsInstanceValid(btn) &&
                btn.IsInsideTree() && btn.HasMethod("Enable"))
                btn.Call("Enable");
        });
        inspect.Connect(CanvasItem.SignalName.VisibilityChanged, onVisChanged);
    }

    private void LayoutGridHostFooterPortrait(Control grid, float canvasWidth, float canvasHeight)
    {
        if (grid.GetParent() is not Control host || !GodotObject.IsInstanceValid(host)) return;
        if (host.GetNodeOrNull<RichTextLabel>("%BottomLabel") is not { } label || !label.IsVisibleInTree()) return;
        Control bottomText = host.GetNodeOrNull<Control>("BottomText")
            ?? host.GetNodeOrNull<Control>("%BottomText")
            ?? (label.GetParent()?.GetParent() is Control box && !ReferenceEquals(box, host) ? box : label);

        Capture(label, captureVisible: false);
        ulong labelId = label.GetInstanceId();
        if (!_labelMaxFontSizes.ContainsKey(labelId) && label.Get("MaxFontSize").VariantType == Variant.Type.Int)
        {
            _labelMaxFontSizes[labelId] = label.Get("MaxFontSize").AsInt32();
            label.Set("MaxFontSize", GridBottomFontSize);
        }
        if (!_labelMinFontSizes.ContainsKey(labelId) && label.Get("MinFontSize").VariantType == Variant.Type.Int)
        {
            _labelMinFontSizes[labelId] = label.Get("MinFontSize").AsInt32();
            label.Set("MinFontSize", GridBottomFontSize);
        }
        SetRichFontSize(label, GridBottomFontSize);

        bool hasViewUpgrades = host.GetNodeOrNull<Control>("ViewUpgrades") is { } vu && vu.IsVisibleInTree();
        bool hasPeek = (host.GetNodeOrNull<Control>("%PeekButton") ?? host.GetNodeOrNull<Control>("PeekButton")) is { } peek && peek.IsVisibleInTree();
        bool hasLeftButton = (host.GetNodeOrNull<Control>("BackButton") ?? host.GetNodeOrNull<Control>("%Close") ?? host.GetNodeOrNull<Control>("Close")) is { } lb && lb.IsVisibleInTree();
        bool hasRightButton = (host.GetNodeOrNull<Control>("%Confirm") ?? host.GetNodeOrNull<Control>("Confirm") ?? host.GetNodeOrNull<Control>("ConfirmButton")) is { } rb && rb.IsVisibleInTree();

        float safeBottom = SafeCanvasBottom(host, canvasHeight);
        PortraitGridFooterLayout footer = PortraitBetweenMath.ComputePortraitGridFooter(
            canvasWidth, canvasHeight, safeBottom, hasViewUpgrades, hasPeek, hasLeftButton, hasRightButton, PortraitBands.MinTarget);

        Capture(bottomText, captureVisible: false);
        float maxWidth = Math.Max(320f, footer.BottomTextRight - footer.BottomTextLeft);
        string parsed = label.GetParsedText();
        Font? face = label.GetThemeFont("normal_font");
        float textW = face != null
            ? face.GetStringSize(parsed, HorizontalAlignment.Left, -1, GridBottomFontSize).X
            : parsed.Length * GridBottomFontSize * 0.55f;
        float boxNeedW = textW + 40f;

        if (!_richWrapModes.ContainsKey(labelId)) _richWrapModes[labelId] = label.AutowrapMode;
        bool wrap = boxNeedW > maxWidth;
        TextServer.AutowrapMode desiredWrap = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        if (label.AutowrapMode != desiredWrap) label.AutowrapMode = desiredWrap;
        Vector2 desiredMin = wrap ? new Vector2(maxWidth - 36f, 0f) : Vector2.Zero;
        if (label.CustomMinimumSize != desiredMin) label.CustomMinimumSize = desiredMin;

        float boxW = Math.Min(boxNeedW, maxWidth);
        float centreX = canvasWidth * 0.5f;
        if (centreX - boxW * 0.5f < footer.BottomTextLeft) centreX = footer.BottomTextLeft + boxW * 0.5f;
        if (centreX + boxW * 0.5f > footer.BottomTextRight) centreX = footer.BottomTextRight - boxW * 0.5f;
        float dx = centreX - canvasWidth * 0.5f;
        float halfSpan = wrap ? maxWidth * 0.5f : 62f;
        float minH = Math.Max(40f, bottomText.GetCombinedMinimumSize().Y);
        float offsetLeft = dx - halfSpan;
        float offsetRight = dx + halfSpan;
        float offsetBottom = -footer.BottomTextBottomMargin;
        float offsetTop = offsetBottom - minH;
        if (Math.Abs(bottomText.OffsetLeft - offsetLeft) > 0.5f ||
            Math.Abs(bottomText.OffsetRight - offsetRight) > 0.5f ||
            Math.Abs(bottomText.OffsetTop - offsetTop) > 0.5f ||
            Math.Abs(bottomText.OffsetBottom - offsetBottom) > 0.5f)
        {
            bottomText.OffsetLeft = offsetLeft;
            bottomText.OffsetRight = offsetRight;
            bottomText.OffsetTop = offsetTop;
            bottomText.OffsetBottom = offsetBottom;
        }
    }

    private void LayoutAncientPortrait(Control layout, float canvasWidth)
    {
        // The dialogue's "Continue" hint is placed 268 to 663 units right of the centre, for a desktop-wide screen; on the
        // narrow canvas its text would run past the right edge. Keep its right end inside the screen.
        if (layout.GetNodeOrNull<Control>("%FakeNextButtonContainer/FakeNextButton") is { } next)
        {
            PortraitControlSnapshot nextSnap = Capture(next, captureVisible: false);
            float shift = Math.Max(0f, nextSnap.InitialOffsetRight - (canvasWidth / 2f - AncientNextEdgeMargin));
            next.OffsetLeft = nextSnap.InitialOffsetLeft - shift;
            next.OffsetRight = nextSnap.InitialOffsetRight - shift;
        }

        // Lift the dialogue and options above the ancient's name plate in the bottom-left corner. Once only, and by moving
        // the box as it is: the game changes this box's height itself (short while the dialogue runs, so it ends above the
        // "Continue" hint, and full again for the options), so writing a height kept from an earlier moment here would cut
        // the third option off when a later layout pass comes after the options are shown.
        if (layout.GetNodeOrNull<Control>("%ContentContainer") is not { } content) return;
        if (_liftedAncientContents.Add(content.GetInstanceId()))
            content.Position -= new Vector2(0f, AncientContentLift);
    }

    /// <summary>
    /// When the last dialogue line shows, the game slides the column so the options end at the bottom of its clipped box.
    /// Taller option rows or the safe area's bottom inset move that end point. While the slide runs and its target is off by
    /// more than a unit, the game's tween is killed and an expo ease-out to the new target runs over the slide's remaining
    /// time (at least 0.25 s), with EnableAncientOptionFocus rescheduled at the slide's original 0.8 s mark. After the slide
    /// the column is kept from sitting below the target.
    /// </summary>
    private void KeepAncientOptionsInside(Control layout, float canvasHeight)
    {
        Type type = layout.GetType();
        object? lastLine = type.GetProperty("IsDialogueOnLastLine", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(layout);
        FieldInfo? tweenField = type.GetField("_contentTween", BindingFlags.Instance | BindingFlags.NonPublic);
        if (tweenField?.GetValue(layout) is not Tween tween) return;
        Control? box = layout.GetNodeOrNull<Control>("%ContentContainer");
        Control? content = box?.GetNodeOrNull<Control>("Content");
        if (lastLine is not true || box == null || content == null) return;

        float contentHeight = Math.Max(content.Size.Y, content.GetCombinedMinimumSize().Y);
        if (contentHeight <= 1f || box.Size.Y <= 1f) return;
        float safeBottom = SafeCanvasBottom(layout, canvasHeight);
        float desiredY = LandscapeLayoutMath.ComputeAncientContentTargetY(box.Size.Y, box.GlobalPosition.Y, contentHeight, safeBottom, margin: 16f);

        ulong layoutId = layout.GetInstanceId();
        bool sliding = tween.IsValid() && tween.IsRunning();
        if (sliding)
        {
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

    private static void KeepMapFtueOnScreen(Control ftue, Vector2 canvas)
    {
        // The tip opens to the right of the room it points at; on the narrow canvas that runs off the edge. Slide only the panel.
        if (ftue.GetNodeOrNull<Control>("%Header") is not { } header || ftue.GetNodeOrNull<Control>("%Positioner") is not { } positioner)
            return;
        Control panel = header;
        while (panel.GetParent() is Control parent && parent != positioner) panel = parent;
        Rect2 rect = panel.GetGlobalRect();
        float overflow = rect.End.X - (canvas.X - 16f);
        if (overflow > 0.5f) panel.Position -= new Vector2(overflow, 0f);
        else if (rect.Position.X < 16f) panel.Position += new Vector2(16f - rect.Position.X, 0f);
    }

    // The shop in rows. In the panel's own units a card slot is drawn at 0.65: 195 x 274 about its origin with its
    // price under it to 181 below the origin. A relic's icon reaches 52 above its origin and its price 69 below (a potion's
    // less); their touch boxes are the icon's size (the game sets them so), about 83 units, so six stand in a row of 1048 canvas
    // units. The slots keep the game's 0.65: it tweens them back to that after a touch.
    private const float ShopCardWidth = 300f * 0.65f;
    private const float ShopCardHalfHeight = 211f * 0.65f;
    private const float ShopCardPriceBottom = 278f * 0.65f;
    private const float ShopCardGapX = 12f;
    private const float ShopRowGap = 12f;
    private const float ShopSmallItemTop = 52f;
    private const float ShopSmallRowHeight = ShopSmallItemTop + 64f + 10f;
    private const float ShopRemovalLift = 10f;
    private const float ShopSideMargin = 16f;
    // The game slides the closed panel to y -1000, which leaves the bottom of the taller portrait panel on the screen.
    private const float ShopClosedY = -1000f;
    private const float ShopHiddenY = -3000f;
    private const float ShopDialogueLeftReach = 182f;
    private const float ShopDialogueRightReach = 98f;

    private readonly Dictionary<ulong, (bool Rows, Vector2 Canvas, float RelicBandHeight)> _shopModes = new();
    private readonly Dictionary<ulong, Control.MouseFilterEnum> _shopGroupFilters = new();

    /// <summary>
    /// The shop in portrait, laid out again whenever it changes mode, relic strip height, or canvas size. A blitz shop
    /// keeps the game's panel scaled to the width; the standard one stands in four rows that fill the screen down to the
    /// Home indicator, on a merchant rug stretched to the bottom edge, while hiding the desktop pointing arm so it never covers
    /// cards or prices.
    /// </summary>
    private void UpdateShopPortrait(Control inventory, float capHeight, Vector2 canvas, float relicBandHeight)
    {
        if (inventory.GetNodeOrNull<Control>("%SlotsContainer") is not { } slots) return;
        HideMerchantHandPortrait(inventory);
        bool blitz = slots.GetNodeOrNull<Control>("BlitzSlots") is { Visible: true };
        ulong id = inventory.GetInstanceId();
        bool known = _shopModes.TryGetValue(id, out (bool Rows, Vector2 Canvas, float RelicBandHeight) mode);
        if (!known || mode.Rows == blitz || mode.Canvas != canvas || Math.Abs(mode.RelicBandHeight - relicBandHeight) > 0.5f)
        {
            if (blitz)
            {
                RestoreShopItems(slots);
                LayoutMerchantInventoryPortrait(inventory, capHeight, canvas.X, relicBandHeight);
            }
            else
            {
                LayoutShopRows(slots, capHeight, canvas, relicBandHeight);
            }
            _shopModes[id] = (!blitz, canvas, relicBandHeight);
        }

        KeepClosedShopOutOfSight(inventory, slots);

        // The merchant's speech bubble stands at a random x between 450 and 1450 (a desktop's width), so in portrait it can be
        // off the screen; its text box reaches 182 units left of that point and 98 right.
        if (inventory.GetNodeOrNull<Node2D>("%Dialogue") is { } dialogue)
        {
            float x = Math.Clamp(dialogue.Position.X, ShopDialogueLeftReach + ShopSideMargin, canvas.X - ShopDialogueRightReach - ShopSideMargin);
            if (Math.Abs(x - dialogue.Position.X) > 0.5f) dialogue.Position = new Vector2(x, dialogue.Position.Y);
        }
    }

    private void HideMerchantHandPortrait(Control inventory)
    {
        if (inventory.GetNodeOrNull<CanvasItem>("MerchantHandContainer") is not { } hand) return;
        ulong id = hand.GetInstanceId();
        _hiddenMerchantHands.TryAdd(id, hand.Visible);
        if (hand.Visible) hand.Visible = false;
    }

    /// <summary>
    /// The game slides a closed shop's panel to y -1000, which leaves the bottom of the taller portrait panel on the screen;
    /// once it is closed and still, it waits further up. The fake merchant's panel (a subclass) too.
    /// </summary>
    private static void KeepClosedShopOutOfSight(Control inventory, Control slots)
    {
        if (slots.Position.Y <= ShopClosedY - 1f || slots.Position.Y >= ShopClosedY + 1f) return;
        if (inventory.GetType().GetProperty("IsOpen")?.GetValue(inventory) is true) return;
        for (Type? type = inventory.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetField("_inventoryTween", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is not { } field) continue;
            if (field.GetValue(inventory) is Tween { } tween && tween.IsValid() && tween.IsRunning()) return;
            break;
        }
        slots.Position = new Vector2(slots.Position.X, ShopHiddenY);
    }

    private void LayoutShopRows(Control slots, float capHeight, Vector2 canvas, float relicBandHeight)
    {
        PortraitControlSnapshot snap = Capture(slots, captureVisible: false);
        float width = snap.InitialOffsetRight - snap.InitialOffsetLeft;
        float cx = (ShopContentLeft + ShopContentRight) / 2f;
        float top = ShopContentTop;
        float cardRow = ShopCardHalfHeight + ShopCardPriceBottom + ShopRowGap;
        float contentHeight = 2f * cardRow + ShopSmallRowHeight + ShopCardHalfHeight + ShopCardPriceBottom;
        float visualTop = capHeight + PortraitBands.RunContentTopForRelics(relicBandHeight) + 8f;
        float safeBottom = SafeCanvasBottom(slots, canvas.Y);
        float rowWidth = 3f * ShopCardWidth + 2f * ShopCardGapX;
        PortraitShopLayout shop = PortraitBetweenMath.ComputePortraitShopLayout(
            canvas.X,
            canvas.Y,
            visualTop,
            safeBottom,
            ShopSideMargin,
            rowWidth,
            top,
            contentHeight);
        float scale = shop.Scale;

        slots.OffsetLeft = -cx;
        slots.OffsetRight = -cx + width;
        // The panel is the rug's TextureRect, so a taller panel stretches the rug down to the bottom of the canvas.
        slots.OffsetBottom = slots.OffsetTop + shop.RequiredRugHeight;
        slots.PivotOffset = new Vector2(cx, PortraitBetweenMath.PivotForVisualTop(ShopOpenY, top, visualTop, scale));
        slots.Scale = new Vector2(scale, scale);

        float pitch = ShopCardWidth + ShopCardGapX;
        float row0 = top + ShopCardHalfHeight;
        float row1 = row0 + cardRow;
        float smallY = top + 2f * cardRow + ShopSmallItemTop;
        float row3 = top + 2f * cardRow + ShopSmallRowHeight + ShopCardHalfHeight;
        var places = new List<(Control Item, Vector2 At)>();
        List<Control> Items(string name)
        {
            if (slots.GetNodeOrNull<Control>(name) is not { } group) return [];
            // Moving the children leaves the group's original input rectangle over other stock.
            _shopGroupFilters.TryAdd(group.GetInstanceId(), group.MouseFilter);
            group.MouseFilter = Control.MouseFilterEnum.Ignore;
            return group.GetChildren().OfType<Control>().ToList();
        }
        List<Control> character = Items("CharacterCards");
        for (int i = 0; i < character.Count; i++)
            places.Add((character[i], i < 3 ? new Vector2(cx + (i - 1) * pitch, row0) : new Vector2(cx + (i - 4) * pitch, row1)));
        if (slots.GetNodeOrNull<Control>("MerchantCardRemoval") is { } removal)
            places.Add((removal, new Vector2(cx + pitch, row1 - ShopRemovalLift)));
        List<Control> colorless = Items("ColorlessCards");
        for (int i = 0; i < colorless.Count; i++)
            places.Add((colorless[i], new Vector2(cx + (i - (colorless.Count - 1) / 2f) * pitch, row3)));
        List<Control> small = Items("Relics").Concat(Items("Potions")).ToList();
        float smallPitch = (canvas.X - 2f * ShopSideMargin) / scale / Math.Max(6, small.Count);
        for (int i = 0; i < small.Count; i++)
            places.Add((small[i], new Vector2(cx + (i - (small.Count - 1) / 2f) * smallPitch, smallY)));

        foreach ((Control item, Vector2 at) in places)
        {
            Capture(item, captureVisible: false);
            Vector2 groupAt = item.GetParent() is Control group && group != slots ? group.Position : Vector2.Zero;
            item.Position = at - groupAt;
        }
        float padWidth = Math.Min(PortraitBands.MinTarget, smallPitch * scale - 6f);
        foreach (Control item in small)
            if (item.GetNodeOrNull<Control>("Hitbox") is { } hitbox)
                EnsureHitPad(hitbox, padWidth, PortraitBands.MinTarget);
        foreach (Node cost in slots.FindChildren("Cost", "HBoxContainer", recursive: true, owned: false))
            EnlargeShopPrice((Control)cost);
        GD.Print($"Portrait between layout: shop in rows at {scale:F2} (rugH={shop.RequiredRugHeight:F0} rowsBottom={shop.ContentVisualBottom:F0}), {places.Count} items.");
    }

    /// <summary>Puts the shop's items back where the scene has them (the blitz shop, and landscape through the snapshots).</summary>
    private void RestoreShopItems(Control slots)
    {
        RestoreShopGroupFilters(slots);
        foreach (string group in new[] { "CharacterCards", "ColorlessCards", "Relics", "Potions" })
            foreach (Control item in slots.GetNodeOrNull<Control>(group)?.GetChildren().OfType<Control>() ?? Enumerable.Empty<Control>())
                if (_snapshots.TryGetValue(item.GetInstanceId(), out PortraitControlSnapshot? snap)) snap.Restore(item);
        if (slots.GetNodeOrNull<Control>("MerchantCardRemoval") is { } removal &&
            _snapshots.TryGetValue(removal.GetInstanceId(), out PortraitControlSnapshot? removalSnap))
            removalSnap.Restore(removal);
    }

    private void RestoreShopGroupFilters(Control slots)
    {
        foreach (Node child in slots.GetChildren())
            if (child is Control group && _shopGroupFilters.Remove(group.GetInstanceId(), out var filter))
                group.MouseFilter = filter;
    }

    /// <summary>
    /// After the snapshots put the panel back, its height is the game's again: open at 80, closed at -1000 (the snapshot holds
    /// the place it had when it was first laid out, which may be the other one).
    /// </summary>
    private void RestoreShopLandscape(Control inventory)
    {
        _shopModes.Remove(inventory.GetInstanceId());
        if (inventory.GetNodeOrNull<Control>("%SlotsContainer") is not { } slots) return;
        RestoreShopGroupFilters(slots);
        bool open = inventory.GetType().GetProperty("IsOpen")?.GetValue(inventory) is true;
        bool sliding = inventory.GetType().GetField("_inventoryTween", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(inventory) is Tween { } tween &&
                       tween.IsValid() && tween.IsRunning();
        if (!sliding) slots.Position = new Vector2(slots.Position.X, open ? ShopOpenY : ShopClosedY);
    }

    private void LayoutMerchantInventoryPortrait(Control inventory, float capHeight, float canvasWidth, float relicBandHeight = PortraitBands.RelicBandHeight)
    {
        if (inventory.GetNodeOrNull<Control>("%SlotsContainer") is not { } slots) return;
        PortraitControlSnapshot snap = Capture(slots, captureVisible: false);
        float width = snap.InitialOffsetRight - snap.InitialOffsetLeft;
        float scale = PortraitBetweenMath.FitScale(ShopContentRight - ShopContentLeft, canvasWidth - 20f);
        float contentCentre = (ShopContentLeft + ShopContentRight) / 2f;
        float visualTop = capHeight + PortraitBands.RunContentTopForRelics(relicBandHeight) + 8f;
        // The game slides the panel's y between -1000 and 80; only x follows the anchors, so centre the content with offsets
        // and lift it under the top bar with the pivot.
        slots.OffsetLeft = -contentCentre;
        slots.OffsetRight = -contentCentre + width;
        slots.OffsetBottom = snap.InitialOffsetBottom;
        slots.PivotOffset = new Vector2(contentCentre, PortraitBetweenMath.PivotForVisualTop(ShopOpenY, ShopContentTop, visualTop, scale));
        slots.Scale = new Vector2(scale, scale);

        // Relics and potions are three to a row, 116 units apart on the canvas with 111 between the two rows, and their
        // hit boxes are 97 and 56 units: each gets the largest hit area that cannot reach its neighbours.
        foreach (string group in new[] { "Relics", "Potions" })
        {
            if (slots.GetNodeOrNull<Control>(group) is not { } items) continue;
            foreach (Control item in items.GetChildren().OfType<Control>())
                if (item.GetNodeOrNull<Control>("Hitbox") is { } hitbox)
                    EnsureHitPad(hitbox, ShopItemPadWidth, ShopItemPadHeight);
        }

        foreach (Node cost in slots.FindChildren("Cost", "HBoxContainer", recursive: true, owned: false))
            EnlargeShopPrice((Control)cost);
    }

    /// <summary>
    /// A shop price is a gold icon and a 39 unit number in a slot drawn at 0.65, in a shop scaled down to the screen's width:
    /// 6.8 points. In portrait the number is set to about 11 points on the screen whatever the scales, and the icon
    /// grows with it. The price row is centred under its item, and the items are far enough apart for the wider row.
    /// </summary>
    private void EnlargeShopPrice(Control cost)
    {
        if (cost.GetNodeOrNull<Label>("CostLabel") is not { } label || !label.IsInsideTree()) return;
        float scale = label.GetGlobalTransformWithCanvas().Scale.Y;
        if (scale < 0.01f) return;
        int gameFont = GameLabelFontSize(label);
        int font = (int)MathF.Ceiling(ShopPriceUnits / scale);
        if (font <= gameFont) return;
        SetLabelFontSize(label, font);
        foreach (string limit in new[] { "MinFontSize", "MaxFontSize" })
        {
            Dictionary<ulong, int> kept = limit == "MinFontSize" ? _labelMinFontSizes : _labelMaxFontSizes;
            ulong id = label.GetInstanceId();
            if (label.Get(limit).VariantType != Variant.Type.Int) continue;
            if (!kept.ContainsKey(id)) kept[id] = label.Get(limit).AsInt32();
            label.Set(limit, font);
        }
        foreach (TextureRect icon in cost.GetChildren().OfType<TextureRect>())
        {
            PortraitControlSnapshot snap = Capture(icon, captureVisible: false);
            icon.CustomMinimumSize = snap.InitialCustomMinimumSize * ((float)font / gameFont);
        }
    }

    /// <summary>Sets a label's font size in portrait, keeping the game's own to put back in landscape.</summary>
    private void SetLabelFontSize(Control label, int size)
    {
        ulong id = label.GetInstanceId();
        if (!_labelFontSizes.ContainsKey(id))
            _labelFontSizes[id] = (label.HasThemeFontSizeOverride("font_size"), label.GetThemeFontSize("font_size"));
        if (label.GetThemeFontSize("font_size") != size) label.AddThemeFontSizeOverride("font_size", size);
    }

    private int GameLabelFontSize(Control label) =>
        _labelFontSizes.TryGetValue(label.GetInstanceId(), out (bool Had, int Size) kept) ? kept.Size : label.GetThemeFontSize("font_size");

    private void LayoutEventPortrait(Control layout, float capHeight, float canvasHeight, float canvasWidth)
    {
        if (layout.GetType().FullName != EventLayoutTypeName) return;
        float bandTop = capHeight + PortraitBands.TopBarHeight;
        float artCentre = bandTop + 540f;
        float shiftY = artCentre - (canvasHeight / 2f + EventArtCentreY);
        foreach (string name in new[] { "%Portrait", "%VfxContainer" })
        {
            if (layout.GetNodeOrNull<Control>(name) is not { } art) continue;
            PortraitControlSnapshot snap = Capture(art, captureVisible: false);
            art.OffsetLeft = snap.InitialOffsetLeft + EventArtShiftX;
            art.OffsetRight = snap.InitialOffsetRight + EventArtShiftX;
            art.OffsetTop = snap.InitialOffsetTop + shiftY;
            art.OffsetBottom = snap.InitialOffsetBottom + shiftY;
        }
        if (layout.GetNodeOrNull<Control>("VBoxContainer") is { } text)
        {
            Capture(text, captureVisible: false);
            float rootTop = layout.OffsetTop;
            float top = bandTop + 1080f - 40f - rootTop;
            text.OffsetLeft = -(canvasWidth / 2f) + 40f;
            text.OffsetRight = canvasWidth / 2f - 40f;
            text.OffsetTop = top;
        }
        // The description is drawn at 26 units (9 points); it does not size itself, so its font sizes are set to 11 points.
        if (layout.GetNodeOrNull<Control>("%EventDescription") is { } description)
            SetRichFontSize(description, EventTextFontSize);
        _events.Add(layout.GetInstanceId());
        KeepEventTextOnScreen(layout, capHeight, new Vector2(canvasWidth, canvasHeight));
    }

    /// <summary>
    /// With larger text and option rows a long event can be taller than the room under the art. The text block is anchored
    /// at its top and grows down, so when its bottom would pass the screen's bottom it is lifted over the art's lower edge
    /// by what is missing.
    /// </summary>
    private static void KeepEventTextOnScreen(Control layout, float capHeight, Vector2 canvas)
    {
        if (layout.GetNodeOrNull<Control>("VBoxContainer") is not { } text) return;
        float baseTop = capHeight + PortraitBands.TopBarHeight + 1080f - 40f - layout.OffsetTop;
        float bottom = layout.GlobalPosition.Y + baseTop + text.GetCombinedMinimumSize().Y;
        float lift = Math.Clamp(bottom - (canvas.Y - EventBottomMargin), 0f, EventMaxLift);
        float top = baseTop - lift;
        if (Math.Abs(text.OffsetTop - top) > 0.5f) text.OffsetTop = top;
    }

    /// <summary>
    /// An event's option row is 100 units tall (35 points) with text of up to 24 units (8 points). In the default event
    /// layout the row becomes 44 points tall, its frame follows, and its text gets the row's full width and may size itself
    /// up to 11 points. The ancients' options keep their own layout.
    /// </summary>
    private void LayoutEventOptionPortrait(Control option)
    {
        bool inDefaultLayout = false, inAncientLayout = false;
        for (Node? node = option.GetParent(); node != null && !inDefaultLayout && !inAncientLayout; node = node.GetParent())
        {
            inDefaultLayout = node.GetType().FullName == EventLayoutTypeName;
            inAncientLayout = node.GetType().FullName == AncientLayoutTypeName;
        }
        if (inAncientLayout) LayoutAncientOptionPortrait(option);
        if (!inDefaultLayout) return;

        PortraitControlSnapshot snap = Capture(option, captureVisible: false);
        option.CustomMinimumSize = new Vector2(snap.InitialCustomMinimumSize.X, PortraitBands.MinTarget);
        foreach (string name in new[] { "Shadow", "Outline" })
        {
            // Both are centred on the row and 100 units tall whatever the row's height.
            if (option.GetNodeOrNull<Control>(name) is not { } frame) continue;
            Capture(frame, captureVisible: false);
            frame.OffsetTop = -PortraitBands.MinTarget / 2f;
            frame.OffsetBottom = PortraitBands.MinTarget / 2f;
        }
        GrowOptionFlashes(option, PortraitBands.MinTarget - snap.InitialCustomMinimumSize.Y);
        if (option.GetNodeOrNull<Control>("%Text") is { } label)
        {
            // The text sizes itself between its smallest and largest font when its box changes, so the limit goes up first.
            ulong id = label.GetInstanceId();
            if (!_labelMaxFontSizes.ContainsKey(id) && label.Get("MaxFontSize").VariantType == Variant.Type.Int)
            {
                _labelMaxFontSizes[id] = label.Get("MaxFontSize").AsInt32();
                label.Set("MaxFontSize", EventTextFontSize);
            }
            PortraitControlSnapshot textSnap = Capture(label, captureVisible: false);
            label.AnchorRight = 1f;
            label.AnchorBottom = 1f;
            label.OffsetLeft = textSnap.InitialOffsetLeft;
            label.OffsetTop = textSnap.InitialOffsetTop;
            label.OffsetRight = -36f;
            label.OffsetBottom = -13f;
        }
    }

    /// <summary>
    /// An ancient's option row (Neow's and the others') is 1000 x 100 units, 34 points tall, with text of up to 24 units (8
    /// points). In portrait the row is 44 points tall, its outline and its icon and text row grow with it, and the text may
    /// size itself up to 11 points. The game places the column from the rows' sizes when the options
    /// show, so the taller rows stay inside the screen.
    /// </summary>
    private void LayoutAncientOptionPortrait(Control option)
    {
        PortraitControlSnapshot snap = Capture(option, captureVisible: false);
        float grow = PortraitBands.MinTarget - snap.InitialCustomMinimumSize.Y;
        if (grow <= 0f) return;
        option.CustomMinimumSize = new Vector2(snap.InitialCustomMinimumSize.X, PortraitBands.MinTarget);
        if (option.GetNodeOrNull<Control>("Outline") is { } outline)
        {
            // Centred on the row, a little taller than it.
            PortraitControlSnapshot outlineSnap = Capture(outline, captureVisible: false);
            outline.OffsetTop = outlineSnap.InitialOffsetTop - grow / 2f;
            outline.OffsetBottom = outlineSnap.InitialOffsetBottom + grow / 2f;
        }
        GrowOptionFlashes(option, grow);
        if (option.GetNodeOrNull<Control>("HBoxContainer") is { } row)
        {
            // Placed by its offsets inside the row, 13 units from its top and bottom.
            PortraitControlSnapshot rowSnap = Capture(row, captureVisible: false);
            row.OffsetBottom = rowSnap.InitialOffsetBottom + grow;
        }
        if (option.GetNodeOrNull<Control>("%Text") is { } label)
        {
            PortraitControlSnapshot textSnap = Capture(label, captureVisible: false);
            label.CustomMinimumSize = new Vector2(
                Math.Max(textSnap.InitialCustomMinimumSize.X, 860f),
                Math.Max(textSnap.InitialCustomMinimumSize.Y, 74f + grow));
            ulong id = label.GetInstanceId();
            if (!_labelMaxFontSizes.ContainsKey(id) && label.Get("MaxFontSize").VariantType == Variant.Type.Int)
            {
                _labelMaxFontSizes[id] = label.Get("MaxFontSize").AsInt32();
                label.Set("MaxFontSize", EventTextFontSize);
            }
            if (!_labelMinFontSizes.ContainsKey(id) && label.Get("MinFontSize").VariantType == Variant.Type.Int)
            {
                _labelMinFontSizes[id] = label.Get("MinFontSize").AsInt32();
                label.Set("MinFontSize", 24);
            }
            SetRichFontSize(label, EventTextFontSize);
            if (label.IsInsideTree() && label.HasMethod("RefreshSize")) label.Call("RefreshSize");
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
            PortraitControlSnapshot flashSnap = Capture(flash, captureVisible: false);
            flash.OffsetTop = flashSnap.InitialOffsetTop - grow / 2f;
            flash.OffsetBottom = flashSnap.InitialOffsetBottom + grow / 2f;
        }
    }

    /// <summary>
    /// An ancient's dialogue line is a speech bubble 800 units wide with its text at a fixed 24 units (8 points). In portrait
    /// it takes the column's full width and its text is drawn at 11 points; the bubble grows with the text. The line is not a
    /// touch target of its own: a touch anywhere on the screen moves the dialogue on.
    /// </summary>
    private void LayoutAncientDialogueLinePortrait(Control line)
    {
        foreach (string path in new[] { ".", "DialogueContainer", "DialogueContainer/TextContainer/Text" })
        {
            if (line.GetNodeOrNull<Control>(path) is not { } part) continue;
            PortraitControlSnapshot snap = Capture(part, captureVisible: false);
            part.CustomMinimumSize = new Vector2(snap.InitialCustomMinimumSize.X + AncientDialogueWiden, snap.InitialCustomMinimumSize.Y);
        }
        if (line.GetNodeOrNull<Control>("DialogueContainer/TextContainer/Text") is { } text)
        {
            ulong id = text.GetInstanceId();
            if (!_labelMaxFontSizes.ContainsKey(id) && text.Get("MaxFontSize").VariantType == Variant.Type.Int)
            {
                _labelMaxFontSizes[id] = text.Get("MaxFontSize").AsInt32();
                text.Set("MaxFontSize", EventTextFontSize);
            }
            if (!_labelMinFontSizes.ContainsKey(id) && text.Get("MinFontSize").VariantType == Variant.Type.Int)
            {
                _labelMinFontSizes[id] = text.Get("MinFontSize").AsInt32();
                text.Set("MinFontSize", EventTextFontSize);
            }
            SetRichFontSize(text, EventTextFontSize);
        }
    }

    /// <summary>
    /// The banner that names an ancient: its epithet is drawn at 22 units (7.6 pt) centred under the name as it appears, then
    /// at 18 (6.2 pt) on the lower edge under the name in the lower left corner. The game sets each size once, so the epithet is
    /// kept at 11 pt each frame. The name moves up by what the epithet's text grows toward it, or their outlines would touch.
    /// </summary>
    private void KeepAncientEpithetReadable(Control banner)
    {
        if (banner.GetNodeOrNull<Label>("Epithet") is not { } epithet) return;
        ulong id = epithet.GetInstanceId();
        int size = epithet.GetThemeFontSize("font_size");
        if (size < ReadableFontSize)
        {
            _labelFontSizes[id] = (epithet.HasThemeFontSizeOverride("font_size"), size);
            epithet.AddThemeFontSizeOverride("font_size", ReadableFontSize);
        }
        if (epithet.GetNodeOrNull<Control>("Title") is not { } title || !_labelFontSizes.TryGetValue(id, out (bool Had, int Size) game))
            return;
        float rise = (ReadableFontSize - game.Size) * (epithet.VerticalAlignment == VerticalAlignment.Bottom ? 1f : 0.5f);
        ulong titleId = title.GetInstanceId();
        float y = title.Position.Y;
        float gameY = _ancientTitles.TryGetValue(titleId, out (float GameY, float PortraitY) placed) && Mathf.IsEqualApprox(y, placed.PortraitY)
            ? placed.GameY
            : y;
        float portraitY = gameY - rise;
        if (!Mathf.IsEqualApprox(y, portraitY)) title.Position = new Vector2(title.Position.X, portraitY);
        _ancientTitles[titleId] = (gameY, portraitY);
    }

    /// <summary>
    /// The rest site's options are a row of 247 x 163 buttons, 100 apart, with a 28 unit (10 point) label under each.
    /// Up to three options stay in one scaled row; four or more wrap into two rows inside ChoicesContainer without
    /// reparenting, pushing Description below the second row so buttons stay large and tappable.
    /// </summary>
    private void UpdateRestSitePortrait(Control room, Vector2 canvas)
    {
        if (room.GetNodeOrNull<Control>("%ChoicesContainer") is not { } choices) return;
        List<Control> buttons = choices.GetChildren().OfType<Control>()
            .Where(c => c.Visible && !c.IsQueuedForDeletion())
            .ToList();
        if (buttons.Count >= 4)
        {
            PortraitRestSiteTwoRowLayout layout = PortraitBetweenMath.ComputeRestSiteTwoRowLayout(buttons.Count, canvas.X);
            PortraitControlSnapshot snap = Capture(choices, captureVisible: false);
            _restTwoRowContainers.Add(choices.GetInstanceId());
            float halfW = layout.ContainerWidth * 0.5f;
            float targetBottom = snap.InitialOffsetTop + layout.ContainerHeight;
            if (Math.Abs(choices.OffsetLeft + halfW) > 0.5f || Math.Abs(choices.OffsetRight - halfW) > 0.5f ||
                Math.Abs(choices.OffsetTop - snap.InitialOffsetTop) > 0.5f || Math.Abs(choices.OffsetBottom - targetBottom) > 0.5f)
            {
                choices.OffsetLeft = -halfW;
                choices.OffsetRight = halfW;
                choices.OffsetTop = snap.InitialOffsetTop;
                choices.OffsetBottom = targetBottom;
            }
            var twoRowPivot = new Vector2(halfW, 0f);
            var twoRowScale = new Vector2(layout.Scale, layout.Scale);
            if (!choices.PivotOffset.IsEqualApprox(twoRowPivot)) choices.PivotOffset = twoRowPivot;
            if (!choices.Scale.IsEqualApprox(twoRowScale)) choices.Scale = twoRowScale;
            for (int i = 0; i < buttons.Count && i < layout.Positions.Count; i++)
            {
                var pos = new Vector2(layout.Positions[i].CenterX, layout.Positions[i].CenterY);
                if (buttons[i].Position.DistanceSquaredTo(pos) > 0.25f) buttons[i].Position = pos;
            }
            if (room.GetNodeOrNull<Control>("%Description") is { } desc)
            {
                PortraitControlSnapshot descSnap = Capture(desc, captureVisible: false);
                float descTop = Math.Max(descSnap.InitialOffsetTop, snap.InitialOffsetTop + layout.VisualHeight + 28f);
                float descHeight = descSnap.InitialOffsetBottom - descSnap.InitialOffsetTop;
                if (Math.Abs(desc.OffsetTop - descTop) > 0.5f || Math.Abs(desc.OffsetBottom - (descTop + descHeight)) > 0.5f)
                {
                    desc.OffsetTop = descTop;
                    desc.OffsetBottom = descTop + descHeight;
                }
            }
            return;
        }

        float width = choices.GetCombinedMinimumSize().X;
        float scale = Math.Clamp(
            PortraitBetweenMath.FitScale(width, canvas.X - 40f, RestChoicesMaxScale), RestChoicesMinScale, RestChoicesMaxScale);
        var pivot = new Vector2(choices.Size.X / 2f, RestChoicesPivotY);
        if (Mathf.IsEqualApprox(choices.Scale.X, scale) && choices.PivotOffset.IsEqualApprox(pivot)) return;
        Capture(choices, captureVisible: false);
        choices.PivotOffset = pivot;
        choices.Scale = new Vector2(scale, scale);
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

    /// <summary>
    /// Gives a control a hit area of at least this size on the canvas, centred on it, without changing its picture
    /// (<see cref="PhoneHitArea"/>). A container would lay the area out as one of its own children, so there it hangs
    /// from a child the container may size as it likes. Taken away again in landscape.
    /// </summary>
    private void EnsureHitPad(Control target, float canvasWidth, float canvasHeight)
    {
        if (!target.IsInsideTree()) return;
        Vector2 scale = target.GetGlobalTransformWithCanvas().Scale.Abs();
        if (scale.X < 0.01f || scale.Y < 0.01f) return;
        float growX = Math.Max(0f, canvasWidth / scale.X - target.Size.X) / 2f;
        float growY = Math.Max(0f, canvasHeight / scale.Y - target.Size.Y) / 2f;
        if (!PhoneHitArea.IsContainer(target))
        {
            PhoneHitArea.Grow(target, growX, growY, growX, growY);
            _hitAreaTargets.Add(target.GetInstanceId());
            return;
        }

        Control? holder = target.GetNodeOrNull<Control>(HitPadHolderName);
        if (holder == null)
        {
            holder = new Control { Name = HitPadHolderName, MouseFilter = Control.MouseFilterEnum.Ignore };
            var pad = new Control
            {
                Name = PhoneHitArea.NodeName,
                MouseFilter = Control.MouseFilterEnum.Pass,
                FocusMode = Control.FocusModeEnum.None,
            };
            pad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            holder.AddChild(pad);
            target.AddChild(holder);
            _hitPadHolders.Add(holder.GetInstanceId());
        }
        if (holder.GetNodeOrNull<Control>(PhoneHitArea.NodeName) is { } area)
        {
            area.OffsetLeft = -growX;
            area.OffsetTop = -growY;
            area.OffsetRight = growX;
            area.OffsetBottom = growY;
        }
    }

    /// <summary>
    /// Sets the limits a label that fits its text to its box (MegaLabel, MegaRichTextLabel) sizes it between, keeping the game's
    /// limits for landscape, and refits it.
    /// </summary>
    private void SetFontLimits(Control label, int min, int max)
    {
        if (label.Get("MinFontSize").VariantType != Variant.Type.Int || label.Get("MaxFontSize").VariantType != Variant.Type.Int) return;
        if (label.Get("MinFontSize").AsInt32() == min && label.Get("MaxFontSize").AsInt32() == max) return;
        ulong id = label.GetInstanceId();
        _labelMinFontSizes.TryAdd(id, label.Get("MinFontSize").AsInt32());
        _labelMaxFontSizes.TryAdd(id, label.Get("MaxFontSize").AsInt32());
        label.Set("MinFontSize", min);
        label.Set("MaxFontSize", max);
        _refitLabels.Add(id);
        if (label.IsInsideTree()) label.Call("AdjustFontSize");
    }

    /// <summary>Sets every font size of a rich text label that does not size itself, keeping what it had for landscape.</summary>
    private void SetRichFontSize(Control label, int size)
    {
        ulong id = label.GetInstanceId();
        if (!_richFontSizes.ContainsKey(id))
            _richFontSizes[id] = RichFontSizeNames
                .Select(name => (label.HasThemeFontSizeOverride(name), label.HasThemeFontSizeOverride(name) ? label.GetThemeFontSize(name) : 0))
                .ToArray();
        foreach (string name in RichFontSizeNames)
            if (!label.HasThemeFontSizeOverride(name) || label.GetThemeFontSize(name) != size)
                label.AddThemeFontSizeOverride(name, size);
    }

    /// <summary>Top of the band below the top bar and relic strip, and the bottom of the band above the back button.</summary>
    public static (float Top, float Bottom) VisibleBand(Window root)
    {
        float canvasHeight = Math.Max(root.GetVisibleRect().Size.Y, SafeAreaCanvas.MinPortraitHeight);
        double inset = SafeAreaCanvas.TopInset();
        float cap = inset > 0 ? MathF.Ceiling((float)(inset * canvasHeight)) : 162f;
        cap = Math.Max(cap, 136f);
        return (cap + PortraitBands.TopBarHeight + 200f, canvasHeight - 150f);
    }

    public static MapScrollRange MapScrollLimits(Control map, Window root)
    {
        (float top, float bottom) = VisibleBand(root);
        Type type = map.GetType();
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        if (map.GetNodeOrNull<Control>("TheMap") is not { } theMap ||
            type.GetField("_bossPointNode", Flags)?.GetValue(map) is not Control boss || !GodotObject.IsInstanceValid(boss) ||
            type.GetField("_startingPointNode", Flags)?.GetValue(map) is not Control start || !GodotObject.IsInstanceValid(start))
            return new MapScrollRange(-600f, 1800f);
        Control topBoss = type.GetField("_secondBossPointNode", Flags)?.GetValue(map) is Control second && GodotObject.IsInstanceValid(second) && second.IsVisibleInTree() &&
            second.GlobalPosition.Y < boss.GlobalPosition.Y ? second : boss;
        float bossTop = topBoss.GetGlobalRect().Position.Y - theMap.GlobalPosition.Y;
        float startBottom = start.GetGlobalRect().End.Y - theMap.GlobalPosition.Y;
        return PortraitBetweenMath.MapScrollRange(bossTop - 20f, startBottom + 20f, top, bottom);
    }

    /// <summary>One line naming the visible between-fight screens and their rectangles, for the proof log.</summary>
    public static string DescribeForProof(Node root)
    {
        var parts = new List<string>();
        foreach (Node node in Descendants(root))
        {
            if (node is not Control control || !control.IsVisibleInTree()) continue;
            string? name = control.GetType().FullName;
            if (name == null || !name.StartsWith("MegaCrit.Sts2.Core.Nodes.", StringComparison.Ordinal)) continue;
            string shortName = control.GetType().Name;
            if (shortName is "NMapScreen" or "NRewardsScreen" or "NCardRewardSelectionScreen" or "NDeckViewScreen" or "NCardGrid"
                or "NEventRoom" or "NEventLayout" or "NAncientEventLayout" or "NMerchantRoom" or "NStandardMerchantRoom"
                or "NMerchantInventory" or "NRestSiteRoom" or "NTreasureRoom" or "NProceedButton")
            {
                Rect2 r = control.GetGlobalRect();
                parts.Add($"{shortName}[{r.Position.X:F0},{r.Position.Y:F0} {r.Size.X:F0}x{r.Size.Y:F0}]");
                if (shortName == "NMapScreen" && control.GetNodeOrNull<Control>("TheMap") is { } theMap &&
                    control.GetType().GetField("_bossPointNode", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(control) is Control boss)
                    parts.Add($"mapY={theMap.Position.Y:F0} boss=[{boss.GetGlobalRect().Position.Y:F0}..{boss.GetGlobalRect().End.Y:F0}]");
                if (shortName == "NMerchantInventory" && control.GetNodeOrNull<Control>("%SlotsContainer") is { } slotsNode)
                    parts.Add($"slots=[{slotsNode.GetGlobalRect().Position.X:F0},{slotsNode.GetGlobalRect().Position.Y:F0} scale={slotsNode.Scale.X:F2} pivot={slotsNode.PivotOffset.Y:F0} off={slotsNode.OffsetLeft:F0}]");
                if (shortName == "NCardGrid" && (control.GetNodeOrNull<Control>("%ScrollContainer") ?? control.GetNodeOrNull<Control>("ScrollContainer")) is { } scrollNode)
                    parts.Add($"scroll=[{scrollNode.Size.X:F0}x{scrollNode.Size.Y:F0} off={scrollNode.OffsetLeft:F0},{scrollNode.OffsetRight:F0} anchors={scrollNode.AnchorLeft},{scrollNode.AnchorRight} gridSize={control.Size.X:F0}]");
                if (shortName == "NCardGrid" && control.GetType().GetProperty("Columns", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(control) is int columns)
                    parts.Add($"columns={columns}");
            }
        }
        return "screens=" + string.Join(" ", parts.Distinct());
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            yield return child;
            foreach (Node below in Descendants(child)) yield return below;
        }
    }
}
