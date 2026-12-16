using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Keeps hover tips inside safe screen bounds and legible in both orientations. In portrait it fits tips inside
/// the narrow 1080-wide canvas at <see cref="PortraitTipScale"/>; in landscape it respects Safe Area / Full Screen
/// margins and Home-indicator clearance at <see cref="LandscapeLayoutMath.LandscapeTipScale"/> while keeping
/// combat tips clear of visible enemy intents.
/// </summary>
internal sealed class PhoneHoverTips
{
    private const string TipSetTypeName = "MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet";
    private const string TouchHidden = "phone_touch_hidden";

    // These tips name a keyboard shortcut (Escape, M, D) that a phone does not have.
    private static readonly HashSet<string> ShortcutButtonTypes = new()
    {
        "NTopBarPauseButton", "NTopBarMapButton", "NTopBarDeckButton",
    };
    private const float Margin = 10f;
    private const float Gap = 8f;

    /// <summary>Tips drawn at 1.4 times the game's size in portrait: about 11 pt text on a 375 pt wide phone.</summary>
    public const float PortraitTipScale = 1.4f;

    /// <summary>The smallest scale a column is shrunk to so it fits above or below its item; below that it stays readable over it.</summary>
    public const float MinFitScale = 0.9f;

    private readonly Dictionary<ulong, ColumnState> _columns = new();
    private FieldInfo? _ownerField;
    private FieldInfo? _textField;
    private FieldInfo? _cardField;
    private PropertyInfo? _containerProp;
    private PropertyInfo? _gameInstance;
    private PropertyInfo? _combatRoomInstance;
    private PropertyInfo? _mapScreenInstance;
    private PropertyInfo? _overlayStackInstance;
    private PropertyInfo? _overlayScreenCount;
    private bool _resolved;
    private bool _failed;
    private int _errors;
    private int _frame;

    private sealed class ColumnState
    {
        public Vector2 Original;
        public Vector2 Written;
    }

    /// <summary>
    /// Portrait Mode changed: a tip still on screen goes back to where the game put it, at the game's size, and the tips
    /// tracked so far are forgotten.
    /// </summary>
    public void Release()
    {
        foreach ((ulong id, ColumnState state) in _columns)
        {
            if (GodotObject.InstanceFromId(id) is not Control column || !GodotObject.IsInstanceValid(column)) continue;
            // A column the game has placed again since the last pass is already the game's.
            if ((column.Position - state.Written).LengthSquared() <= 0.25f) column.Position = state.Original;
            column.Scale = Vector2.One;
        }
        _columns.Clear();
    }

    /// <summary>Called each frame in both orientations.</summary>
    public void OnProcessFrame(SceneTree tree)
    {
        if (_failed || !GodotObject.IsInstanceValid(tree.Root)) return;
        try
        {
            Node? container = TipsContainer();
            if (container == null || container.GetChildCount() == 0)
            {
                if (_columns.Count > 0 && ++_frame % 120 == 0) _columns.Clear();
                return;
            }
            bool portrait = SafeAreaCanvas.IsPortrait;
            Rect2 canvas = tree.Root.GetVisibleRect();
            LandscapeSafeBounds landscapeSafe = portrait ? default : LandscapeSafeArea.Measure(tree.Root);
            List<UiRect> combatIntents = CollectCombatIntentRects();
            foreach (Node child in container.GetChildren())
            {
                if (child is not Control set || set.GetType().FullName != TipSetTypeName || set.IsQueuedForDeletion()) continue;
                try
                {
                    if (PhoneTouchScroll.UsingTouch && _ownerField?.GetValue(set) is Control owner && HiddenOnTouch(owner, portrait))
                    {
                        if (set.HasMeta(TouchHidden)) continue;
                        if (!set.Visible) continue;
                        set.SetMeta(TouchHidden, true);
                        set.Hide();
                        continue;
                    }
                    if (set.HasMeta(TouchHidden))
                    {
                        set.RemoveMeta(TouchHidden);
                        set.Show();
                    }
                    if (!set.Visible) continue;
                    if (portrait) FitSet(set, canvas, PortraitTipScale, combatIntents);
                    else FitSetLandscape(set, canvas, landscapeSafe, combatIntents);
                }
                catch (Exception error)
                {
                    // One tip set that cannot be fitted is left as the game placed it; the others are still fitted.
                    if (++_errors <= 3) GD.PrintErr("Phone hover tips: a tip set was left as the game placed it: ", error);
                    if (_errors >= 50) throw;
                }
            }
            if (++_frame % 600 == 0) Prune();
        }
        catch (Exception error)
        {
            _failed = true;
            GD.PrintErr("Phone hover tips: turned off after repeated errors: ", error.Message);
        }
    }

