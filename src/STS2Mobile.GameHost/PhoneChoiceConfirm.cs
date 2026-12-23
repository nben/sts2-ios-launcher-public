using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Touch selection and confirmation for the merchant and the game's card and relic choices.
/// The card reward screen has its own pass (<see cref="PhoneCardRewardChoice"/>); this one covers the rest:
/// <list type="bullet">
/// <item>Choose a card, relic choices and the treasure chest's relics: a press selects (outlined), a press on another moves the
/// selection, a press on bare screen lets it go, and a Choose button (the card reward's own, beside Skip or under the relics)
/// takes it. The game takes these on the release of a press, so the press here also clears the game's record of it and the
/// release does nothing.</item>
/// <item>The simple and combat pile card grids: when the game would close as soon as enough cards are picked, it waits for its own
/// confirm button instead, and a tap on another card when the selection is full moves it. Bundles and the deck's select, upgrade,
/// transform and enchant screens already preview the pick with a confirm button.</item>
/// <item>The shop (cards, relics, potions, card removal): a tap selects an item (outlined, with its tip), a second tap on the same
/// item buys it, and a tap anywhere else lets it go.</item>
/// </list>
/// Rewards list rows, event options and map nodes stay one tap. Selecting happens on the press: under touch a card holder
/// does not get its release. Cards are matched by holder, never by their place in a row (the game moves a
/// hovered card to the end). The game's types are reached by name, as the host compiles against a stub that names only what
/// it must.
/// </summary>
internal sealed class PhoneChoiceConfirm
{
    private const string Cs = "MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.";
    private const string ChooseCardTypeName = Cs + "NChooseACardSelectionScreen";
    private const string ChooseRelicTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NChooseARelicSelection";
    private const string TreasureTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection";
    private const string SimpleGridTypeName = Cs + "NSimpleCardSelectScreen";
    private const string CombatPileGridTypeName = Cs + "NCombatPileCardSelectScreen";
    private const string MerchantSlotTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantSlot";
    private const string MerchantInventoryTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantInventory";
    public const string ShopBuyButtonName = "PhoneShopBuyButton";
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const float HomeBarMargin = 20f;
    internal const float ButtonGap = 64f;


    private enum Kind { ChooseCard, ChooseRelic, Treasure, Grid }

    private sealed class ScreenState
    {
        public Kind Kind;
        public ulong Selected;
        public Control? Choose;
        public bool Placed;
        public Vector2 Home;
        public bool Taken;
        public ulong LoweredFor;
        public float LoweredX;
        public float LoweredY;
        public Control? TreasureProceed;
        public bool MovedSkip;
        public bool PressSeen;
    }

    private readonly Dictionary<ulong, ScreenState> _screens = new();
    private readonly Dictionary<ulong, Callable> _wired = new();
    private readonly HashSet<ulong> _wiredSlots = new();
    private readonly Type? _cardHolderType;
    private readonly Type? _clickableType;
    private readonly Type? _merchantSlotType;
    private readonly FieldInfo? _currentPressedAction;
    private readonly FieldInfo? _isPressed;
    private readonly FieldInfo? _isHovered;
    private readonly FieldInfo? _isClickable;
    private readonly FieldInfo? _chooseCardOpenedTicks;
    private readonly FieldInfo? _ignoreMouseRelease;
    private readonly PropertyInfo? _slotEntry;
    private readonly MethodInfo? _slotOnSelected;
    private bool _failed;

    // The shop: the selected slot, its Buy button, and whether a press this frame landed on a slot or Buy button.
    private ulong _selectedSlot;
    private Button? _shopBuyButton;
    private ShopCardDetail? _shopCardDetail;
    private UiRect? _shopDockSpace;
    private ulong _shopBuySlotId;
    private bool _shopBuyAffordable;
    private string _shopBuyLabel = "";
    private int _shopBuyFontSize;
    private bool _pressSeen;
    private bool _slotPressed;

    internal static PhoneChoiceConfirm? Instance { get; private set; }

    internal event Action<ulong>? TouchPressed;

    /// <summary>Whether choices wait for a confirm (false once the game's choice screens no longer match, or after an error).</summary>
    internal static bool Active => Instance is { _failed: false };

    public PhoneChoiceConfirm()
    {
        Instance = this;
        Assembly sts2 = typeof(NGame).Assembly;
        _cardHolderType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder");
        _clickableType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl");
        _merchantSlotType = sts2.GetType(MerchantSlotTypeName);
        _currentPressedAction = _cardHolderType?.GetField("_currentPressedAction", InstAll);
        _isHovered = _cardHolderType?.GetField("_isHovered", InstAll);
        _isClickable = _cardHolderType?.GetField("_isClickable", InstAll);
        _chooseCardOpenedTicks = sts2.GetType(ChooseCardTypeName)?.GetField("_openedTicks", InstAll);
        _isPressed = _clickableType?.GetField("_isPressed", InstAll);
        _ignoreMouseRelease = _merchantSlotType?.GetField("_ignoreMouseRelease", InstAll);
        _slotEntry = _merchantSlotType?.GetProperty("Entry", InstAll);
        _slotOnSelected = _merchantSlotType?.GetMethod("OnSelected", InstAll, Type.EmptyTypes);
        if (_currentPressedAction == null || _isPressed == null || _ignoreMouseRelease == null ||
            !PhoneChooseButton.Available)
        {
            _failed = true;
            GD.PrintErr("Phone choice confirm: the game's choice screens changed; one tap takes a card, relic or shop item as in the game.");
        }
    }

    public static string? SelectedName(Control screen) =>
        Instance?._screens.TryGetValue(screen.GetInstanceId(), out ScreenState? s) == true && GodotObject.InstanceFromId(s.Selected) is Node n && GodotObject.IsInstanceValid(n) ? n.Name : null;

    /// <summary>The choice controls and merchant slots registered for touch.</summary>
    public static string TrackedForProof() =>
        Instance == null ? "none" : $"{Instance._screens.Count + Instance._wired.Count}+{Instance._wiredSlots.Count}slots";

    /// <summary>The selected shop slot, or null (for the proof runs).</summary>
    public static Control? SelectedSlot() => Instance != null && GodotObject.InstanceFromId(Instance._selectedSlot) is Control c && GodotObject.IsInstanceValid(c) ? c : null;

