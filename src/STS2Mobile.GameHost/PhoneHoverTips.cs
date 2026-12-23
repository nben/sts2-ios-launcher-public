using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Keeps hover tips inside the safe area and clear of the controls and combat information beneath them.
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
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _combatFonts = new();
    private readonly List<Rect2> _coveredEndTurn = new();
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
        LandscapeSafeArea.RestoreRichFontSizes(_combatFonts);
        foreach ((ulong id, ColumnState state) in _columns)
        {
            if (GodotObject.InstanceFromId(id) is not Control column || !GodotObject.IsInstanceValid(column)) continue;
            // A column the game has placed again since the last pass is already the game's.
            if ((column.Position - state.Written).LengthSquared() <= 0.25f) column.Position = state.Original;
            column.Scale = Vector2.One;
        }
        _columns.Clear();
        _coveredEndTurn.Clear();
    }

    // Moving the emulated mouse on touch down can dismiss the tip before the button gets the press.
    public bool CoversEndTurn(Vector2 point)
    {
        foreach (Rect2 overlap in _coveredEndTurn)
            if (overlap.HasPoint(point)) return true;
        return false;
    }

    // End Turn slides after tip placement. Use the bounds the player sees when the frame is drawn.
    public void CaptureEndTurnOverlap()
    {
        _coveredEndTurn.Clear();
        if (_failed || !_resolved || TipsContainer() is not { } container || container.GetChildCount() == 0 ||
            ActiveCombatRoom() is not { } room) return;
        Rect2 button = EndTurnBounds(CombatUi(room));
        if (!button.HasArea()) return;
        foreach (Node child in container.GetChildren())
        {
            if (child is not Control set || set.GetType().FullName != TipSetTypeName || !set.IsVisibleInTree()) continue;
            Record(_textField!.GetValue(set) as Control);
            Record(_cardField!.GetValue(set) as Control);
        }

        void Record(Control? column)
        {
            if (column == null || !GodotObject.IsInstanceValid(column) || !column.IsVisibleInTree()) return;
            foreach (Node child in column.GetChildren())
            {
                if (child is not Control { Visible: true } tip) continue;
                Rect2 overlap = button.Intersection(OwnerRect(tip));
                if (overlap.HasArea()) _coveredEndTurn.Add(overlap);
            }
        }
    }

    /// <summary>Called each frame in both orientations.</summary>
    public void OnProcessFrame(SceneTree tree)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(tree.Root)) return;
        try
        {
            Node? container = TipsContainer();
            if (container == null || container.GetChildCount() == 0)
            {
                if (_combatFonts.Count != 0) LandscapeSafeArea.RestoreRichFontSizes(_combatFonts);
                if (_columns.Count > 0 && ++_frame % 120 == 0) _columns.Clear();
                return;
            }
            bool portrait = SafeAreaCanvas.IsPortrait;
            Rect2 canvas = tree.Root.GetVisibleRect();
            LandscapeSafeBounds landscapeSafe = portrait ? default : LandscapeSafeArea.Measure(tree.Root);
            List<UiRect> combatAvoid = CollectCombatAvoidRects(canvas, out UiRect? handGap);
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
                    if (_ownerField?.GetValue(set) is Control anchor && GodotObject.IsInstanceValid(anchor) &&
                        anchor.IsInsideTree() && FitRunInfo(set, anchor, canvas, landscapeSafe, portrait, combatAvoid))
                        continue;
                    if (portrait) FitSet(set, canvas, PortraitTipScale, combatAvoid, handGap);
                    else FitSetLandscape(set, canvas, landscapeSafe, combatAvoid);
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

    private Control? ActiveCombatRoom()
    {
        object? stack = _overlayStackInstance?.GetValue(null);
        if (stack != null && Convert.ToInt32(_overlayScreenCount?.GetValue(stack) ?? 0) > 0)
            return null;
        if (_mapScreenInstance?.GetValue(null) is Control map && GodotObject.IsInstanceValid(map) && map.IsVisibleInTree())
            return null;
        return _combatRoomInstance?.GetValue(null) is Control room && GodotObject.IsInstanceValid(room) && room.IsVisibleInTree()
            ? room : null;
    }

    private static Control? CombatUi(Control room) =>
        room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");

    private static Rect2 EndTurnBounds(Control? ui)
    {
        Control? endTurn = ui?.GetNodeOrNull<Control>("%EndTurnButton") ?? ui?.GetNodeOrNull<Control>("EndTurnButton");
        if (endTurn == null || !endTurn.IsVisibleInTree()) return default;
        Rect2 button = OwnerRect(endTurn);
        return PhoneHitArea.Of(endTurn) is { } pad ? button.Merge(OwnerRect(pad)) : button;
    }

    private List<UiRect> CollectCombatAvoidRects(Rect2 canvas, out UiRect? handGap)
    {
        handGap = null;
        var avoid = new List<UiRect>();
        if (ActiveCombatRoom() is not { } room) return avoid;
        Control? ui = CombatUi(room);
        Rect2 button = EndTurnBounds(ui);
        if (button.HasArea()) avoid.Add(ToUiRect(button.Grow(Gap)));
        Control? scene = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
        Control? enemies = scene?.GetNodeOrNull<Control>("%EnemyContainer") ?? scene?.GetNodeOrNull<Control>("EnemyContainer");
        Control? allies = scene?.GetNodeOrNull<Control>("%AllyContainer") ?? scene?.GetNodeOrNull<Control>("AllyContainer");
        Control? energy = ui?.GetNodeOrNull<Control>("%EnergyCounterContainer") ?? ui?.GetNodeOrNull<Control>("EnergyCounterContainer");
        Control? hand = ui?.GetNodeOrNull<Control>("%Hand") ?? ui?.GetNodeOrNull<Control>("Hand");
        float handTop = float.PositiveInfinity;
        float handBottom = 0f;
        float energyRight = 0f;
        Control? raised = PhoneTouchCards.RaisedHolder;
        if ((hand?.GetNodeOrNull<Control>("%CardHolderContainer") ?? hand?.GetNodeOrNull<Control>("CardHolderContainer")) is { } held)
        {
            foreach (Node child in held.GetChildren())
                if (child is Control card && card.GetType().Name == "NHandCardHolder")
                {
                    Rect2 hit = Protect(card.GetNodeOrNull<Control>("%Hitbox") ?? card);
                    if (!hit.HasArea() || card == raised) continue;
                    handTop = Math.Min(handTop, hit.Position.Y);
                    handBottom = Math.Max(handBottom, hit.End.Y);
                }
        }
        var stackNodes = new Stack<Node>();
        if (enemies != null) stackNodes.Push(enemies);
        if (allies != null) stackNodes.Push(allies);
        if (energy != null) stackNodes.Push(energy);
        while (stackNodes.Count > 0)
        {
            Node n = stackNodes.Pop();
            if (n is CanvasItem item && !item.IsVisibleInTree()) continue;
            if (n is Control c)
            {
                switch (c.GetType().Name)
                {
                    case "NHealthBar":
                        Protect(c.GetNodeOrNull<Control>("%HpBarContainer") ?? c);
                        Protect(c.GetNodeOrNull<Control>("BlockContainer"));
                        Protect(c.GetNodeOrNull<Control>("PortraitOrderBadge"));
                        continue;
                    case "NOrb":
                        Protect(c.GetNodeOrNull<Control>("Bounds") ?? c);
                        Protect(c.GetNodeOrNull<Control>("LabelContainer"));
                        continue;
                    case "NIntent":
                    case "NPower":
                        Protect(c);
                        Protect(c.GetNodeOrNull<Control>("Value"));
                        continue;
                    case "NEnergyCounter":
                        energyRight = Math.Max(energyRight, Protect(c).End.X);
                        break;
                    case "NStarCounter":
                        energyRight = Math.Max(energyRight, Protect(c).End.X);
                        Protect(c.GetNodeOrNull<Control>("%CountLabel"));
                        continue;
                }
            }
            foreach (Node child in n.GetChildren()) stackNodes.Push(child);
        }
        if (!float.IsFinite(handTop) && raised != null) handTop = button.End.Y + Gap;
        if (button.HasArea() && float.IsFinite(handTop))
        {
            float left = Math.Max(energyRight, PortraitBands.MinTarget) + Gap;
            float width = button.Position.X - left - Gap;
            if (handTop > button.Position.Y)
                handGap = new UiRect(left, button.Position.Y - Gap, width, handTop - button.Position.Y);
            else if (SafeAreaCanvas.IsPortrait && PortraitCombatMath.UseBottomRow(canvas.Size.Y))
            {
                Control? piles = ui?.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui?.GetNodeOrNull<Control>("CombatPileContainer");
                Protect(piles?.GetNodeOrNull<Control>("%ExhaustPile") ?? piles?.GetNodeOrNull<Control>("ExhaustPile"));
                handGap = new UiRect(left, handBottom + Gap, width, canvas.End.Y - handBottom - Gap);
            }
        }
        return avoid;

        Rect2 Protect(Control? part)
        {
            if (part == null || !part.IsVisibleInTree()) return default;
            Rect2 rect = OwnerRect(part);
            if (rect.HasArea()) avoid.Add(ToUiRect(rect.Grow(Gap)));
            return rect;
        }
    }

    private bool FitRunInfo(Control set, Control owner, Rect2 canvas, LandscapeSafeBounds landscape, bool portrait, List<UiRect> avoid)
    {
        if (!BlitzMapLayout.TryGetBounds(owner, out Rect2 occupied))
        {
            if (owner.GetParent() is not Control strip || strip.Name != "Modifiers" ||
                FindAncestorByName(strip, "NTopBar") == null) return false;
            occupied = OwnerRect(owner);
            foreach (Node child in strip.GetChildren())
                if (child is Control { Visible: true } icon) occupied = occupied.Merge(OwnerRect(icon));
        }

        if (_textField!.GetValue(set) is not FlowContainer text || !text.Visible || text.GetChildCount() == 0) return false;
        FitKeywordFlow(text);
        UiRect safe = portrait ? SafePortraitRect(set, canvas) : new UiRect(landscape.Left, landscape.Top, landscape.Width, landscape.Height);
        float relics = portrait
            ? PortraitLayout.ComputeCapHeight(set.GetWindow()) + PortraitBands.RunContentTopForRelics(PortraitLayout.ActiveRelicBandHeight(set.GetWindow()))
            : LandscapeLayoutMath.RelicBandBottom;
        float top = Math.Max(occupied.End.Y, relics);
        if (safe.Bottom <= top + 2f * Margin) return false;
        safe = new UiRect(safe.X, top, safe.Width, safe.Bottom - top);
        float scale = portrait ? PortraitTipScale : LandscapeLayoutMath.ScaleForPhone(1f, PortraitTipScale, landscape.PhoneScaleFactor);
        Transform2D toCanvas = set.GetGlobalTransformWithCanvas();
        UiRect item = ToUiRect(OwnerRect(owner));
        var docks = TopDocks(safe, text.Size * scale, item.CenterX, avoid);
        UiRect? placed = FitColumnPortrait(text, toCanvas, safe, item, scale, MinFitScale, avoid, docks);
        if (_cardField!.GetValue(set) is Control cards && cards.Visible && cards.GetChildCount() > 0)
        {
            var blocked = new List<UiRect>(avoid);
            if (placed is { } rect) blocked.Add(rect.Grow(Gap));
            FitColumnPortrait(cards, toCanvas, safe, item, scale, MinFitScale, blocked, null);
        }
        return true;
    }

    private static List<UiRect> TopDocks(UiRect area, Vector2 size, float center, List<UiRect> avoid)
    {
        UiRect band = new(area.X, area.Y + Margin, area.Width, size.Y);
        var docks = new List<UiRect> { band };
        void Add(float x)
        {
            if (x >= band.X + Margin && x + size.X <= band.Right - Margin)
                docks.Add(new UiRect(x, band.Y, size.X, size.Y));
        }
        Add(band.X + Margin);
        Add(band.Right - Margin - size.X);
        foreach (UiRect obstacle in avoid)
        {
            if (obstacle.Y >= band.Bottom || obstacle.Bottom <= band.Y) continue;
            // Reapplying the column scale can round a touching edge into the obstacle.
            Add(obstacle.X - size.X - 1f);
            Add(obstacle.Right + 1f);
        }
        if (docks.Count > 2)
            docks.Sort(1, docks.Count - 1, Comparer<UiRect>.Create((a, b) =>
                Math.Abs(a.CenterX - center).CompareTo(Math.Abs(b.CenterX - center))));
        return docks;
    }

    private static bool IsCombatOwner(Control owner) =>
        owner.GetType().Name == "NStarCounter" || FindAncestorByName(owner, "NCreature") != null || FindAncestorByName(owner, "NOrb") != null;

    private static Control? OpenEpoch(Control owner) =>
        owner.GetType().Name == "NEpochSlot" &&
        FindAncestorByName(owner, "NTimelineScreen")?.GetNodeOrNull<Control>("EpochInspectScreen") is { } detail &&
        detail.IsVisibleInTree() ? detail : null;

    private void FitSetLandscape(Control set, Rect2 canvas, LandscapeSafeBounds safe, List<UiRect> combatAvoid)
    {
        var ownerControl = _ownerField?.GetValue(set) as Control;
        if (IsLandscapeRewardOwner(ownerControl)) return;

        Rect2? ownerRect = ownerControl != null && GodotObject.IsInstanceValid(ownerControl) && ownerControl.IsInsideTree()
            ? ExpandedOwnerRect(ownerControl, canvas)
            : null;
        UiRect? ownerUi = ownerRect is { } or ? new UiRect(or.Position.X, or.Position.Y, or.Size.X, or.Size.Y) : null;
        Transform2D toCanvas = set.GetGlobalTransformWithCanvas();

        float tipScale = safe.IsDesktopSized
            ? 1.0f
            : LandscapeLayoutMath.ScaleForPhone(1.0f, LandscapeLayoutMath.LandscapeTipScale, safe.PhoneScaleFactor);

        var avoid = new List<UiRect>(combatAvoid.Count + 6);
        avoid.AddRange(combatAvoid);
        if (!safe.IsDesktopSized && _mapScreenInstance?.GetValue(null) is Control map &&
            GodotObject.IsInstanceValid(map) && map.IsVisibleInTree())
        {
            if (map.GetNodeOrNull<Button>("LandscapeLegendPill") is { } pill && pill.IsVisibleInTree())
                avoid.Add(ToUiRect(OwnerRect(pill).Grow(Gap)));
            if (map.GetNodeOrNull<Control>("%MapLegend") is { } legend && legend.IsVisibleInTree())
            {
                Rect2 panel = OwnerRect(legend).Grow(Gap);
                avoid.Add(ToUiRect(panel));
                if (ownerControl != null && GodotObject.IsInstanceValid(ownerControl) &&
                    (ownerControl == legend || legend.IsAncestorOf(ownerControl)) && panel.Position.X > safe.Left + 240f)
                    safe = safe with { Right = Math.Min(safe.Right, panel.Position.X) };
            }
        }
        Control? shopDockInventory = null;
        Control? shopBuy = null;
        bool hasShopCardDetail = false;
        if (ownerControl != null && GodotObject.IsInstanceValid(ownerControl) &&
            FindShopInventory(ownerControl) is { } inventory)
        {
            if (ShowCardDetails(set, ownerControl)) return;
            if (safe.IsDesktopSized && ownerControl == PhoneChoiceConfirm.SelectedSlot() &&
                PhoneChoiceConfirm.ShopDockSpace() is { } dock && FitDockedTips(set, dock, tipScale)) return;
            shopDockInventory = inventory;
            if (inventory.GetNodeOrNull<Control>("PhoneShopCardDetail") is { } detail && detail.IsVisibleInTree())
            {
                hasShopCardDetail = true;
                avoid.Add(ToUiRect(detail.GetGlobalRect().Grow(8f)));
            }
            if (PhoneChoiceConfirm.ShopBuyButton() is { } buy && buy.IsVisibleInTree())
            {
                shopBuy = buy;
                avoid.Add(ToUiRect(buy.GetGlobalRect().Grow(8f)));
            }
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
            if (text is FlowContainer flow) FitKeywordFlow(flow);
            if (ownerRect != null && OpenEpoch(ownerControl!) is { } epoch &&
                epoch.GetNodeOrNull<Control>("NextChapterButton") is { } next &&
                epoch.GetNodeOrNull<Control>("Mask") is { } image)
            {
                Rect2 art = OwnerRect(image);
                float left = OwnerRect(next).End.X + Gap;
                float width = safe.Right - Margin - left;
                float readable = safe.ReadableFontUnits / 22f;
                // The game flips the column when its unscaled width reaches the right edge.
                if (safe.IsDesktopSized && epoch.GetNodeOrNull<Control>("PrevChapterButton") is { } previous)
                {
                    left = safe.Left + Margin;
                    width = OwnerRect(previous).Position.X - Gap - left;
                }
                if (width >= text.Size.X * Math.Min(1f, readable) && art.Size.Y >= text.Size.Y)
                    placedText = DockColumn(text, toCanvas, left, art.Position.Y, width, art.Size.Y, Math.Max(1f, readable));
            }
            else if (shopDockInventory != null && !safe.IsDesktopSized && !hasShopCardDetail && shopBuy != null)
            {
                float colW = Math.Max(180f, LandscapeLayoutMath.ShopDetailColumnWidth(safe) - 36f);
                float colTop = Math.Max(safe.Top + 12f, LandscapeLayoutMath.RelicBandBottom + 12f);
                float colBottom = shopBuy.GetGlobalRect().Position.Y - 12f;
                if (colBottom - colTop >= 120f && text.Size.X >= 2f && text.Size.Y >= 2f)
                {
                    float shopScale = Math.Max(tipScale, safe.ReadableFontUnits / 22f);
                    placedText = DockColumn(text, toCanvas, safe.Left + 16f, colTop, colW, colBottom - colTop, shopScale);
                }
            }
            if (placedText == null)
            {
                bool combat = !safe.IsDesktopSized && ownerUi != null && combatAvoid.Count > 0 && IsCombatOwner(ownerControl!);
                if (combat) safe = safe with { Top = Math.Max(safe.Top, LandscapeLayoutMath.RelicBandBottom) };
                placedText = FitColumnLandscape(text, toCanvas, safe, ownerUi, tipScale, avoid, combat);
            }
            if (placedText is { } pt) avoid.Add(pt);
        }
        if (_cardField!.GetValue(set) is Control cards && GodotObject.IsInstanceValid(cards) && cards.GetChildCount() > 0)
            FitColumnLandscape(cards, toCanvas, safe, ownerUi, tipScale, avoid);
    }

    private UiRect? DockColumn(
        Control column, Transform2D toCanvas, float colLeft, float colTop, float maxWidth, float maxHeight, float scale)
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

        float s = Math.Min(scale, Math.Min(maxWidth / column.Size.X, maxHeight / column.Size.Y));
        Vector2 size = column.Size * s;
        float x = colLeft;
        float y = Math.Max(colTop, colTop + maxHeight - size.Y);
        var placed = new UiRect(x, y, size.X, size.Y);
        Vector2 local = toCanvas.AffineInverse() * new Vector2(placed.X, placed.Y);
        column.Scale = new Vector2(s, s);
        column.Position = local;
        state.Written = local;
        return placed;
    }

    private UiRect? FitColumnLandscape(
        Control column, Transform2D toCanvas, LandscapeSafeBounds safe, UiRect? owner, float scale, List<UiRect> avoid, bool combatText = false)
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
        if (combatText && owner is { } anchor && safe.ReadableFontUnits > 22f * s)
        {
            var area = new UiRect(safe.Left, safe.Top, safe.Width, safe.Height);
            float readable = safe.ReadableFontUnits / 22f;
            avoid.Add(anchor.Grow(Gap));
            var docks = TopDocks(area, column.Size * readable, anchor.CenterX, avoid);
            PlacedTip larger = PhoneActionPlacement.PlaceTipAvoiding(desktop, owner, column.Size.X, column.Size.Y,
                readable, s, area, avoid, docks, Margin, Gap);
            if (larger.Scale > s && larger.Rect.Bottom <= safe.Bottom && !avoid.Exists(larger.Rect.Intersects))
            {
                placed = larger.Rect;
                s = larger.Scale;
            }
        }
        Vector2 local = toCanvas.AffineInverse() * new Vector2(placed.X, placed.Y);
        column.Scale = new Vector2(s, s);
        column.Position = local;
        state.Written = local;
        return placed;
    }

    private bool ShowCardDetails(Control set, Control owner)
    {
        if (PhoneChoiceConfirm.ShopDetailFor(owner) is not { } detail) return false;
        Control? keywords = _textField!.GetValue(set) as Control;
        if (keywords is FlowContainer column) FitKeywordFlow(column);
        return detail.ShowTips(set, keywords, _cardField!.GetValue(set) as Control);
    }

    private void FitSet(Control set, Rect2 canvas, float scale, List<UiRect> combatAvoid, UiRect? handGap)
    {
        var ownerControl = _ownerField?.GetValue(set) as Control;
        bool validOwner = ownerControl != null && GodotObject.IsInstanceValid(ownerControl) && ownerControl.IsInsideTree();
        Rect2? ownerRect = validOwner ? ExpandedOwnerRect(ownerControl!, canvas) : null;
        UiRect? ownerUi = ownerRect is { } or ? ToUiRect(or) : null;
        bool creatureTip = combatAvoid.Count > 0 && validOwner && IsCombatOwner(ownerControl!);
        float points = creatureTip ? (float)SafeAreaCanvas.ShortEdgePoints() : 0f;
        bool compactCombat = creatureTip && PortraitCombatMath.UseBottomRow(canvas.Size.Y);
        bool compactPhone = compactCombat && points < LandscapeLayoutMath.DesktopShortEdgePoints;
        if (!compactPhone && _combatFonts.Count != 0) LandscapeSafeArea.RestoreRichFontSizes(_combatFonts);
        UiRect safe = SafePortraitRect(set, canvas, bottomPadding: compactCombat ? 0f : 12f);

        var avoid = new List<UiRect>(combatAvoid.Count + 4);
        var preferredDocks = new List<UiRect>();
        float minScale = MinFitScale;

        Control? shopInventory = validOwner ? FindShopInventory(ownerControl!) : null;
        Control? rewardScreen = validOwner ? FindCardRewardScreen(ownerControl!) : null;
        Control? chooseCardScreen = validOwner && rewardScreen == null ? FindChooseCardScreen(ownerControl!) : null;

        if (validOwner && PhoneTouchScroll.UsingTouch && FindAncestorByName(ownerControl!, "NCardGrid") is { } grid &&
            PortraitBetweenLayout.IsSelectionGrid(grid) && FitDockedTips(set, PortraitBetweenLayout.GridTipSpace(grid, canvas.Size), PortraitTipScale))
            return;

        if (validOwner && OpenEpoch(ownerControl!)?.GetNodeOrNull<Control>("StoryNav") is { } nav &&
            nav.IsVisibleInTree())
        {
            float bottom = OwnerRect(nav).Position.Y - Gap;
            preferredDocks.Add(new UiRect(safe.X, safe.Y, safe.Width, bottom - safe.Y));
            ownerUi = null;
        }
        else if (shopInventory != null)
        {
            if (ShowCardDetails(set, ownerControl!)) return;
            if (ownerControl!.GetType().Name == "NBlitzMerchantSlot") scale = Math.Max(scale, 32f / 22f);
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
        else if (combatAvoid.Count > 0)
        {
            avoid.AddRange(combatAvoid);
            if (creatureTip || PhoneTouchCards.RaisedHolder != null)
            {
                Window window = set.GetWindow();
                float barBottom = PortraitLayout.ComputeCapHeight(window) + PortraitLayout.VisibleRunHeight(window);
                if (compactPhone && PortraitLayout.Current?.VisibleRelicInventory is { } relics &&
                    PortraitLayout.ActiveRelicBandHeight(window) <= PortraitBands.MinTarget)
                {
                    barBottom = PortraitLayout.ComputeCapHeight(window) + PortraitBands.TopBarHeight;
                    foreach (Node item in relics.GetChildren())
                        if (item is Control { Visible: true } holder)
                            avoid.Add(ToUiRect(OwnerRect(PhoneHitArea.Of(holder) ?? holder).Grow(Gap)));
                }
                if (barBottom > safe.Y && barBottom < safe.Bottom)
                    safe = new UiRect(safe.X, barBottom, safe.Width, safe.Bottom - barBottom);
                if (ownerUi is { } anchor && creatureTip)
                {
                    if (compactCombat && !compactPhone)
                        minScale = LandscapeLayoutMath.MinReadableFontPoints * canvas.Size.X / (22f * points);
                    scale = Math.Max(scale, 32f / 22f);
                    float top = anchor.Y - anchor.Height * 0.5f;
                    float right = anchor.Right + Gap;
                    preferredDocks.Add(new UiRect(safe.X, top, anchor.X - Gap - safe.X, anchor.Height));
                    preferredDocks.Add(new UiRect(right, top, safe.Right - right, anchor.Height));
                }
                if (handGap is { } gap)
                {
                    preferredDocks.Add(gap);
                    float middleTop = safe.Y;
                    float fullWidthTop = gap.Y;
                    foreach (UiRect part in combatAvoid)
                    {
                        if (part.Y >= gap.Bottom - 0.5f) continue;
                        if (part.X < gap.Right && part.Right > gap.X) middleTop = Math.Max(middleTop, part.Bottom);
                        fullWidthTop = Math.Max(fullWidthTop, part.Bottom);
                    }
                    if (middleTop < gap.Y)
                        preferredDocks.Add(new UiRect(gap.X, middleTop, gap.Width, gap.Bottom - middleTop));
                    if (fullWidthTop < gap.Bottom)
                        preferredDocks.Add(new UiRect(safe.X, fullWidthTop, safe.Width, gap.Bottom - fullWidthTop));
                }
            }
        }

        CollectPortraitMapLegendAvoid(avoid);

        Transform2D toCanvas = set.GetGlobalTransformWithCanvas();
        UiRect? placedText = null;
        if (_textField!.GetValue(set) is Control text && GodotObject.IsInstanceValid(text))
        {
            if (text is FlowContainer flow) FitKeywordFlow(flow);
            if (compactCombat && ownerUi is { } owner)
            {
                if (compactPhone)
                {
                    if (PhoneActionPlacement.FindCombatTipSpace(safe.Grow(-5f), owner, avoid,
                        text.Size.X, text.Size.Y, minScale, scale) is { } space)
                    {
                        preferredDocks.Add(space);
                        FitCombatText(text, space.Width / text.Size.X * points / canvas.Size.X);
                    }
                }
                else preferredDocks.AddRange(TopDocks(safe, text.Size * Math.Max(minScale, 1f), owner.CenterX, avoid));
            }
            placedText = FitColumnPortrait(text, toCanvas, safe, ownerUi, scale, minScale, avoid, preferredDocks,
                margin: compactCombat ? 4f : Margin);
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

    private void FitCombatText(Control column, float pointsPerUnit)
    {
        if (pointsPerUnit <= 0f || 22f * pointsPerUnit >= LandscapeLayoutMath.MinReadableFontPoints) return;
        // Longer descriptions wrap and force the entire panel to shrink at larger sizes.
        int font = Math.Min(25, (int)MathF.Ceiling(LandscapeLayoutMath.MinReadableFontPoints / pointsPerUnit));
        foreach (Node tip in column.GetChildren())
            if (tip.FindChild("Description", recursive: true, owned: false) is RichTextLabel body &&
                !_combatFonts.ContainsKey(body.GetInstanceId()) && body.GetThemeFontSize("normal_font_size") < font)
                LandscapeSafeArea.SetRichFontSize(body, font, _combatFonts);
    }

    private bool FitDockedTips(Control set, UiRect dock, float maxScale)
    {
        if (dock.Height <= 0f) return false;
        var text = _textField!.GetValue(set) as FlowContainer;
        var cards = _cardField!.GetValue(set) as Control;
        if (text?.GetChildCount() == 0 || text is { Visible: false }) text = null;
        if (cards?.GetChildCount() == 0 || cards is { Visible: false }) cards = null;
        if (text == null && cards == null) return false;
        if (text != null)
            FitKeywordFlow(text, cards == null && text.GetChildCount() >= (SafeAreaCanvas.IsPortrait ? 3 : 2));
        float width = (text?.Size.X ?? 0f) + (cards?.Size.X ?? 0f);
        float height = Math.Max(text?.Size.Y ?? 0f, cards?.Size.Y ?? 0f);
        if (width < 2f || height < 2f) return false;
        float gap = text != null && cards != null ? Gap : 0f;
        float scale = Math.Min(maxScale, Math.Min((dock.Width - gap) / width, dock.Height / height));
        float left = dock.CenterX - (width * scale + gap) / 2f;
        Transform2D toCanvas = set.GetGlobalTransformWithCanvas();
        if (text != null)
        {
            DockColumn(text, toCanvas, left, dock.Y, dock.Width, text.Size.Y * scale, scale);
            left += text.Size.X * scale + gap;
        }
        if (cards != null) DockColumn(cards, toCanvas, left, dock.Y, dock.Width, cards.Size.Y * scale, scale);
        return true;
    }

    private static UiRect SafePortraitRect(Control set, Rect2 canvas, float bottomPadding = 12f)
    {
        if (set.GetWindow() is not { } window) return ToUiRect(canvas);
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = canvas.Intersection(window.GetFinalTransform().AffineInverse() * display);
        if (!safe.HasArea()) safe = canvas;
        float bottom = Math.Max(safe.Position.Y + 100f, safe.End.Y - bottomPadding);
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
    /// Tips that only name a keyboard or mouse shortcut (top-bar buttons, map drawing tools), a browsing grid's cards
    /// (portrait), and the landscape card library's sidebar, whose "Toggle Common cards." tips repeat their labels: a
    /// drag that scrolls the sidebar starts as a press on one of them, and leaves that tip over the grid after release.
    /// </summary>
    private static bool HiddenOnTouch(Control owner, bool portrait)
    {
        string name = owner.GetType().Name;
        if (portrait && name == "NGridCardHolder" && FindAncestorByName(owner, "NCardGrid") is { } grid &&
            PortraitBetweenLayout.IsSelectionGrid(grid) && !grid.GetGlobalRect().HasPoint(OwnerRect(owner).GetCenter()))
            return true;
        return ShortcutButtonTypes.Contains(name) || owner.GetParent()?.Name == "DrawingTools" ||
            (portrait && name == "NGridCardHolder" && IsBrowseGridHolder(owner)) ||
            (!portrait && InLandscapeSidebar(owner));
    }

    private static bool InLandscapeSidebar(Control owner)
    {
        for (Node? node = owner.GetParent(); node != null; node = node.GetParent())
            if (node.Name == "LandscapeSidebarScroll") return true;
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
        UiRect? backRect = inventory.GetNodeOrNull<Control>("%BackButton") is { } back && back.IsVisibleInTree()
            ? ToUiRect(back.GetGlobalRect()).Grow(Gap) : null;
        if (backRect is { } button) avoid.Add(button);
        if (inventory.GetNodeOrNull<Control>("PhoneShopCardDetail") is { } detail && detail.IsVisibleInTree())
            avoid.Add(ToUiRect(detail.GetGlobalRect().Grow(8f)));
        else if (PhoneChoiceConfirm.ShopDockSpace() is { } dock)
        {
            if (inventory.GetNodeOrNull<Control>("%BlitzSelectionText") is { } counter && counter.IsVisibleInTree())
            {
                UiRect count = ToUiRect(OwnerRect(counter)).Grow(Gap);
                avoid.Add(count);
                float top = count.Bottom;
                float height = Math.Min(300f, dock.Y - top - Gap);
                if (height > 100f)
                {
                    dock = new UiRect(count.X, top, count.Width, height);
                    if (backRect is { } edge && edge.Intersects(dock))
                        dock = new UiRect(edge.Right, top, dock.Right - edge.Right, height);
                }
            }
            preferredDocks.Add(dock);
        }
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

        float cardsTop = float.PositiveInfinity, cardsBottom = 0f;
        foreach (UiRect cr in cardRects)
        {
            cardsTop = Math.Min(cardsTop, cr.Y);
            cardsBottom = Math.Max(cardsBottom, cr.Bottom);
        }

        // First choice: the full-width band between the cards and Skip/Choose/Peek, where a tip covers nothing.
        float bandTop = cardsBottom + 8f;
        float bandBottom = altsTop - 8f;
        if (bandBottom > bandTop + 80f)
            preferredDocks.Add(new UiRect(safe.X + Margin, bandTop, safe.Width - 2f * Margin, bandBottom - bandTop));

        if (cardRects.Count == 4)
        {
            cardRects.Sort((a, b) => a.CenterX.CompareTo(b.CenterX));
            float left = Math.Max(cardRects[0].Right, cardRects[1].Right) + 8f;
            float right = Math.Min(cardRects[2].X, cardRects[3].X) - 8f;
            if (right > left) preferredDocks.Add(new UiRect(left, cardsTop, right - left, bandBottom - cardsTop));
        }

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
            if (dock.Height > dock.Width)
            {
                if (dock.Bottom - pt.Bottom > 8f)
                    result.Add(new UiRect(dock.X, pt.Bottom + 8f, dock.Width, dock.Bottom - pt.Bottom - 8f));
                if (pt.Y - dock.Y > 8f)
                    result.Add(new UiRect(dock.X, dock.Y, dock.Width, pt.Y - dock.Y - 8f));
            }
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
        List<UiRect>? preferredDocks,
        float margin = Margin)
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
            margin,
            Gap);

        Vector2 local = toCanvas.AffineInverse() * new Vector2(placed.Rect.X, placed.Rect.Y);
        column.Scale = new Vector2(placed.Scale, placed.Scale);
        column.Position = local;
        state.Written = local;
        return placed.Rect;
    }

    private static UiRect ToUiRect(Rect2 r) => new(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);

    // The game measures before text wraps. Reserve a whole extra unit so rounding cannot push the final tip offscreen.
    internal static void FitKeywordFlow(FlowContainer flow, bool split = false)
    {
        float height = 0f, width = 0f;
        float tallest = 0f;
        int count = 0;
        foreach (Node child in flow.GetChildren())
        {
            if (child is not Control tip || !tip.Visible) continue;
            Vector2 size = new(Math.Max(tip.Size.X, tip.GetCombinedMinimumSize().X), Math.Max(tip.Size.Y, tip.GetCombinedMinimumSize().Y));
            height += size.Y;
            tallest = Math.Max(tallest, size.Y);
            width = Math.Max(width, size.X);
            count++;
        }
        if (count == 0) return;
        if (split)
        {
            count = (count + 1) / 2;
            height = tallest * count;
            width = 2f * width + flow.GetThemeConstant("h_separation") + 1f;
        }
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