    private Node? TipsContainer()
    {
        if (!_resolved)
        {
            _resolved = true;
            Assembly sts2 = typeof(NGame).Assembly;
            Type? setType = sts2.GetType(TipSetTypeName);
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            _ownerField = setType?.GetField("_owner", inst);
            _textField = setType?.GetField("_textHoverTipContainer", inst);
            _cardField = setType?.GetField("_cardHoverTipContainer", inst);
            _containerProp = typeof(NGame).GetProperty("HoverTipsContainer", inst);
            _gameInstance = typeof(NGame).GetProperty("Instance", stat);
            _combatRoomInstance = sts2.GetType(PortraitCombatLayout.CombatRoomTypeName)?.GetProperty("Instance", stat);
            _mapScreenInstance = sts2.GetType(PortraitBetweenLayout.MapScreenTypeName)?.GetProperty("Instance", stat);
            Type? overlayType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack");
            _overlayStackInstance = overlayType?.GetProperty("Instance", stat);
            _overlayScreenCount = overlayType?.GetProperty("ScreenCount", inst);
            if (_textField == null || _cardField == null || _containerProp == null || _gameInstance == null)
            {
                _failed = true;
                GD.PrintErr("Phone hover tips: the game's tip set no longer has the expected members; tips are left as the game places them.");
                return null;
            }
        }
        return _gameInstance!.GetValue(null) is Node game && GodotObject.IsInstanceValid(game) ? _containerProp!.GetValue(game) as Node : null;
    }

    private static bool IsLandscapeRewardOwner(Control? owner) =>
        owner?.GetParent() is Control row && row.Name == "CardRow" &&
        row.GetParent()?.GetParent() is Control screen &&
        screen.GetType().FullName == PortraitBetweenLayout.CardRewardTypeName;

    private List<UiRect> CollectCombatIntentRects()
    {
        var intents = new List<UiRect>();
        object? stack = _overlayStackInstance?.GetValue(null);
        if (stack != null && Convert.ToInt32(_overlayScreenCount?.GetValue(stack) ?? 0) > 0)
            return intents;
        if (_mapScreenInstance?.GetValue(null) is Control map && GodotObject.IsInstanceValid(map) && map.IsVisibleInTree())
            return intents;
        if (_combatRoomInstance?.GetValue(null) is not Control room || !GodotObject.IsInstanceValid(room) || !room.IsVisibleInTree())
            return intents;
        Control? scene = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
        Control? enemies = scene?.GetNodeOrNull<Control>("%EnemyContainer") ?? scene?.GetNodeOrNull<Control>("EnemyContainer");
        if (enemies == null || !enemies.IsVisibleInTree()) return intents;

        var stackNodes = new Stack<Node>();
        stackNodes.Push(enemies);
        while (stackNodes.Count > 0)
        {
            Node n = stackNodes.Pop();
            if (n is Control c && c.IsVisibleInTree() && c.GetType().Name == "NIntent")
            {
                Rect2 r = OwnerRect(c).Grow(8f);
                if (r.HasArea()) intents.Add(new UiRect(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y));
                continue;
            }
            foreach (Node child in n.GetChildren()) stackNodes.Push(child);
        }
        return intents;
    }