    /// <summary>The shop's Buy button when visible, or null (for the proof runs).</summary>
    public static Button? ShopBuyButton() =>
        Instance?._shopBuyButton is { } btn && GodotObject.IsInstanceValid(btn) && btn.IsVisibleInTree() ? btn : null;

    public static UiRect? ShopDockSpace() => ShopBuyButton() != null ? Instance?._shopDockSpace : null;

    internal static ShopCardDetail? ShopDetailFor(Control slot) =>
        slot == SelectedSlot() && ShopBuyButton() != null ? Instance?._shopCardDetail : null;

    public void OnNodeAdded(Node node)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait) return;
        string? name = node.GetType().FullName;
        Kind? kind = name switch
        {
            ChooseCardTypeName => Kind.ChooseCard,
            ChooseRelicTypeName => Kind.ChooseRelic,
            TreasureTypeName => Kind.Treasure,
            SimpleGridTypeName or CombatPileGridTypeName => Kind.Grid,
            _ => null,
        };
        try
        {
            if (kind is { } k)
            {
                ulong id = node.GetInstanceId();
                if (_screens.ContainsKey(id)) return;
                var state = new ScreenState { Kind = k };
                if (k == Kind.Treasure)
                {
                    for (Node? parent = node.GetParent(); parent != null; parent = parent.GetParent())
                        if (parent.GetType().Name == "NTreasureRoom")
                        {
                            state.TreasureProceed = parent.GetNodeOrNull<Control>("%ProceedButton");
                            break;
                        }
                }
                _screens[id] = state;
                node.TreeExiting += () =>
                {
                    ClearSelection(state);
                    if (node is Control exitingScreen && state.Kind != Kind.Grid)
                    {
                        foreach (Control item in Items(exitingScreen, state.Kind))
                            PhoneTouchStyle.RemoveOutline(item);
                    }
                    _screens.Remove(id);
                };
                if (k == Kind.Grid) RequireConfirm(node);
                else if (k != Kind.Treasure && node is Control screen) PrepareSkip(screen, state);
            }
            else if (_merchantSlotType != null && _merchantSlotType.IsInstanceOfType(node))
            {
                if (node.IsNodeReady()) WireSlot((Control)node);
                else node.Connect(Node.SignalName.Ready, Callable.From(() => WireSlot((Control)node)), (uint)GodotObject.ConnectFlags.OneShot);
            }
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    /// <summary>Every press, before the game's controls see it: a shop press that lands on no slot or Buy button lets the selection go.</summary>
    public void OnWindowInput(InputEvent input)
    {
        if (!SafeAreaCanvas.IsPortrait) return;
        Vector2? windowPos = input switch
        {
            InputEventScreenTouch { Pressed: true } touch => touch.Position,
            InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse => mouse.Position,
            _ => null,
        };
        if (windowPos is not { } pos) return;
        _pressSeen = true;
        foreach (ScreenState state in _screens.Values) state.PressSeen = true;
        if (_shopBuyButton is { } buy && GodotObject.IsInstanceValid(buy) && buy.IsVisibleInTree() &&
            buy.GetWindow() is { } window)
        {
            Vector2 canvasPos = window.GetFinalTransform().AffineInverse() * pos;
            if (buy.GetGlobalRect().HasPoint(canvasPos) ||
                _shopCardDetail?.Panel is { } detail && GodotObject.IsInstanceValid(detail) && detail.GetGlobalRect().HasPoint(canvasPos))
                _slotPressed = true;
        }
    }

    /// <summary>Leaves landscape alone: drops outlines, Choose buttons and the shop Buy bar, and restores moved buttons.</summary>
    public void Suspend()
    {
        ClearSlot();
        _pressSeen = _slotPressed = false;
        if (_failed) return;
        foreach ((ulong id, ScreenState state) in _screens)
        {
            ClearSelection(state);
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) && state.Kind != Kind.Grid)
                foreach (Control item in Items(screen, state.Kind))
                    PhoneTouchStyle.RemoveOutline(item);
            if (state.Choose is { } choose && GodotObject.IsInstanceValid(choose)) choose.QueueFree();
            state.Choose = null;
            state.Placed = false;
            state.PressSeen = false;
            if (state.MovedSkip && state.TreasureProceed is { } proceed && GodotObject.IsInstanceValid(proceed) &&
                proceed.GetType().GetProperty("IsSkip")?.GetValue(proceed) is false)
            {
                PortraitBetweenLayout.RestoreProceedButtonLandscape(proceed);
                state.MovedSkip = false;
            }
        }
    }

    public void OnProcessFrame()
    {
        if (_failed || !SafeAreaCanvas.IsPortrait) return;
        try
        {
            if (_pressSeen && !_slotPressed) ClearSlot();
            _pressSeen = _slotPressed = false;
            if (_selectedSlot != 0)
            {
                if (GodotObject.InstanceFromId(_selectedSlot) is Control slot && GodotObject.IsInstanceValid(slot) &&
                    slot.IsVisibleInTree() && IsSlotStocked(slot))
                {
                    UpdateShopBuyButton(slot);
                }
                else
                {
                    ClearSlot();
                }
            }
            if (_screens.Count == 0) return;
            List<ulong>? dead = null;
            foreach ((ulong id, ScreenState state) in _screens)
            {
                if (GodotObject.InstanceFromId(id) is not Control screen || !GodotObject.IsInstanceValid(screen))
                {
                    (dead ??= new List<ulong>()).Add(id);
                    continue;
                }
                if (!screen.IsInsideTree()) continue;
                if (state.Kind == Kind.Grid) WireGrid(screen);
                else StepRow(screen, state);
            }
            if (dead != null) foreach (ulong id in dead) _screens.Remove(id);
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private void Fail(Exception error)
    {
        _failed = true;
        GD.PrintErr("Phone choice confirm: turned off after an error: ", error);
    }

    private void StepRow(Control screen, ScreenState state)
    {
        bool pressed = state.PressSeen;
        state.PressSeen = false;
        if (state.MovedSkip && state.TreasureProceed is { } proceed && GodotObject.IsInstanceValid(proceed) &&
            proceed.GetType().GetProperty("IsSkip")?.GetValue(proceed) is false)
        {
            // In portrait the between layout slides the new Proceed from here to its place.
            if (!SafeAreaCanvas.IsPortrait) PortraitBetweenLayout.RestoreProceedButtonLandscape(proceed);
            state.MovedSkip = false;
        }
        List<Control> items = Items(screen, state.Kind);
        ulong screenId = screen.GetInstanceId();
        foreach (Control item in items)
        {
            Control press = PressTarget(item, state.Kind);
            ulong pressId = press.GetInstanceId();
            if (_wired.ContainsKey(pressId)) continue;
            ulong itemId = item.GetInstanceId();
            Callable onPressed = Callable.From((InputEvent e) => OnItemPressed(screenId, itemId, e));
            if (press.Connect("MousePressed", onPressed) != Error.Ok) continue;
            _wired[pressId] = onPressed;
            press.Connect(Node.SignalName.TreeExiting, Callable.From(() => UnwireItem(pressId, itemId)), (uint)GodotObject.ConnectFlags.OneShot);
        }
        bool ready = state.Kind != Kind.ChooseCard || IsChooseCardReady(screen);
        if (state.Selected != 0 && (!ready || !items.Any(i => i.GetInstanceId() == state.Selected && IsItemSelectable(state.Kind, i))))
            ClearSelection(state);
        // The chest's relics stand in the treasure room, which is the screen around them.
        Control scope = state.Kind == Kind.Treasure && screen.GetParent() is Control room ? room : screen;
        if (pressed && state.Selected != 0 && !state.Taken && PhoneCardRewardChoice.PressedBareScreen(scope, items))
            ClearSelection(state);
        if (state.Kind == Kind.ChooseCard && state.Selected == 0 && PhoneTouchScroll.UsingTouch)
            ClearStaleCardHover(items);
        ulong allowedOutline = !state.Taken && ready ? state.Selected : 0;
        foreach (Control item in items)
        {
            if (item.GetInstanceId() != allowedOutline)
                PhoneTouchStyle.RemoveOutline(item);
        }
        if (state.Taken) return;
        EnsureChoose(screen, state);
        PlaceChoose(screen, state, items);
        RefreshChoose(state);
    }

    private void UnwireItem(ulong pressId, ulong itemId)
    {
        PhoneTouchStyle.RemoveOutline(GodotObject.InstanceFromId(itemId) as Node, exiting: true);
        if (!_wired.Remove(pressId, out Callable onPressed)) return;
        if (GodotObject.InstanceFromId(pressId) is Control press && GodotObject.IsInstanceValid(press) &&
            press.IsConnected("MousePressed", onPressed))
            press.Disconnect("MousePressed", onPressed);
    }

    private bool IsChooseCardReady(Control screen)
    {
        if (_chooseCardOpenedTicks == null) return true;
        if (_chooseCardOpenedTicks.GetValue(screen) is not ulong openedTicks || openedTicks == 0UL) return false;
        ulong now = Time.GetTicksMsec();
        return now >= openedTicks && now - openedTicks > 350UL;
    }

    private bool IsItemSelectable(Kind kind, Control item) =>
        kind != Kind.ChooseCard || _isClickable == null || _isClickable.GetValue(item) is not false;

    private void ClearStaleCardHover(List<Control> items)
    {
        if (_isHovered == null) return;
        foreach (Control holder in items)
        {
            if (holder.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) continue;
            if (_isHovered.GetValue(holder) is true)
                hitbox.EmitSignal("Unfocused", hitbox);
        }
    }

    private static List<Control> Items(Control screen, Kind kind)
    {
        IEnumerable<Control> found = kind switch
        {
            Kind.ChooseCard => screen.GetNodeOrNull<Control>("CardRow")?.GetChildren().OfType<Control>() ?? [],
            Kind.ChooseRelic => screen.GetNodeOrNull<Control>("RelicRow")?.GetChildren().OfType<Control>() ?? [],
            Kind.Treasure => (screen.GetType().GetField("_holdersInUse", InstAll)?.GetValue(screen) as IEnumerable)?.OfType<Control>() ?? [],
            _ => [],
        };
        return found.Where(c => GodotObject.IsInstanceValid(c) && !c.IsQueuedForDeletion() && c.IsInsideTree()).ToList();
    }

    private static Control PressTarget(Control item, Kind kind) =>
        kind == Kind.ChooseCard ? item.GetNodeOrNull<Control>("%Hitbox") ?? item : item;

    private void OnItemPressed(ulong screenId, ulong itemId, InputEvent e)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } ||
            e.Device != InputEvent.DeviceIdEmulation) return;
        if (!_screens.TryGetValue(screenId, out ScreenState? state) || state.Taken) return;
        if (GodotObject.InstanceFromId(screenId) is not Control screen || !GodotObject.IsInstanceValid(screen)) return;
        if (GodotObject.InstanceFromId(itemId) is not Control item || !GodotObject.IsInstanceValid(item)) return;
        try
        {
            // The game takes the item on the release of this press: forget the press so the release does nothing.
            if (state.Kind == Kind.ChooseCard)
            {
                _currentPressedAction!.SetValue(item, null);
                if (!IsChooseCardReady(screen) || !IsItemSelectable(state.Kind, item)) return;
                TouchPressed?.Invoke(itemId);
            }
            else _isPressed!.SetValue(item, false);
            if (state.Kind == Kind.ChooseCard) HoverOnly(item);
            if (state.Selected == itemId) return;
            ClearSelection(state);
            foreach (Control other in Items(screen, state.Kind))
                PhoneTouchStyle.RemoveOutline(other);
            state.Selected = itemId;
            PhoneTouchStyle.SetOutline(item, state.Kind == Kind.ChooseCard ? PhoneTouchStyle.MakeCardOutline() : PhoneTouchStyle.MakeRectOutline(item.Size, 6f, 4f));
            PhoneHaptics.Selection();
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    /// <summary>The pressed card hovered (the game's enlarged look and tips), every other card in the row not.</summary>
    private void HoverOnly(Control pressed)
    {
        if (_isHovered == null || pressed.GetParent() is not Node row) return;
        foreach (Node child in row.GetChildren())
        {
            if (child is not Control holder || holder.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) continue;
            bool hovered = _isHovered.GetValue(holder) is true;
            bool isPressed = holder == pressed;
            if (isPressed && !hovered) hitbox.EmitSignal("Focused", hitbox);
            else if (!isPressed && hovered) hitbox.EmitSignal("Unfocused", hitbox);
        }
    }

    private void OnChoosePressed(ulong screenId)
    {
        if (!SafeAreaCanvas.IsPortrait || !_screens.TryGetValue(screenId, out ScreenState? state) || state.Taken) return;
        if (GodotObject.InstanceFromId(screenId) is not Control screen || !GodotObject.IsInstanceValid(screen)) return;
        if (state.Kind == Kind.ChooseCard && !IsChooseCardReady(screen)) return;
        if (GodotObject.InstanceFromId(state.Selected) is not Control item || !GodotObject.IsInstanceValid(item)) return;
        string method = state.Kind == Kind.Treasure ? "PickRelic" : "SelectHolder";
        MethodInfo? take = screen.GetType().GetMethods(InstAll).FirstOrDefault(m => m.Name == method && m.GetParameters().Length == 1 &&
            m.GetParameters()[0].ParameterType.IsInstanceOfType(item));
        if (take == null)
        {
            GD.PrintErr($"Phone choice confirm: {screen.GetType().Name}.{method} not found.");
            return;
        }
        PhoneHaptics.PrimaryTap();
        state.Taken = true;
        ClearSelection(state);
        if (state.Choose is { } choose && GodotObject.IsInstanceValid(choose))
        {
            PhoneChooseButton.SetEnabled(choose, false);
            choose.Visible = false;
        }
        take.Invoke(screen, [item]);
    }

    private void ClearSelection(ScreenState state)
    {
        PhoneTouchStyle.RemoveOutline(GodotObject.InstanceFromId(state.Selected) as Node);
        state.Selected = 0;
    }

    private void EnsureChoose(Control screen, ScreenState state)
    {
        if (state.Choose != null && GodotObject.IsInstanceValid(state.Choose)) return;
        ulong screenId = screen.GetInstanceId();
        if (PhoneChooseButton.Add(screen, () => OnChoosePressed(screenId), visible: false) is not { } choose) return;
        state.Choose = choose;
        // The peek button hides the screen's controls to show the fight; Choose goes with them.
        if (screen.GetType().GetField("_peekButton", InstAll)?.GetValue(screen) is Control peek)
            peek.GetType().GetMethod("AddTargets", InstAll)?.Invoke(peek, [new[] { choose }]);
        GD.Print($"Phone choice confirm: Choose button added to {screen.GetType().Name}.");
    }

    /// <summary>The on-screen rects of the hover tips the game shows now (every tip set lives in NGame.HoverTipsContainer).</summary>
    internal static IEnumerable<Rect2> VisibleTipRects(ulong ownerId = 0)
    {
        PropertyInfo? containerProp = typeof(NGame).GetProperty("HoverTipsContainer", InstAll);
        PropertyInfo? instanceProp = typeof(NGame).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (instanceProp?.GetValue(null) is not Node game || !GodotObject.IsInstanceValid(game)) yield break;
        if (containerProp?.GetValue(game) is not Node container || !GodotObject.IsInstanceValid(container)) yield break;
        foreach (Node set in container.GetChildren())
        {
            if (set is not Control setControl || !setControl.IsVisibleInTree()) continue;
            if (ownerId != 0 && (set.Get("_owner").AsGodotObject() is not Control owner || owner.GetInstanceId() != ownerId))
                continue;
            foreach (Node part in set.GetChildren())
            {
                if (part is Control c && c.IsVisibleInTree() && c.Size.X > 1f && c.Size.Y > 1f && c.GetChildCount() != 0)
                    yield return c.GetGlobalRect();
            }
        }
    }

    /// <summary>
    /// Where the game put Skip is the middle of the row: remembered before anything here moves it. In portrait a screen that
    /// is only now opening also gets Skip in its portrait place and size at once: Skip slides in to wherever it
    /// stands when the game readies it.
    /// </summary>
    private static void PrepareSkip(Control screen, ScreenState state)
    {
        if (screen.GetNodeOrNull<Control>("SkipButton") is not { } skip) return;
        state.Home = new Vector2((skip.OffsetLeft + skip.OffsetRight) / 2f, (skip.OffsetTop + skip.OffsetBottom) / 2f);
        if (screen.IsNodeReady()) return;
        (Vector2 Centre, float Width)? row = PortraitOverlayLayout.ChoiceButtonRow(screen);
        Vector2 size = PortraitOverlayLayout.GrowChoiceButtonNow(skip) ?? ButtonSize(skip);
        if (row is not { } r) return;
        CentreAt(skip, new Vector2(r.Centre.X - (size.X + ButtonGap) / 2f, r.Centre.Y), size);
    }

    /// <summary>
    /// The size a Choose or Skip button is meant to have: its minimum size, which is the game's 276 x 73 in landscape and the
    /// 44 point one <see cref="PortraitOverlayLayout"/> gives it in portrait.
    /// </summary>
    private static Vector2 ButtonSize(Control button) =>
        button.CustomMinimumSize is { X: > 1f, Y: > 1f } minimum ? minimum : new Vector2(276f, 73f);

    /// <summary>A button of this size with its middle here, measured from its anchor point (the middle of the screen).</summary>
    private static void CentreAt(Control button, Vector2 centre, Vector2 size)
    {
        float left = centre.X - size.X / 2f, top = centre.Y - size.Y / 2f;
        if (Math.Abs(button.OffsetLeft - left) < 0.25f && Math.Abs(button.OffsetTop - top) < 0.25f &&
            Math.Abs(button.OffsetRight - (left + size.X)) < 0.25f && Math.Abs(button.OffsetBottom - (top + size.Y)) < 0.25f)
            return;
        button.OffsetLeft = left;
        button.OffsetTop = top;
        button.OffsetRight = left + size.X;
        button.OffsetBottom = top + size.Y;
    }

    /// <summary>
    /// Choose sits beside Skip, the pair centred on the row: where the game put Skip, or in portrait the row the screen's portrait
    /// layout gives (<see cref="PortraitOverlayLayout.ChoiceButtonRow"/>). With no Skip, Choose takes the middle. The places are
    /// worked out again every frame from the buttons' sizes, so they follow a switch between portrait and landscape. On the
    /// treasure chest Choose sits under the relics.
    /// </summary>
    private void PlaceChoose(Control screen, ScreenState state, List<Control> items)
    {
        if (state.Choose is not { } choose || !GodotObject.IsInstanceValid(choose)) return;
        Vector2 size = ButtonSize(choose);
        if (state.Kind == Kind.Treasure)
        {
            List<Control> shown = items.Where(i => GodotObject.IsInstanceValid(i) && i.IsVisibleInTree()).ToList();
            if (shown.Count == 0)
            {
                choose.Visible = false;
                return;
            }
            Rect2 rect = shown.Select(i => i.GetGlobalRect()).Aggregate((a, b) => a.Merge(b));
            float scale = choose.GetGlobalTransform().Scale.X;
            Control? skipButton = state.TreasureProceed;
            bool hasSkip = skipButton != null && GodotObject.IsInstanceValid(skipButton) && skipButton.GetType().GetProperty("IsSkip")?.GetValue(skipButton) is true;
            Vector2 proceedSize = hasSkip ? skipButton!.GetGlobalRect().Size : Vector2.Zero;
            float skipWidth = hasSkip ? proceedSize.X + (ButtonGap + 24f) * scale : 0;
            Vector2 chooseSize = size * scale;
            Vector2 rowSize = new(skipWidth + chooseSize.X, Math.Max(proceedSize.Y, chooseSize.Y));
            Rect2 safe = SafeCanvas(choose);
            float left = Math.Clamp(rect.GetCenter().X - rowSize.X / 2f, safe.Position.X, Math.Max(safe.Position.X, safe.End.X - rowSize.X));
            Rect2 row = new(new Vector2(left, rect.End.Y + 30f * scale), rowSize);
            // Place Skip + Choose below the relics/tips when room allows; otherwise place them beside
            // the relic/tips column so the buttons never hide behind the treasure banner.
            var tips = VisibleTipRects().OrderBy(r => r.Position.Y).ToList();
            foreach (Rect2 tip in tips)
            {
                if (row.Intersects(tip)) row.Position = new Vector2(left, tip.End.Y + 14f * scale);
            }
            if (row.End.Y > safe.End.Y)
            {
                Rect2 obstacle = tips.Aggregate(rect, (a, b) => a.Merge(b));
                float rightX = obstacle.End.X + 24f * scale;
                float leftX = obstacle.Position.X - rowSize.X - 24f * scale;
                float midY = Math.Clamp(rect.GetCenter().Y - rowSize.Y * 0.5f, safe.Position.Y + 80f * scale, Math.Max(safe.Position.Y, safe.End.Y - rowSize.Y));
                if (rightX + rowSize.X <= safe.End.X)
                {
                    row.Position = new Vector2(rightX, midY);
                }
                else if (leftX >= safe.Position.X)
                {
                    row.Position = new Vector2(leftX, midY);
                }
                else
                {
                    row.Position = new Vector2(left, safe.End.Y - rowSize.Y);
                    if (tips.Any(t => t.Intersects(row)) || rect.Intersects(row))
                    {
                        float top = Math.Min(rect.Position.Y, tips.Select(t => t.Position.Y).DefaultIfEmpty(rect.Position.Y).Min());
                        row.Position = new Vector2(left, Math.Max(safe.Position.Y, top - rowSize.Y - 24f * scale));
                    }
                }
            }
            // The tips close when a finger lands on Choose: it keeps its lowered place until the selection changes, so it does not
            // jump away between the press and the release.
            if (state.LoweredFor == state.Selected && state.Selected != 0)
            {
                Rect2 held = new(new Vector2(state.LoweredX, state.LoweredY), rowSize);
                if (safe.Encloses(held) && !rect.Intersects(held) && !tips.Any(t => held.Intersects(t))) row = held;
            }
            state.LoweredFor = state.Selected;
            state.LoweredX = row.Position.X;
            state.LoweredY = row.Position.Y;
            choose.GlobalPosition = row.Position + new Vector2(skipWidth, (rowSize.Y - chooseSize.Y) / 2f);
            choose.Visible = true;
            if (hasSkip && PhoneChooseButton.IsEnabled(skipButton!))
            {
                skipButton!.GlobalPosition = row.Position + new Vector2(0, (rowSize.Y - proceedSize.Y) / 2f);
                state.MovedSkip = true;
            }
            return;
        }
        if (screen.GetNodeOrNull<Control>("SkipButton") is not { } skip) return;
        if (!state.Placed)
        {
            // Wait for Skip's slide-in, which writes its position every frame.
            if (skip.Visible && skip.GetType().GetField("_animInTween", InstAll)?.GetValue(skip) is Tween { } tween && tween.IsValid() &&
                tween.IsRunning())
                return;
            state.Placed = true;
            choose.Visible = true;
        }
        choose.AnchorLeft = choose.AnchorRight = skip.AnchorLeft;
        choose.AnchorTop = choose.AnchorBottom = skip.AnchorTop;
        Vector2 centre = PortraitOverlayLayout.ChoiceButtonRow(screen)?.Centre ?? state.Home;
        Vector2 skipSize = ButtonSize(skip);
        float rowHeight = skip.Visible ? Math.Max(size.Y, skipSize.Y) : size.Y;
        Rect2 choiceSafe = SafeCanvas(choose);
        float anchorY = screen.GetGlobalRect().Position.Y + screen.GetGlobalRect().Size.Y * skip.AnchorTop;
        float maxCentreY = choiceSafe.End.Y - rowHeight * 0.5f - anchorY;
        if (centre.Y > maxCentreY) centre = new Vector2(centre.X, maxCentreY);
        if (!skip.Visible)
        {
            CentreAt(choose, centre, size);
            return;
        }
        float total = size.X + ButtonGap + skipSize.X;
        CentreAt(skip, new Vector2(centre.X - total / 2f + skipSize.X / 2f, centre.Y), skipSize);
        CentreAt(choose, new Vector2(centre.X + total / 2f - size.X / 2f, centre.Y), size);
    }

    internal static Rect2 SafeCanvas(Control control)
    {
        Rect2 canvas = control.GetViewportRect();
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = canvas.Intersection(control.GetWindow().GetFinalTransform().AffineInverse() * display);
        if (!safe.HasArea()) safe = canvas;
        float trimmedBottom = Math.Max(safe.Position.Y + 1f, safe.End.Y - HomeBarMargin);
        return new Rect2(safe.Position, new Vector2(safe.Size.X, trimmedBottom - safe.Position.Y));
    }

    private void RefreshChoose(ScreenState state)
    {
        if (state.Choose is not { } choose || !GodotObject.IsInstanceValid(choose)) return;
        PhoneChooseButton.SetEnabled(choose, state.Selected != 0);
    }

    /// <summary>The grid waits for its own confirm button rather than closing as soon as enough cards are picked.</summary>
    private static void RequireConfirm(Node screen)
    {
        FieldInfo? prefsField = screen.GetType().GetField("_prefs", InstAll);
        if (prefsField?.GetValue(screen) is not { } prefs) return;
        PropertyInfo? manual = prefs.GetType().GetProperty("RequireManualConfirmation", InstAll);
        if (manual == null || manual.GetValue(prefs) is true) return;
        manual.SetValue(prefs, true);
        prefsField.SetValue(screen, prefs);
        GD.Print($"Phone choice confirm: {screen.GetType().Name} waits for its confirm button.");
    }

    private void WireGrid(Control screen)
    {
        if (screen.GetType().GetField("_grid", InstAll)?.GetValue(screen) is not Control grid) return;
        ulong gridId = grid.GetInstanceId();
        if (_wired.ContainsKey(gridId)) return;
        ulong screenId = screen.GetInstanceId();
        Callable onPressed = Callable.From((Control holder) => OnGridHolderPressed(screenId, holder));
        if (grid.Connect("HolderPressed", onPressed) != Error.Ok) return;
        _wired[gridId] = onPressed;
        grid.Connect(Node.SignalName.TreeExiting, Callable.From(() => UnwireGrid(gridId)), (uint)GodotObject.ConnectFlags.OneShot);
    }

    private void UnwireGrid(ulong gridId)
    {
        if (!_wired.Remove(gridId, out Callable onPressed)) return;
        if (GodotObject.InstanceFromId(gridId) is Control grid && GodotObject.IsInstanceValid(grid) &&
            grid.IsConnected("HolderPressed", onPressed))
            grid.Disconnect("HolderPressed", onPressed);
    }

    /// <summary>
    /// After the game's own handler: a card tapped while the selection is full (the game ignores it) replaces a selected card, so
    /// a second tap moves a one-card selection.
    /// </summary>
    private void OnGridHolderPressed(ulong screenId, Control holder)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || GodotObject.InstanceFromId(screenId) is not Control screen || !GodotObject.IsInstanceValid(screen)) return;
        try
        {
            Type type = screen.GetType();
            object? card = holder.GetType().GetProperty("CardModel", InstAll)?.GetValue(holder);
            if (card == null || type.GetField("_selectedCards", InstAll)?.GetValue(screen) is not IEnumerable selected) return;
            List<object> picked = selected.Cast<object>().ToList();
            if (picked.Any(c => ReferenceEquals(c, card))) return;
            object? prefs = type.GetField("_prefs", InstAll)?.GetValue(screen);
            if (prefs?.GetType().GetProperty("MaxSelect", InstAll)?.GetValue(prefs) is not int max || max < 1 || picked.Count < max) return;
            MethodInfo? click = type.GetMethod("OnCardClicked", InstAll);
            if (click == null) return;
            click.Invoke(screen, [picked[^1]]);
            click.Invoke(screen, [card]);
            PhoneHaptics.Selection();
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private void WireSlot(Control slot)
    {
        if (_failed || !GodotObject.IsInstanceValid(slot) || slot.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) return;
        ulong slotId = slot.GetInstanceId();
        if (!_wiredSlots.Add(slotId)) return;
        hitbox.Connect("MousePressed", Callable.From((InputEvent e) => OnSlotPressed(slotId, e)));
        slot.TreeExiting += () => _wiredSlots.Remove(slotId);
    }

    private void OnSlotPressed(ulong slotId, InputEvent e)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } ||
            e.Device != InputEvent.DeviceIdEmulation) return;
        if (GodotObject.InstanceFromId(slotId) is not Control slot || !GodotObject.IsInstanceValid(slot)) return;
        try
        {
            _slotPressed = true;
            if (!IsSlotStocked(slot))
            {
                ClearSlot();
                return;
            }
            if (_selectedSlot == slotId)
            {
                (int _, bool affordable) = ReadSlotPrice(slot);
                if (affordable) PhoneHaptics.PrimaryTap();
                else PhoneHaptics.Warning();
                ClearSlot();
                return;
            }
            // The merchant handles the second release, including a finger that leaves the slot.
            _ignoreMouseRelease!.SetValue(slot, true);
            ClearSlot();
            if (slot.GetNodeOrNull<Control>("%Hitbox") is { } hitbox)
            {
                PhoneTouchStyle.SetOutline(hitbox, PhoneTouchStyle.MakeRectOutline(hitbox.Size, 6f, 4f));
                _selectedSlot = slotId;
                PhoneHaptics.Selection();
                UpdateShopBuyButton(slot);
            }
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private void ClearSlot()
    {
        if (GodotObject.InstanceFromId(_selectedSlot) is Control slot && GodotObject.IsInstanceValid(slot))
            PhoneTouchStyle.RemoveOutline(slot.GetNodeOrNull<Control>("%Hitbox"));
        if (_shopBuyButton is { } buy && GodotObject.IsInstanceValid(buy))
            buy.QueueFree();
        ClearShopDetail();
        _shopBuyButton = null;
        _shopBuySlotId = 0;
        _shopBuyLabel = "";
        _selectedSlot = 0;
    }

    private void ClearShopDetail()
    {
        if (_shopCardDetail?.Panel is { } detail && GodotObject.IsInstanceValid(detail))
        {
            _shopCardDetail.RestoreTips();
            detail.GetParent()?.RemoveChild(detail);
            detail.QueueFree();
        }
        _shopCardDetail = null;
        _shopDockSpace = null;
    }

    private bool IsSlotStocked(Control slot)
    {
        object? entry = _slotEntry?.GetValue(slot);
        if (entry == null) return true;
        return entry.GetType().GetProperty("IsStocked", InstAll)?.GetValue(entry) is not false;
    }

    private (int Cost, bool EnoughGold) ReadSlotPrice(Control slot)
    {
        int cost = 0;
        bool enough = true;
        object? entry = _slotEntry?.GetValue(slot);
        if (entry != null)
        {
            Type et = entry.GetType();
            if (et.GetProperty("Cost", InstAll)?.GetValue(entry) is int c) cost = c;
            if (et.GetProperty("EnoughGold", InstAll)?.GetValue(entry) is bool ok) enough = ok;
        }
        if (cost <= 0 && slot.GetNodeOrNull<Label>("%CostLabel") is { } lbl && int.TryParse(lbl.Text, out int parsed))
            cost = parsed;
        return (cost, enough);
    }

    private void UpdateShopBuyButton(Control slot)
    {
        if (slot.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox || !GodotObject.IsInstanceValid(hitbox)) return;
        Control? container = FindShopContainer(slot);
        if (container == null || !GodotObject.IsInstanceValid(container)) return;

        (int cost, bool affordable) = ReadSlotPrice(slot);
        string text;
        if (slot.GetType().Name == "NBlitzMerchantSlot")
            text = _shopBuySlotId == slot.GetInstanceId() ? _shopBuyLabel : PhoneChooseButton.Text();
        else
            text = PhoneActionPlacement.FormatShopBuyLabel(cost, affordable, CurrentLanguage());
        bool portrait = SafeAreaCanvas.IsPortrait;
        Rect2 safe = SafeCanvas(slot);
        LandscapeSafeBounds landscapeSafe = portrait || slot.GetWindow() is not { } win ? default : LandscapeSafeArea.Measure(win);
        bool desktopLandscape = !portrait && landscapeSafe.IsDesktopSized;
        float targetHeight = portrait ? LandscapeLayoutMath.MinTarget : landscapeSafe.TouchTarget;
        float landscapeColumnWidth = Math.Max(180f, LandscapeLayoutMath.ShopDetailColumnWidth(landscapeSafe) - 36f);
        int fontSize = 34;
        Font? font = ShopButtonFont(container, slot, text);

        if (_shopBuyButton == null || !GodotObject.IsInstanceValid(_shopBuyButton) || _shopBuyButton.GetParent() != container)
        {
            if (_shopBuyButton != null && GodotObject.IsInstanceValid(_shopBuyButton)) _shopBuyButton.QueueFree();
            Vector2 initialSize = new(portrait || desktopLandscape ? 310f : Math.Min(310f, landscapeColumnWidth), targetHeight);
            Button btn = PhoneTouchStyle.MakeActionButton(ShopBuyButtonName, text, primary: true, font, fontSize, initialSize, enabled: affordable);
            btn.ZIndex = 60;
            btn.ButtonDown += () => _slotPressed = true;
            btn.Pressed += OnShopBuyButtonPressed;
            container.AddChild(btn);
            _shopBuyButton = btn;
            _shopBuyLabel = text;
            _shopBuyAffordable = affordable;
            _shopBuyFontSize = fontSize;
        }
        else if (_shopBuyLabel != text || _shopBuyAffordable != affordable || _shopBuyFontSize != fontSize)
        {
            _shopBuyButton.Text = text;
            PhoneTouchStyle.ApplyButtonVisuals(_shopBuyButton, primary: true, font, fontSize, enabled: affordable);
            _shopBuyLabel = text;
            _shopBuyAffordable = affordable;
            _shopBuyFontSize = fontSize;
        }
        if (_shopBuySlotId != slot.GetInstanceId() || (_shopCardDetail != null && _shopCardDetail.Wide != desktopLandscape))
        {
            ClearShopDetail();
            _shopCardDetail = ShopCardDetail.FromSlot(container, slot, desktopLandscape);
        }
        _shopBuySlotId = slot.GetInstanceId();

        Vector2 minSize = new(portrait || desktopLandscape ? 300f : Math.Min(300f, landscapeColumnWidth), targetHeight);
        _shopBuyButton.CustomMinimumSize = minSize;
        Vector2 combined = _shopBuyButton.GetCombinedMinimumSize();
        if (!portrait && !desktopLandscape && combined.X + 16f > landscapeColumnWidth && fontSize > 32)
        {
            // Keep long localized strings (>= 11 pt) inside the reserved left column without overflowing onto the rug.
            fontSize = 32;
            PhoneTouchStyle.ApplyButtonVisuals(_shopBuyButton, primary: true, font, fontSize, enabled: affordable);
            _shopBuyFontSize = fontSize;
            combined = _shopBuyButton.GetCombinedMinimumSize();
        }
        float width = Math.Max(minSize.X, combined.X + 16f);
        if (!portrait && !desktopLandscape) width = Math.Min(width, landscapeColumnWidth);
        float height = Math.Max(minSize.Y, combined.Y);
        _shopBuyButton.Size = new Vector2(width, height);

        var safeUi = new UiRect(safe.Position.X + 16f, safe.Position.Y + 12f, Math.Max(1f, safe.Size.X - 32f), Math.Max(1f, safe.Size.Y - 12f));
        Rect2? detailBounds = null;
        UiRect placed;
        Control? backButton = container.GetNodeOrNull<Control>("%BackButton");
        UiRect? backRect = backButton is { } back && back.IsVisibleInTree() ? ToUiRect(back.GetGlobalRect()) : null;
        _shopDockSpace = null;
        if (portrait)
        {
            float shopTop = container.GetNodeOrNull<Control>("%SlotsContainer") is { } slotsContainer &&
                GodotObject.IsInstanceValid(slotsContainer) && slotsContainer.IsVisibleInTree()
                ? (slotsContainer.GetGlobalTransformWithCanvas() * new Vector2(0f, PortraitBetweenLayout.ShopContentTop)).Y
                : safeUi.Y;
            Rect2 selected = hitbox.GetGlobalRect();
            if (slot.GetNodeOrNull<Control>("%CostLabel") is { } price && price.IsVisibleInTree())
                selected = selected.Merge(price.GetGlobalRect());
            float detailHeight = slot.GetType().Name == "NBlitzMerchantSlot"
                ? PortraitBetweenMath.ShopDockHeight
                : PortraitBetweenMath.ComputePortraitShopLayout(safe.Size.X, slot.GetViewportRect().Size.Y, shopTop,
                    safe.End.Y, PortraitBetweenLayout.ShopSideMargin, PortraitBetweenLayout.ShopContentTop).DetailHeight;
            PortraitShopDock dock = PhoneActionPlacement.PlacePortraitShopDock(
                width, height, detailHeight, safeUi, shopTop, ToUiRect(selected.Grow(8f)), backRect);
            placed = dock.Buy;
            _shopDockSpace = dock.Detail;
        }
        else if (desktopLandscape)
        {
            float top = Math.Max(ShopStockBottom(container) + 8f, safeUi.Bottom - 210f);
            float bandHeight = Math.Max(height, safeUi.Bottom - top);
            float left = Math.Max(backRect?.Right + 12f ?? safeUi.X, safeUi.CenterX - 640f);
            float x = Math.Min(safeUi.Right, safeUi.CenterX + 640f) - width;
            placed = new UiRect(x, safeUi.Bottom - (bandHeight + height) / 2f, width, height);
            _shopDockSpace = new UiRect(left, safeUi.Bottom - bandHeight, x - left - 16f, bandHeight);
        }
        else
        {
            LandscapeShopBuyDock dock = LandscapeLayoutMath.ComputeShopBuyDock(
                safe.Position.X,
                safe.Position.Y,
                safe.Size.X,
                safe.End.Y,
                width,
                height,
                backRect?.Y,
                hasCardDetail: _shopCardDetail != null);
            placed = dock.BuyRect;
            if (dock.DetailRect is { } d)
                detailBounds = new Rect2(d.X, d.Y, d.Width, d.Height);
        }

        if (_shopCardDetail != null && _shopDockSpace is { } detail)
            detailBounds = new Rect2(detail.X, detail.Y, detail.Width, detail.Height);

        // Compensate container scale if the shop container is scaled, so the button stays true canvas size.
        Vector2 parentScale = container.GetGlobalTransformWithCanvas().Scale;
        if (parentScale.X > 0.05f && parentScale.Y > 0.05f)
            _shopBuyButton.Scale = new Vector2(1f / parentScale.X, 1f / parentScale.Y);
        _shopBuyButton.GlobalPosition = new Vector2(placed.X, placed.Y);
        if (detailBounds is { } bounds) _shopCardDetail!.Place(bounds, _shopBuyButton.Scale);
    }

    private float ShopStockBottom(Control inventory)
    {
        float bottom = inventory.GetNodeOrNull<Control>("%BlitzSelectionText") is { } count && count.IsVisibleInTree()
            ? count.GetGlobalRect().End.Y : 0f;
        foreach (ulong id in _wiredSlots)
        {
            if (GodotObject.InstanceFromId(id) is not Control item || !item.IsVisibleInTree() || !inventory.IsAncestorOf(item)) continue;
            bottom = Math.Max(bottom, (item.GetNodeOrNull<Control>("%Hitbox") ?? item).GetGlobalRect().End.Y);
            if (item.GetNodeOrNull<Control>("%CostLabel") is { } price && price.IsVisibleInTree())
                bottom = Math.Max(bottom, price.GetGlobalRect().End.Y);
        }
        return bottom;
    }

    private static string? CurrentLanguage()
    {
        try
        {
            Type? locManager = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Localization.LocManager");
            object? manager = locManager?.GetProperty("Instance", StaticAll)?.GetValue(null);
            return manager != null ? locManager!.GetProperty("Language", InstAll)?.GetValue(manager) as string : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Font? ShopButtonFont(Control container, Control slot, string text)
    {
        Font? costFont = slot.GetNodeOrNull<Label>("%CostLabel")?.GetThemeFont("font");
        bool hasNonAscii = false;
        foreach (char c in text)
            if (c > 0x7F) { hasNonAscii = true; break; }
        if (!hasNonAscii) return costFont;
        if (costFont != null && FontSupportsText(costFont, text)) return costFont;
        if (container.FindChild("TitleLabel", recursive: true, owned: false) is Label titleLabel &&
            titleLabel.GetThemeFont("font") is { } titleFont && FontSupportsText(titleFont, text))
            return titleFont;
        if (container.GetNodeOrNull<Control>("%BackButton")?.FindChild("Label", recursive: true, owned: false) is Label backLabel &&
            backLabel.GetThemeFont("font") is { } backFont && FontSupportsText(backFont, text))
            return backFont;
        return costFont;
    }

    private static bool FontSupportsText(Font font, string text)
    {
        foreach (char c in text)
            if (!char.IsWhiteSpace(c) && !font.HasChar(c)) return false;
        return true;
    }

    private void OnShopBuyButtonPressed()
    {
        if (_failed || !SafeAreaCanvas.IsPortrait) return;
        ulong slotId = _shopBuySlotId;
        if (slotId == 0 || GodotObject.InstanceFromId(slotId) is not Control slot || !GodotObject.IsInstanceValid(slot) ||
            !slot.IsVisibleInTree() || !IsSlotStocked(slot))
        {
            ClearSlot();
            return;
        }
        (int cost, bool affordable) = ReadSlotPrice(slot);
        if (!affordable)
        {
            PhoneHaptics.Warning();
            GD.Print($"Phone choice confirm: shop Buy tapped with insufficient gold (cost={cost}).");
            TriggerShopPurchase(slot);
            return;
        }
        PhoneHaptics.Success();
        GD.Print($"Phone choice confirm: {slot.GetType().Name} purchased with Buy button (cost={cost}).");
        ClearSlot();
        TriggerShopPurchase(slot);
    }

    private void TriggerShopPurchase(Control slot)
    {
        if (_slotOnSelected == null) return;
        try
        {
            if (_slotOnSelected.Invoke(slot, null) is Task task)
                _ = ObservePurchaseTaskAsync(task);
        }
        catch (Exception error)
        {
            GD.PrintErr("Phone choice confirm: shop purchase failed: ", error.Message);
        }
    }

    private static async Task ObservePurchaseTaskAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception error)
        {
            GD.PrintErr("Phone choice confirm: shop purchase task failed: ", error.Message);
        }
    }

    private static Control? FindShopContainer(Control slot)
    {
        for (Node? parent = slot.GetParent(); parent != null; parent = parent.GetParent())
        {
            if (parent is Control ctrl && parent.GetType().FullName is MerchantInventoryTypeName or PortraitBetweenLayout.FakeMerchantInventoryTypeName)
                return ctrl;
        }
        return slot.GetParent() as Control;
    }

    private static UiRect ToUiRect(Rect2 rect) => new(rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y);
}