    private void FitSetLandscape(Control set, Rect2 canvas, LandscapeSafeBounds safe, List<UiRect> combatIntents)
    {
        var ownerControl = _ownerField?.GetValue(set) as Control;
        if (IsLandscapeRewardOwner(ownerControl)) return;

        Rect2? ownerRect = ownerControl != null && GodotObject.IsInstanceValid(ownerControl) && ownerControl.IsInsideTree()
            ? ExpandedOwnerRect(ownerControl, canvas)
            : null;
        UiRect? ownerUi = ownerRect is { } or ? new UiRect(or.Position.X, or.Position.Y, or.Size.X, or.Size.Y) : null;
        Transform2D toCanvas = set.GetGlobalTransformWithCanvas();

        var avoid = new List<UiRect>(combatIntents.Count + 6);
        avoid.AddRange(combatIntents);
        if (ownerControl != null && GodotObject.IsInstanceValid(ownerControl) &&
            FindShopInventory(ownerControl) is { } inventory)
        {
            if (inventory.GetNodeOrNull<Control>("PhoneShopCardDetail") is { } detail && detail.IsVisibleInTree())
                avoid.Add(ToUiRect(detail.GetGlobalRect().Grow(8f)));
            if (PhoneChoiceConfirm.ShopBuyButton() is { } buy && buy.IsVisibleInTree())
                avoid.Add(ToUiRect(buy.GetGlobalRect().Grow(8f)));
            if (inventory.GetNodeOrNull<Control>("%BackButton") is { } backBtn &&
                GodotObject.IsInstanceValid(backBtn) && backBtn.IsVisibleInTree())
                avoid.Add(ToUiRect(backBtn.GetGlobalRect().Grow(8f)));
        }
        if (ownerControl != null && GodotObject.IsInstanceValid(ownerControl) &&
            FindAncestorByName(ownerControl, "NChooseACardSelectionScreen") is { } chooseScreen)
        {
            foreach (string path in new[] { "Banner", "SkipButton", PhoneChooseButton.Name, "%PeekButton" })
                if (chooseScreen.GetNodeOrNull<Control>(path) is { } part && part.IsVisibleInTree())
                    avoid.Add(ToUiRect(part.GetGlobalRect().Grow(8f)));
        }
        if (ownerControl?.GetType().Name == "NInspectCardScreen" && ownerRect is { } inspected)
        {
            if (ownerControl.GetNodeOrNull<Control>("%Upgrade") is { } tickbox && tickbox.IsVisibleInTree())
            {
                Rect2 tickRect = OwnerRect(tickbox).Grow(8f);
                avoid.Add(ToUiRect(tickRect));
                inspected = inspected.Merge(tickRect);
            }
            avoid.Add(ToUiRect(inspected));
        }
        UiRect? placedText = null;
        if (_textField!.GetValue(set) is Control text && GodotObject.IsInstanceValid(text))
        {
            if (text is FlowContainer flow) MakeOneColumn(flow);
            placedText = FitColumnLandscape(text, toCanvas, safe, ownerUi, LandscapeLayoutMath.LandscapeTipScale, avoid);
            if (placedText is { } pt) avoid.Add(pt);
        }
        if (_cardField!.GetValue(set) is Control cards && GodotObject.IsInstanceValid(cards) && cards.GetChildCount() > 0)
            FitColumnLandscape(cards, toCanvas, safe, ownerUi, LandscapeLayoutMath.LandscapeTipScale, avoid);
    }

    private UiRect? FitColumnLandscape(
        Control column, Transform2D toCanvas, LandscapeSafeBounds safe, UiRect? owner, float scale, List<UiRect> avoid)
    {
        if (!column.Visible || column.Size.X < 2f || column.Size.Y < 2f || column.GetChildCount() == 0) return null;
        ulong id = column.GetInstanceId();
        if (!_columns.TryGetValue(id, out ColumnState? state))
        {
            state = new ColumnState { Original = column.Position, Written = column.Position };
            _columns[id] = state;
        }
        else if ((column.Position - state.Written).LengthSquared() > 0.25f)
        {
            state.Original = column.Position;
        }

        Vector2 origin = toCanvas * state.Original;
        var desktop = new UiRect(origin.X, origin.Y, column.Size.X, column.Size.Y);
        float maxW = Math.Max(80f, safe.Width - 2f * Margin);
        float maxH = Math.Max(80f, safe.Height - 2f * Margin);
        float s = Math.Min(scale, maxW / column.Size.X);
        s = Math.Min(s, Math.Max(0.55f, maxH / column.Size.Y));
        Vector2 size = column.Size * s;

        UiRect placed = LandscapeLayoutMath.PlaceHoverTip(desktop, owner, size.X, size.Y, safe, avoid, Margin, Gap);
        Vector2 local = toCanvas.AffineInverse() * new Vector2(placed.X, placed.Y);
        column.Scale = new Vector2(s, s);
        column.Position = local;
        state.Written = local;
        return placed;
    }

    private void FitSet(Control set, Rect2 canvas, float scale, List<UiRect> combatIntents)
    {
        var ownerControl = _ownerField?.GetValue(set) as Control;
        bool validOwner = ownerControl != null && GodotObject.IsInstanceValid(ownerControl) && ownerControl.IsInsideTree();
        Rect2? ownerRect = validOwner ? ExpandedOwnerRect(ownerControl!, canvas) : null;
        UiRect? ownerUi = ownerRect is { } or ? ToUiRect(or) : null;
        UiRect safe = SafePortraitRect(set, canvas);

        var avoid = new List<UiRect>(combatIntents.Count + 4);
        var preferredDocks = new List<UiRect>();
        float minScale = MinFitScale;

        Control? shopInventory = validOwner ? FindShopInventory(ownerControl!) : null;
        Control? rewardScreen = validOwner ? FindCardRewardScreen(ownerControl!) : null;
        Control? chooseCardScreen = validOwner && rewardScreen == null ? FindChooseCardScreen(ownerControl!) : null;

        if (shopInventory != null)
        {
            minScale = 0.80f;
            CollectPortraitShopConstraints(shopInventory, avoid, preferredDocks);
        }
        else if (rewardScreen != null)
        {
            minScale = 0.85f;
            CollectPortraitRewardConstraints(rewardScreen, ownerControl!, safe, avoid, preferredDocks);
        }
        else if (chooseCardScreen != null)
        {
            minScale = 0.85f;
            CollectPortraitChooseCardConstraints(chooseCardScreen, ownerControl!, safe, avoid, preferredDocks);
        }
        else if (combatIntents.Count > 0)
        {
            avoid.AddRange(combatIntents);
        }

        CollectPortraitMapLegendAvoid(avoid);

        Transform2D toCanvas = set.GetGlobalTransformWithCanvas();
        UiRect? placedText = null;
        if (_textField!.GetValue(set) is Control text && GodotObject.IsInstanceValid(text))
        {
            if (text is FlowContainer flow) MakeOneColumn(flow);
            placedText = FitColumnPortrait(text, toCanvas, safe, ownerUi, scale, minScale, avoid, preferredDocks);
        }
        if (_cardField!.GetValue(set) is Control cards && GodotObject.IsInstanceValid(cards) && cards.GetChildCount() > 0)
        {
            var cardAvoid = new List<UiRect>(avoid.Count + 2);
            cardAvoid.AddRange(avoid);
            if (placedText is { } pt) cardAvoid.Add(pt.Grow(6f));
            if (ownerControl?.GetType().Name == "NInspectCardScreen" && ownerRect is { } inspected)
            {
                if (ownerControl.GetNodeOrNull<Control>("%Upgrade") is { } tickbox && tickbox.IsVisibleInTree())
                    inspected = inspected.Merge(OwnerRect(tickbox));
                cardAvoid.Add(ToUiRect(inspected));
            }
            var cardDocks = preferredDocks.Count > 0 ? BuildSecondaryDocks(preferredDocks, placedText) : null;
            FitColumnPortrait(cards, toCanvas, safe, ownerUi, scale, minScale, cardAvoid, cardDocks);
        }
    }

    private static UiRect SafePortraitRect(Control set, Rect2 canvas)
    {
        if (set.GetWindow() is not { } window) return ToUiRect(canvas);
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = canvas.Intersection(window.GetFinalTransform().AffineInverse() * display);
        if (!safe.HasArea()) safe = canvas;
        float bottom = Math.Max(safe.Position.Y + 100f, safe.End.Y - 12f);
        return new UiRect(safe.Position.X, safe.Position.Y, safe.Size.X, bottom - safe.Position.Y);
    }

    private static Rect2 ExpandedOwnerRect(Control owner, Rect2 canvas)
    {
        Rect2 rect = ItemRect(owner, canvas);
        // Include a shop item's price row so tips never cover the cost under the item.
        if (owner.GetNodeOrNull<Control>("Cost") is { } cost && GodotObject.IsInstanceValid(cost) && cost.IsVisibleInTree())
            rect = rect.Merge(OwnerRect(cost));
        else if (owner.GetNodeOrNull<Control>("%CostLabel") is { } costLbl && GodotObject.IsInstanceValid(costLbl) && costLbl.IsVisibleInTree())
            rect = rect.Merge(OwnerRect(costLbl));
        // Include the selection outline around a selected reward card.
        if (owner.GetNodeOrNull<Control>(PhoneTouchStyle.OutlineName) is { } outline && GodotObject.IsInstanceValid(outline) && outline.IsVisibleInTree())
            rect = rect.Merge(OwnerRect(outline).Grow(6f));
        // Include the entire potion popup (Use/Discard buttons) when the owner is its %HoverTipBounds child.
        if (FindAncestorByName(owner, "NPotionPopup") is { } popup && popup.IsVisibleInTree())
            rect = rect.Merge(OwnerRect(popup));
        return rect;
    }

    private static Control? FindShopInventory(Control node)
    {
        for (Node? cur = node; cur != null; cur = cur.GetParent())
        {
            string? full = cur.GetType().FullName;
            if (cur is Control ctrl &&
                (full == PortraitBetweenLayout.MerchantInventoryTypeName || full == PortraitBetweenLayout.FakeMerchantInventoryTypeName))
                return ctrl;
        }
        return null;
    }

    private static Control? FindCardRewardScreen(Control node)
    {
        if (node.GetParent() is not Control row || row.Name != "CardRow") return null;
        if (row.GetParent()?.GetParent() is Control screen &&
            screen.GetType().FullName == PortraitBetweenLayout.CardRewardTypeName)
            return screen;
        return null;
    }

    private static Control? FindChooseCardScreen(Control node)
    {
        for (Node? cur = node; cur != null; cur = cur.GetParent())
        {
            if (cur is Control row && row.Name == "CardRow" &&
                row.GetParent() is Control screen &&
                screen.GetType().FullName == PortraitOverlayLayout.ChooseCardTypeName)
                return screen;
        }
        return null;
    }

    /// <summary>
    /// Tips that only name a keyboard shortcut, a browsing grid's cards (portrait), and the landscape card library's
    /// sidebar, whose "Toggle Common cards." tips repeat their labels: a drag that scrolls the sidebar starts as a press
    /// on one of them, and the stable build leaves that tip over the grid after the finger lifts.
    /// </summary>
    private static bool HiddenOnTouch(Control owner, bool portrait)
    {
        string name = owner.GetType().Name;
        return ShortcutButtonTypes.Contains(name) || (portrait && name == "NGridCardHolder" && IsBrowseGridHolder(owner)) ||
            (!portrait && InLandscapeSidebar(owner));
    }

    private static bool InLandscapeSidebar(Control owner)
    {
        for (Node? node = owner.GetParent(); node != null; node = node.GetParent())
            if (node.Name == LandscapeArchiveLayout.SidebarScrollName) return true;
        return false;
    }

    private static bool IsBrowseGridHolder(Control holder) =>
        FindAncestorByName(holder, "NDeckViewScreen") != null ||
        FindAncestorByName(holder, "NCardPileScreen") != null ||
        FindAncestorByName(holder, "NSimpleCardsViewScreen") != null;

    private static Control? FindAncestorByName(Control node, string typeName)
    {
        for (Node? cur = node; cur != null; cur = cur.GetParent())
            if (cur is Control ctrl && ctrl.GetType().Name == typeName)
                return ctrl;
        return null;
    }

    private static void CollectPortraitShopConstraints(Control inventory, List<UiRect> avoid, List<UiRect> preferredDocks)
    {
        if (inventory.GetNodeOrNull<Control>("PhoneShopCardDetail") is { } detail && detail.IsVisibleInTree())
            avoid.Add(ToUiRect(detail.GetGlobalRect().Grow(8f)));
        else if (PhoneChoiceConfirm.ShopDockSpace() is { } dock)
            preferredDocks.Add(dock);
        if (inventory.GetNodeOrNull<Control>("%BackButton") is { } back && GodotObject.IsInstanceValid(back) && back.IsVisibleInTree())
            avoid.Add(ToUiRect(back.GetGlobalRect()).Grow(8f));
        if (PhoneChoiceConfirm.ShopBuyButton() is { } buy)
            avoid.Add(ToUiRect(buy.GetGlobalRect()).Grow(8f));
    }

    private static readonly string[] RewardBottomPaths = ["UI/RewardAlternatives"];
    private static readonly string[] ChooseCardBottomPaths = ["SkipButton", PhoneChooseButton.Name, "%PeekButton"];

    private static void CollectPortraitRewardConstraints(
        Control screen,
        Control owner,
        UiRect safe,
        List<UiRect> avoid,
        List<UiRect> preferredDocks) =>
        CollectPortraitCardChoiceConstraints(screen, owner, "UI/Banner", RewardBottomPaths, "UI/CardRow", safe, avoid, preferredDocks);

    private static void CollectPortraitChooseCardConstraints(
        Control screen,
        Control owner,
        UiRect safe,
        List<UiRect> avoid,
        List<UiRect> preferredDocks) =>
        CollectPortraitCardChoiceConstraints(screen, owner, "Banner", ChooseCardBottomPaths, "CardRow", safe, avoid, preferredDocks);

    private static void CollectPortraitCardChoiceConstraints(
        Control screen,
        Control owner,
        string bannerPath,
        string[] bottomPaths,
        string cardRowPath,
        UiRect safe,
        List<UiRect> avoid,
        List<UiRect> preferredDocks)
    {
        if (screen.GetNodeOrNull<Control>(bannerPath) is { } banner &&
            GodotObject.IsInstanceValid(banner) && banner.IsVisibleInTree())
        {
            UiRect bannerRect = ToUiRect(OwnerRect(banner)).Grow(8f);
            avoid.Add(bannerRect);
            if (bannerRect.Y > safe.Y)
                avoid.Add(new UiRect(safe.X, safe.Y, safe.Width, bannerRect.Y - safe.Y));
        }

        float altsTop = safe.Bottom - Margin;
        foreach (string bottomPath in bottomPaths)
        {
            if (screen.GetNodeOrNull<Control>(bottomPath) is { } part &&
                GodotObject.IsInstanceValid(part) && part.IsVisibleInTree())
            {
                UiRect partRect = ToUiRect(OwnerRect(part)).Grow(8f);
                avoid.Add(partRect);
                altsTop = Math.Min(altsTop, partRect.Y);
            }
        }

        if (screen.GetNodeOrNull<Control>(cardRowPath) is not { } row || !GodotObject.IsInstanceValid(row))
            return;

        var cardRects = new List<UiRect>();
        foreach (Node child in row.GetChildren())
        {
            if (child is not Control holder || !GodotObject.IsInstanceValid(holder) || holder.IsQueuedForDeletion() || !holder.IsVisibleInTree())
                continue;
            Rect2 hr = OwnerRect(holder);
            if (holder.GetNodeOrNull<Control>(PhoneTouchStyle.OutlineName) is { } outline && GodotObject.IsInstanceValid(outline) && outline.IsVisibleInTree())
                hr = hr.Merge(OwnerRect(outline).Grow(6f));
            UiRect ui = ToUiRect(hr).Grow(6f);
            cardRects.Add(ui);
            if (!ReferenceEquals(holder, owner) && !holder.IsAncestorOf(owner))
                avoid.Add(ui);
        }

        if (cardRects.Count == 0) return;

        float cardsBottom = 0f;
        foreach (UiRect cr in cardRects)
            cardsBottom = Math.Max(cardsBottom, cr.Bottom);

        // First choice: the full-width band between the cards and Skip/Choose/Peek, where a tip covers nothing.
        float bandTop = cardsBottom + 8f;
        float bandBottom = altsTop - 8f;
        if (bandBottom > bandTop + 80f)
            preferredDocks.Add(new UiRect(safe.X + Margin, bandTop, safe.Width - 2f * Margin, bandBottom - bandTop));

        // Next: the spaces beside the centred bottom card in a 2 + 1 layout.
        if (cardRects.Count == 3)
        {
            cardRects.Sort((a, b) => a.CenterY.CompareTo(b.CenterY));
            float row0Bottom = Math.Max(cardRects[0].Bottom, cardRects[1].Bottom) + 8f;
            UiRect bottomCard = cardRects[2];
            if (bandBottom > row0Bottom + 120f)
            {
                float leftW = bottomCard.X - 8f - (safe.X + Margin);
                if (leftW >= 220f)
                    preferredDocks.Add(new UiRect(safe.X + Margin, row0Bottom, leftW, bandBottom - row0Bottom));
                float rightX = bottomCard.Right + 8f;
                float rightW = safe.Right - Margin - rightX;
                if (rightW >= 220f)
                    preferredDocks.Add(new UiRect(rightX, row0Bottom, rightW, bandBottom - row0Bottom));
            }
        }
    }

    private void CollectPortraitMapLegendAvoid(List<UiRect> avoid)
    {
        if (_mapScreenInstance?.GetValue(null) is not Control map || !GodotObject.IsInstanceValid(map) || !map.IsVisibleInTree())
            return;
        if (PortraitBetweenLayout.LegendPill(map) is { } pill && GodotObject.IsInstanceValid(pill) && pill.IsVisibleInTree())
            avoid.Add(ToUiRect(pill.GetGlobalRect()).Grow(8f));
        if (map.GetNodeOrNull<Control>("%MapLegend") is { } legend && GodotObject.IsInstanceValid(legend) && legend.IsVisibleInTree())
            avoid.Add(ToUiRect(legend.GetGlobalRect()).Grow(8f));
    }

    private static List<UiRect> BuildSecondaryDocks(List<UiRect> primaryDocks, UiRect? placedText)
    {
        if (placedText is not { } pt) return primaryDocks;
        var result = new List<UiRect>(primaryDocks.Count * 2);
        foreach (UiRect dock in primaryDocks)
        {
            if (!dock.Intersects(pt))
            {
                result.Add(dock);
                continue;
            }
            if (pt.X - 8f - dock.X >= 180f)
                result.Add(new UiRect(dock.X, dock.Y, pt.X - 8f - dock.X, dock.Height));
            if (dock.Right - (pt.Right + 8f) >= 180f)
                result.Add(new UiRect(pt.Right + 8f, dock.Y, dock.Right - (pt.Right + 8f), dock.Height));
        }
        return result;
    }

    private UiRect? FitColumnPortrait(
        Control column,
        Transform2D toCanvas,
        UiRect safe,
        UiRect? owner,
        float maxScale,
        float minScale,
        List<UiRect> avoid,
        List<UiRect>? preferredDocks)
    {
        if (!column.Visible || column.Size.X < 2f || column.Size.Y < 2f || column.GetChildCount() == 0) return null;
        ulong id = column.GetInstanceId();
        if (!_columns.TryGetValue(id, out ColumnState? state))
        {
            state = new ColumnState { Original = column.Position, Written = column.Position };
            _columns[id] = state;
        }
        else if ((column.Position - state.Written).LengthSquared() > 0.25f)
        {
            // The game placed this column again (a new alignment): that is the new starting point.
            state.Original = column.Position;
        }

        Vector2 origin = toCanvas * state.Original;
        var desktop = new UiRect(origin.X, origin.Y, column.Size.X, column.Size.Y);
        PlacedTip placed = PhoneActionPlacement.PlaceTipAvoiding(
            desktop,
            owner,
            column.Size.X,
            column.Size.Y,
            maxScale,
            minScale,
            safe,
            avoid,
            preferredDocks,
            Margin,
            Gap);

        Vector2 local = toCanvas.AffineInverse() * new Vector2(placed.Rect.X, placed.Rect.Y);
        column.Scale = new Vector2(placed.Scale, placed.Scale);
        column.Position = local;
        state.Written = local;
        return placed.Rect;
    }

    private static UiRect ToUiRect(Rect2 r) => new(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);

    /// <summary>
    /// Sizes the game's text tip column to one column holding every tip. The game sets its height from tips measured before their
    /// text wrapped, so the flow container moves the last tips into a second column, past the size this pass fits on the screen.
    /// <para>The column is as wide as its widest tip, with a unit to spare in height because the summed tip heights can
    /// fall a hair under the flow's need (358.9998 for 359) and wrap the last tip. It fills left to right: a tip set left
    /// of its item fills right to left, which in a column wider than its tips draws them past its right edge.</para>
    /// </summary>
    private static void MakeOneColumn(FlowContainer flow)
    {
        float height = 0f, width = 0f;
        int count = 0;
        foreach (Node child in flow.GetChildren())
        {
            if (child is not Control tip || !tip.Visible) continue;
            Vector2 size = new(Math.Max(tip.Size.X, tip.GetCombinedMinimumSize().X), Math.Max(tip.Size.Y, tip.GetCombinedMinimumSize().Y));
            height += size.Y;
            width = Math.Max(width, size.X);
            count++;
        }
        if (count == 0) return;
        height += flow.GetThemeConstant("v_separation") * (count - 1) + 1f;
        if (flow.ReverseFill) flow.ReverseFill = false;
        if (Math.Abs(flow.Size.Y - height) > 0.5f || Math.Abs(flow.Size.X - width) > 0.5f)
            flow.Size = new Vector2(width, height);
    }

    /// <summary>
    /// The item a tip set describes. A screen-sized owner (the card and relic inspect screens own their tips) stands for the
    /// card or popup it shows, so a tip pushed over it moves above or below that, not over it.
    /// </summary>
    private static Rect2 ItemRect(Control owner, Rect2 canvas)
    {
        Rect2 rect = OwnerRect(owner);
        if (rect.Size.X * rect.Size.Y < canvas.Size.X * canvas.Size.Y * 0.5f) return rect;
        foreach (string name in new[] { "_card", "_popup" })
        {
            for (Type? t = owner.GetType(); t != null && t != typeof(Control); t = t.BaseType)
            {
                FieldInfo? field = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (field?.GetValue(owner) is not Control item || !GodotObject.IsInstanceValid(item) || !item.IsVisibleInTree()) continue;
                if (item.Size.X >= 2f && item.Size.Y >= 2f) return OwnerRect(item);
                // A card node has no size: it is drawn centred on its origin, 300 x 422 at its scale.
                Transform2D xform = item.GetGlobalTransformWithCanvas();
                Vector2 half = new Vector2(150f, 211f) * xform.Scale;
                return new Rect2(xform.Origin - half, half * 2f);
            }
        }
        return rect;
    }

    private static Rect2 OwnerRect(Control owner)
    {
        Control target = owner;
        if (owner.Size.X < 2f || owner.Size.Y < 2f)
            target = owner.GetNodeOrNull<Control>("%Hitbox") ?? owner.GetNodeOrNull<Control>("Hitbox") ?? owner;
        Transform2D xform = target.GetGlobalTransformWithCanvas();
        Vector2 size = target.Size;
        Vector2[] corners = [xform * Vector2.Zero, xform * new Vector2(size.X, 0f), xform * size, xform * new Vector2(0f, size.Y)];
        float minX = Math.Min(Math.Min(corners[0].X, corners[1].X), Math.Min(corners[2].X, corners[3].X));
        float maxX = Math.Max(Math.Max(corners[0].X, corners[1].X), Math.Max(corners[2].X, corners[3].X));
        float minY = Math.Min(Math.Min(corners[0].Y, corners[1].Y), Math.Min(corners[2].Y, corners[3].Y));
        float maxY = Math.Max(Math.Max(corners[0].Y, corners[1].Y), Math.Max(corners[2].Y, corners[3].Y));
        return new Rect2(minX, minY, maxX - minX, maxY - minY);
    }

    private void Prune()
    {
        var dead = new List<ulong>();
        foreach (ulong id in _columns.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _columns.Remove(id);
    }
}
