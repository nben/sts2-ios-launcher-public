using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Makes the hand work under a finger in portrait. Only touches count: a mouse or a controller plays as on a desktop.
/// The game's card play is built for a mouse: a press picks the card up and it follows the pointer until it
/// reaches the play zone, so on a phone a tap or a short drag would leave the card held at the finger's last spot, and while
/// one card is held every other card ignores touches, so a card would sometimes not drag. Here:
/// <list type="bullet">
/// <item>Dragging a card plays it directly in one motion (skills follow the finger; targeted attacks show the aiming arrow).</item>
/// <item>Lifting the finger below the play zone, or off every target while aiming, puts the card back in the hand.</item>
/// <item>A quick tap raises the card upright in place in the hand with the game's own keyword tips (tapping outside or tapping it again lowers it without playing it; tapping a neighbour switches to it).</item>
/// <item>A long press opens the game's full card inspect screen (large card, keyword tips, and View Upgrades); a tap anywhere closes it.</item>
/// </list>
/// </summary>
internal sealed class PhoneTouchCards
{
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static PhoneTouchCards? _instance;

    /// <summary>How many times a long press opened the full inspect screen since launch (for the proof runs).</summary>
    public static int InspectsOpened { get; private set; }

    /// <summary>The hand card currently raised in place by a tap, or null.</summary>
    public static Control? RaisedHolder =>
        _instance?._raisedHolder is { } h && GodotObject.IsInstanceValid(h) && h.IsInsideTree() ? h : null;

    public static float? TargetedAttackDrag(Control holder, Node play)
    {
        if (_instance is not { _r: { } r, _tree: { } tree } touch || (!touch._down && !touch._pendingRelease) ||
            !r.IsMouseCardPlay(play) || !r.IsTargetedAttack(holder))
            return null;

        Vector2 start = tree.Root.GetFinalTransform().AffineInverse() * touch._downWindowPos;
        return start.Y - tree.Root.GetMousePosition().Y;
    }

    public static bool IsTargeting => _instance?._r?.IsTargeting() == true;
    public static bool IsAimingCard => _instance is { _failed: false, _down: true, _holder: not null, _r: { } r } &&
        r.IsTargeting() && r.OverlayCount() == 0;

    private readonly Reflection? _r;
    private readonly HashSet<int> _activeTouches = new();
    private bool _failed;
    private SceneTree? _tree;
    private bool _hasScreenState;
    private ScreenState _screenState;

    private bool _down;
    private bool _pendingRelease;
    private bool _decided;
    private bool _wasRaisedOnDown;
    private bool _dismissingOutsideTap;
    private ulong _releaseFrame;
    private double _downTime;
    private double _upTime;
    private Vector2 _downWindowPos;
    private float _maxMoveCanvas;
    private Vector2? _downCanvasPos;
    private Control? _holder;
    private Control? _raisedHolder;
    private Control? _releasedEndTurn;
    private int _screenStateErrors;
    private ulong _hiddenRewardHandId;
    private bool _hiddenRewardHandWasVisible;

    public PhoneTouchCards()
    {
        try
        {
            _r = new Reflection(typeof(NGame).Assembly);
            if (!_r.Complete)
            {
                _failed = true;
                GD.PrintErr("Phone touch cards: the game's hand no longer has the expected members; card touches are left as the game handles them.");
            }
        }
        catch (Exception error)
        {
            _failed = true;
            GD.PrintErr("Phone touch cards: off: ", error.Message);
        }
    }

    public void Attach(SceneTree tree)
    {
        _tree = tree;
        _instance = this;
        tree.Root.WindowInput += OnWindowInput;
    }

    public void Detach()
    {
        _activeTouches.Clear();
        _hasScreenState = false;
        _releasedEndTurn = null;
        _dismissingOutsideTap = false;
        SetHandHiddenBehindRewards(false);
        if (_r != null) ClearRaised(_r, hand: null);
        else _raisedHolder = null;
        if (_tree != null && GodotObject.IsInstanceValid(_tree.Root)) _tree.Root.WindowInput -= OnWindowInput;
        Reset();
        _tree = null;
        if (ReferenceEquals(_instance, this)) _instance = null;
    }

    private static double Now() => Time.GetTicksMsec() / 1000.0;

    private void OnWindowInput(InputEvent input)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait) return;
        if (input is InputEventScreenTouch { Pressed: true } or InputEventScreenDrag ||
            input.Device != InputEvent.DeviceIdEmulation && input is InputEventMouseButton or InputEventMouseMotion)
            _releasedEndTurn = null;
        if (input is InputEventScreenTouch anyTouch)
        {
            if (anyTouch.Pressed) _activeTouches.Add(anyTouch.Index);
            else _activeTouches.Remove(anyTouch.Index);
        }
        if (input is InputEventScreenTouch touch && touch.Index == 0)
        {
            if (touch.Pressed)
            {
                _down = true;
                _pendingRelease = false;
                // The emulated press can dismiss a tip before its paired touch reaches the window.
                _decided = _dismissingOutsideTap;
                _wasRaisedOnDown = false;
                _holder = null;
                _downCanvasPos = null;
                _downTime = Now();
                _downWindowPos = touch.Position;
                _maxMoveCanvas = 0f;
            }
            else if (_down)
            {
                _down = false;
                _upTime = Now();
                TrackMovement(touch.Position);
                _pendingRelease = true;
                _releaseFrame = Engine.GetProcessFrames();
            }
        }
        else if (input is InputEventScreenDrag drag && drag.Index == 0 && _down)
        {
            TrackMovement(drag.Position);
        }
    }

    /// <summary>
    /// A touch that dismisses a raised card or a tip covering End Turn must not also press the control underneath.
    /// </summary>
    public bool OnInput(Viewport viewport, InputEvent input, PhoneHoverTips tips)
    {
        if (_failed || _r == null || !SafeAreaCanvas.IsPortrait || input.Device != InputEvent.DeviceIdEmulation) return false;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
        {
            if (!mouse.Pressed)
            {
                for (Control? c = viewport.GuiGetHoveredControl(); c != null; c = c.GetParentControl())
                {
                    if (c.GetType().Name != "NEndTurnButton") continue;
                    _releasedEndTurn = c;
                    break;
                }
            }
            if (mouse.Pressed)
            {
                if (tips.CoversEndTurn(mouse.Position))
                {
                    if (_raisedHolder != null) ClearRaised(_r, _r.Hand());
                    return ConsumeDismissal(viewport);
                }
                if (_raisedHolder == null)
                {
                    _dismissingOutsideTap = false;
                    return false;
                }
                Control? hand = _r.Hand();
                if (!GodotObject.IsInstanceValid(_raisedHolder) ||
                    hand == null || !GodotObject.IsInstanceValid(hand) || !hand.IsVisibleInTree() ||
                    !_r.InPlayMode(hand) || _r.OverlayCount() > 0 || _r.CurrentCardPlay(hand) != null ||
                    !IsInActiveHolders(_r, hand, _raisedHolder))
                {
                    ClearRaised(_r, hand);
                    _dismissingOutsideTap = false;
                    return false;
                }
                Vector2 canvasPos = viewport.GetCanvasTransform().AffineInverse() * mouse.Position;
                if (HolderAt(_r, hand, canvasPos, requireHovered: false) != null)
                {
                    _dismissingOutsideTap = false;
                    return false;
                }
                ClearRaised(_r, hand);
                return ConsumeDismissal(viewport);
            }
            if (_dismissingOutsideTap)
            {
                _dismissingOutsideTap = false;
                viewport.SetInputAsHandled();
                return true;
            }
        }
        else if (input is InputEventMouseMotion && _dismissingOutsideTap)
        {
            viewport.SetInputAsHandled();
            return true;
        }
        return false;
    }

    private bool ConsumeDismissal(Viewport viewport)
    {
        _dismissingOutsideTap = true;
        _decided = true;
        viewport.SetInputAsHandled();
        return true;
    }

    /// <summary>Hides the combat hand while a full-screen reward overlay is visible and restores it when the overlay closes.</summary>
    public void SetHandHiddenBehindRewards(bool hide)
    {
        if (_failed || _r == null) return;
        if (hide)
        {
            Control? hand = _r.Hand();
            if (hand == null || !GodotObject.IsInstanceValid(hand)) return;
            ulong id = hand.GetInstanceId();
            if (_hiddenRewardHandId != id)
            {
                RestoreHiddenRewardHand();
                _hiddenRewardHandId = id;
                _hiddenRewardHandWasVisible = hand.Visible;
            }
            if (hand.Visible) hand.Visible = false;
            return;
        }
        RestoreHiddenRewardHand();
    }

    private void RestoreHiddenRewardHand()
    {
        if (_hiddenRewardHandId == 0) return;
        if (GodotObject.InstanceFromId(_hiddenRewardHandId) is CanvasItem hand && GodotObject.IsInstanceValid(hand))
            hand.Visible = _hiddenRewardHandWasVisible;
        _hiddenRewardHandId = 0;
    }

    public void OnProcessFrame(SceneTree tree)
    {
        if (_failed || _r == null || !GodotObject.IsInstanceValid(tree.Root)) return;
        if (!SafeAreaCanvas.IsPortrait)
        {
            ExitTouchPointer();
            return;
        }
        bool idlePointer = PhoneTouchScroll.UsingTouch && !_down && _activeTouches.Count == 0;
        if (_releasedEndTurn is { } button)
        {
            _releasedEndTurn = null;
            // The emulated mouse stays over End Turn after a tap, including when the next turn enables it.
            if (idlePointer && GodotObject.IsInstanceValid(button))
            {
                if (button.HasFocus()) button.ReleaseFocus();
                ExitTouchPointer();
            }
        }
        try
        {
            ScreenState currentScreen = _r.ReadScreenState();
            if (!_hasScreenState)
            {
                _screenState = currentScreen;
                _hasScreenState = true;
            }
            else if (currentScreen != _screenState)
            {
                _screenState = currentScreen;
                if (idlePointer) ExitTouchPointer();
            }
        }
        catch (Exception error)
        {
            if (++_screenStateErrors <= 3)
                GD.PrintErr("Phone touch cards: screen state check failed: ", error.Message);
        }
        try
        {
            if (!_down && !_pendingRelease)
            {
                Control? hand = _r.Hand();
                bool validHand = hand != null && GodotObject.IsInstanceValid(hand) && hand.IsVisibleInTree();
                bool inPlayMode = validHand && _r.InPlayMode(hand!);
                bool inCardPlay = validHand && _r.CurrentCardPlay(hand!) != null;
                SyncRaisedState(_r, validHand ? hand : null, inPlayMode, inCardPlay);
                return;
            }
            Step(tree);
        }
        catch (Exception error)
        {
            _failed = true;
            ClearRaised(_r, hand: null);
            GD.PrintErr("Phone touch cards: turned off after an error: ", error);
        }
    }

    private static void ExitTouchPointer()
    {
        // Park the emulated mouse off-canvas so controls under the last tap coordinate unhover and
        // newly spawned or uncovered controls do not receive MouseEntered until the next touch.
        Input.ParseInputEvent(new InputEventMouseMotion
        {
            Position = new Vector2(-10000f, -10000f),
            GlobalPosition = new Vector2(-10000f, -10000f),
            Device = (int)InputEvent.DeviceIdEmulation,
        });
    }

    private void SyncRaisedState(Reflection r, Control? hand, bool inPlayMode, bool inCardPlay)
    {
        if (_raisedHolder == null) return;
        if (!GodotObject.IsInstanceValid(_raisedHolder))
        {
            _raisedHolder = null;
            return;
        }
        if (hand == null || !inPlayMode || r.OverlayCount() > 0 || !IsInActiveHolders(r, hand, _raisedHolder))
        {
            ClearRaised(r, hand);
            return;
        }
        if (inCardPlay)
        {
            _raisedHolder = null;
            return;
        }
        if (r.FocusedHolder(hand) != _raisedHolder)
            _raisedHolder = null;
    }

    private void Step(SceneTree tree)
    {
        Reflection r = _r!;
        Control? hand = r.Hand();
        if (hand == null || !GodotObject.IsInstanceValid(hand) || !hand.IsVisibleInTree())
        {
            ClearRaised(r, hand: null);
            Reset();
            return;
        }
        object? play = r.CurrentCardPlay(hand);
        if (_downCanvasPos == null)
        {
            _downCanvasPos = tree.Root.GetMousePosition();
            if (_raisedHolder != null && GodotObject.IsInstanceValid(_raisedHolder))
            {
                Control? hit = (play != null ? r.PlayHolder(play) : null) ?? HolderAt(r, hand, _downCanvasPos, requireHovered: false);
                _wasRaisedOnDown = hit == _raisedHolder;
                if (!_wasRaisedOnDown)
                    ClearRaised(r, hand);
            }
        }
        if (play != null && r.IsMouseCardPlay(play))
        {
            r.NormalizeDragStartY(play, tree.Root.GetVisibleRect().Size.Y);
            if (_holder == null)
            {
                _holder = r.PlayHolder(play);
                if (_holder != null) PhoneHaptics.Selection();
            }
        }

        if (_down)
        {
            // A long press: the finger rests on a held card (or on a card the game does not pick up, such as an unplayable one).
            // Put it back and open the game's full inspect screen (with View Upgrades).
            if (!_decided && TouchCardMath.IsLongPress(_maxMoveCanvas, Now() - _downTime))
            {
                Control? holder = _holder ?? (r.OverlayCount() == 0 && r.InPlayMode(hand) ? HolderAt(r, hand, _downCanvasPos, requireHovered: true) : null);
                if (holder == null) return;
                _decided = true;
                if (play != null) r.CancelAllCardPlay(hand);
                ClearRaised(r, hand);
                r.UnfocusHolder(holder);
                PhoneHaptics.Selection();
                InspectFull(r, hand, holder, "long press");
            }
            return;
        }

        // Released: wait two frames so the game's own release handling (play, aim, cancel) runs first.
        if (Engine.GetProcessFrames() < _releaseFrame + 2) return;
        if (!_decided)
        {
            bool tap = TouchCardMath.IsTap(_maxMoveCanvas, _upTime - _downTime);
            play = r.CurrentCardPlay(hand);
            Control? cancelledHolder = null;
            if (play != null && r.IsMouseCardPlay(play) && r.PlayHolder(play) is { } held && (_holder == null || held == _holder))
            {
                bool aiming = r.IsTargeting();
                float mouseY = tree.Root.GetMousePosition().Y;
                bool inPlayZone = r.PlayZoneThreshold(play) is float threshold && mouseY < threshold;
                if (aiming || !inPlayZone)
                {
                    r.CancelAllCardPlay(hand);
                    cancelledHolder = held;
                    if (!tap) PhoneHaptics.LightTap();
                    GD.Print($"Phone touch cards: card put back ({(aiming ? "released off every target" : "released below the play zone")}).");
                }
            }
            // Only in play mode: a tap that picks cards from the hand (discard, upgrade) stays the game's.
            if (tap && r.OverlayCount() == 0 && r.InPlayMode(hand))
            {
                Control? tapped = _holder ?? HolderAt(r, hand, _downCanvasPos, requireHovered: true);
                if (tapped != null && GodotObject.IsInstanceValid(tapped) && IsInActiveHolders(r, hand, tapped))
                {
                    if (_wasRaisedOnDown)
                    {
                        ClearRaised(r, hand);
                        r.UnfocusHolder(tapped);
                        PhoneHaptics.LightTap();
                    }
                    else
                    {
                        RaiseInHand(r, hand, tapped, resetHoverFirst: cancelledHolder == tapped);
                    }
                }
                else
                {
                    ClearRaised(r, hand);
                }
            }
            else if (!tap && cancelledHolder != null && GodotObject.IsInstanceValid(cancelledHolder))
            {
                ClearRaised(r, hand);
                if (r.FocusedHolder(hand) == cancelledHolder || r.HolderHovered(cancelledHolder))
                    r.UnfocusHolder(cancelledHolder);
            }
        }
        Reset();
    }

    private void RaiseInHand(Reflection r, Control hand, Control holder, bool resetHoverFirst)
    {
        if (_raisedHolder != null && _raisedHolder != holder)
            ClearRaised(r, hand);
        if (resetHoverFirst)
            r.UnfocusHolder(holder);
        r.FocusHolder(holder);
        _raisedHolder = holder;
        PhoneHaptics.Selection();
    }

    private void ClearRaised(Reflection r, Control? hand)
    {
        Control? old = _raisedHolder;
        _raisedHolder = null;
        if (old == null || !GodotObject.IsInstanceValid(old)) return;
        Control? currentFocused = hand != null && GodotObject.IsInstanceValid(hand) ? r.FocusedHolder(hand) : null;
        if (currentFocused == old || r.HolderHovered(old))
            r.UnfocusHolder(old);
        if (currentFocused != null && currentFocused != old && GodotObject.IsInstanceValid(currentFocused))
            r.FocusHolder(currentFocused);
    }

    private static bool IsInActiveHolders(Reflection r, Control hand, Control holder)
    {
        IList? holders = r.ActiveHolders(hand);
        if (holders == null) return false;
        foreach (object? item in holders)
            if (ReferenceEquals(item, holder)) return true;
        return false;
    }

    private void Reset()
    {
        _pendingRelease = false;
        _decided = false;
        _wasRaisedOnDown = false;
        _holder = null;
        _downCanvasPos = null;
    }

    private void TrackMovement(Vector2 position)
    {
        Transform2D toCanvas = _tree!.Root.GetFinalTransform().AffineInverse();
        float distance = toCanvas.BasisXform(position - _downWindowPos).Length();
        _maxMoveCanvas = Math.Max(_maxMoveCanvas, distance);
    }

    private static Control? HolderAt(Reflection r, Control hand, Vector2? point, bool requireHovered)
    {
        if (point is not { } p) return null;
        IList? holders = r.ActiveHolders(hand);
        if (holders == null) return null;
        // The last holder is drawn on top and gets the touch first, as the game's own input does.
        for (int i = holders.Count - 1; i >= 0; i--)
        {
            if (holders[i] is not Control holder || !GodotObject.IsInstanceValid(holder)) continue;
            Control? hitbox = holder.GetNodeOrNull<Control>("%Hitbox") ?? holder.GetNodeOrNull<Control>("Hitbox");
            if (hitbox == null || !GodotObject.IsInstanceValid(hitbox)) continue;
            Vector2 local = hitbox.GetGlobalTransformWithCanvas().AffineInverse() * p;
            // The card must be the one under the finger, not one covered by a pile view or another screen.
            if (new Rect2(Vector2.Zero, hitbox.Size).HasPoint(local))
                return (!requireHovered || r.HolderHovered(holder)) ? holder : null;
        }
        return null;
    }

    private static void InspectFull(Reflection r, Control hand, Control holder, string how)
    {
        if (!GodotObject.IsInstanceValid(holder) || r.OverlayCount() > 0) return;
        IList? holders = r.ActiveHolders(hand);
        object? card = r.HolderCardModel(holder);
        if (holders == null || card == null) return;
        IList cards = r.NewCardList();
        int index = 0;
        foreach (object? h in holders)
        {
            if (h is not Control other || r.HolderCardModel(other) is not { } model) continue;
            if (other == holder) index = cards.Count;
            cards.Add(model);
        }
        if (cards.Count == 0) cards.Add(card);
        if (r.OpenInspect(cards, index))
        {
            InspectsOpened++;
            GD.Print($"Phone touch cards: {how} opened card {index + 1} of {cards.Count} large.");
        }
    }

    private readonly record struct ScreenState(
        ulong CombatRoomId,
        ulong RunRoomId,
        int OverlayCount,
        ulong CapstoneId,
        ulong ModalId,
        bool MapOpen,
        bool MapVisible,
        bool ShopOpen,
        ulong MenuSubmenuId,
        ulong RunSubmenuId,
        bool InspectCardVisible,
        bool InspectRelicVisible);

    private sealed class Reflection
    {
        private readonly PropertyInfo? _roomInstance;
        private readonly PropertyInfo? _roomUi;
        private readonly PropertyInfo? _uiHand;
        private readonly FieldInfo? _currentCardPlay;
        private readonly MethodInfo? _cancelAll;
        private readonly PropertyInfo? _activeHolders;
        private readonly PropertyInfo? _playHolder;
        private readonly Type? _mouseCardPlayType;
        private readonly PropertyInfo? _playZoneThreshold;
        private readonly FieldInfo? _dragStartYPosition;
        private readonly PropertyInfo? _targetManagerInstance;
        private readonly PropertyInfo? _isInSelection;
        private readonly PropertyInfo? _holderCardModel;
        private readonly PropertyInfo? _cardType;
        private readonly PropertyInfo? _targetType;
        private readonly PropertyInfo? _overlayInstance;
        private readonly PropertyInfo? _overlayCount;
        private readonly PropertyInfo? _gameInstance;
        private readonly MethodInfo? _getInspectScreen;
        private readonly Type? _cardModelType;
        private readonly PropertyInfo? _currentMode;
        private readonly FieldInfo? _holderHovered;
        private readonly PropertyInfo? _focusedHolder;
        private readonly MethodInfo? _holderOnFocus;
        private readonly MethodInfo? _holderOnUnfocus;
        private readonly PropertyInfo? _runInstance;
        private readonly FieldInfo? _runRoomContainer;
        private readonly PropertyInfo? _sceneContainerCurrent;
        private readonly PropertyInfo? _runGlobalUi;
        private readonly PropertyInfo? _globalUiSubmenuStack;
        private readonly PropertyInfo? _capstoneStackInner;
        private readonly PropertyInfo? _capstoneInstance;
        private readonly PropertyInfo? _capstoneCurrent;
        private readonly PropertyInfo? _modalInstance;
        private readonly PropertyInfo? _modalOpen;
        private readonly PropertyInfo? _mapInstance;
        private readonly PropertyInfo? _mapIsOpen;
        private readonly PropertyInfo? _merchantInstance;
        private readonly PropertyInfo? _merchantInventory;
        private readonly PropertyInfo? _inventoryIsOpen;
        private readonly PropertyInfo? _gameMainMenu;
        private readonly PropertyInfo? _mainMenuSubmenuStack;
        private readonly MethodInfo? _submenuPeek;
        private readonly PropertyInfo? _inspectCardScreen;
        private readonly PropertyInfo? _inspectRelicScreen;

        public Reflection(Assembly sts2)
        {
            Type? roomType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom");
            _roomInstance = roomType?.GetProperty("Instance", StaticAll);
            _roomUi = roomType?.GetProperty("Ui", InstAll);
            _uiHand = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCombatUi")?.GetProperty("Hand", InstAll);
            Type? handType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand");
            _currentCardPlay = handType?.GetField("_currentCardPlay", InstAll);
            _cancelAll = handType?.GetMethod("CancelAllCardPlay", InstAll, Type.EmptyTypes);
            _activeHolders = handType?.GetProperty("ActiveHolders", InstAll);
            _playHolder = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay")?.GetProperty("Holder", InstAll);
            _mouseCardPlayType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NMouseCardPlay");
            _playZoneThreshold = _mouseCardPlayType?.GetProperty("PlayZoneThreshold", InstAll);
            _dragStartYPosition = _mouseCardPlayType?.GetField("_dragStartYPosition", InstAll);
            Type? targetType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager");
            _targetManagerInstance = targetType?.GetProperty("Instance", StaticAll);
            _isInSelection = targetType?.GetProperty("IsInSelection", InstAll);
            Type? cardHolderType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder");
            Type? handHolderType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder");
            _holderCardModel = cardHolderType?.GetProperty("CardModel", InstAll);
            Type? overlayType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack");
            _overlayInstance = overlayType?.GetProperty("Instance", StaticAll);
            _overlayCount = overlayType?.GetProperty("ScreenCount", InstAll);
            _gameInstance = typeof(NGame).GetProperty("Instance", StaticAll);
            _getInspectScreen = typeof(NGame).GetMethod("GetInspectCardScreen", InstAll, Type.EmptyTypes);
            _cardModelType = sts2.GetType("MegaCrit.Sts2.Core.Models.CardModel");
            _cardType = _cardModelType?.GetProperty("Type", InstAll);
            _targetType = _cardModelType?.GetProperty("TargetType", InstAll);
            _currentMode = handType?.GetProperty("CurrentMode", InstAll);
            _holderHovered = cardHolderType?.GetField("_isHovered", InstAll);
            _focusedHolder = handType?.GetProperty("FocusedHolder", InstAll);
            _holderOnFocus = handHolderType?.GetMethod("OnFocus", InstAll, Type.EmptyTypes) ?? cardHolderType?.GetMethod("OnFocus", InstAll, Type.EmptyTypes);
            _holderOnUnfocus = handHolderType?.GetMethod("OnUnfocus", InstAll, Type.EmptyTypes) ?? cardHolderType?.GetMethod("OnUnfocus", InstAll, Type.EmptyTypes);

            Type? runType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.NRun");
            _runInstance = runType?.GetProperty("Instance", StaticAll);
            _runRoomContainer = runType?.GetField("_roomContainer", InstAll);
            _sceneContainerCurrent = _runRoomContainer?.FieldType.GetProperty("CurrentScene", InstAll);
            _runGlobalUi = runType?.GetProperty("GlobalUi", InstAll);
            _globalUiSubmenuStack = _runGlobalUi?.PropertyType.GetProperty("SubmenuStack", InstAll);
            _capstoneStackInner = _globalUiSubmenuStack?.PropertyType.GetProperty("Stack", InstAll);

            Type? capstoneType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Capstones.NCapstoneContainer");
            _capstoneInstance = capstoneType?.GetProperty("Instance", StaticAll);
            _capstoneCurrent = capstoneType?.GetProperty("CurrentCapstoneScreen", InstAll);

            Type? modalType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer");
            _modalInstance = modalType?.GetProperty("Instance", StaticAll);
            _modalOpen = modalType?.GetProperty("OpenModal", InstAll);

            Type? mapType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen");
            _mapInstance = mapType?.GetProperty("Instance", StaticAll);
            _mapIsOpen = mapType?.GetProperty("IsOpen", InstAll);

            Type? merchantType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom");
            _merchantInstance = merchantType?.GetProperty("Instance", StaticAll);
            _merchantInventory = merchantType?.GetProperty("Inventory", InstAll);
            _inventoryIsOpen = _merchantInventory?.PropertyType.GetProperty("IsOpen", InstAll);

            _gameMainMenu = typeof(NGame).GetProperty("MainMenu", InstAll);
            _mainMenuSubmenuStack = _gameMainMenu?.PropertyType.GetProperty("SubmenuStack", InstAll);
            _submenuPeek = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NSubmenuStack")?.GetMethod("Peek", InstAll, Type.EmptyTypes);
            _inspectCardScreen = typeof(NGame).GetProperty("InspectCardScreen", InstAll);
            _inspectRelicScreen = typeof(NGame).GetProperty("InspectRelicScreen", InstAll);
        }

        public bool InPlayMode(Control hand) => _currentMode?.GetValue(hand)?.ToString() == "Play";

        public bool HolderHovered(Control holder) => _holderHovered == null || (bool)(_holderHovered.GetValue(holder) ?? false);

        public Control? FocusedHolder(Control hand) =>
            _focusedHolder?.GetValue(hand) is Control focused && GodotObject.IsInstanceValid(focused) ? focused : null;

        public void FocusHolder(Control holder)
        {
            if (GodotObject.IsInstanceValid(holder)) _holderOnFocus?.Invoke(holder, null);
        }

        public void UnfocusHolder(Control holder)
        {
            if (GodotObject.IsInstanceValid(holder)) _holderOnUnfocus?.Invoke(holder, null);
        }

        public bool Complete =>
            _roomInstance != null && _roomUi != null && _uiHand != null && _currentCardPlay != null && _cancelAll != null &&
            _activeHolders != null && _playHolder != null && _mouseCardPlayType != null && _playZoneThreshold != null &&
            _targetManagerInstance != null && _isInSelection != null && _holderCardModel != null && _gameInstance != null &&
            _getInspectScreen != null && _cardModelType != null;

        public Control? Hand()
        {
            object? room = _roomInstance!.GetValue(null);
            if (room is not Node node || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return null;
            object? ui = _roomUi!.GetValue(room);
            return ui == null ? null : _uiHand!.GetValue(ui) as Control;
        }

        public object? CurrentCardPlay(Control hand) =>
            _currentCardPlay!.GetValue(hand) is Node play && GodotObject.IsInstanceValid(play) &&
            !play.IsQueuedForDeletion() && play.IsInsideTree() ? play : null;

        public bool IsMouseCardPlay(object play) => _mouseCardPlayType!.IsInstanceOfType(play);

        public Control? PlayHolder(object play) => _playHolder!.GetValue(play) as Control;

        public float? PlayZoneThreshold(object play) => _playZoneThreshold!.GetValue(play) as float?;

        public void NormalizeDragStartY(object play, float viewportHeight)
        {
            if (_dragStartYPosition == null || viewportHeight <= 0f) return;
            if (_dragStartYPosition.GetValue(play) is not float startY) return;
            // NMouseCardPlay.PlayZoneThreshold drops sharply from 50 units of upward drag to as little
            // as 1 unit when a drag starts just below 0.75 * viewportHeight. Clamp that deadband so a
            // small touch movement near the middle of a card does not snap straight into targeting.
            float baseLine = viewportHeight * 0.75f;
            if (startY > baseLine && startY < baseLine + 50f)
                _dragStartYPosition.SetValue(play, baseLine);
        }

        public void CancelAllCardPlay(Control hand) => _cancelAll!.Invoke(hand, null);

        public IList? ActiveHolders(Control hand) => _activeHolders!.GetValue(hand) as IList;

        public object? HolderCardModel(Control holder) => _holderCardModel!.GetValue(holder);

        public bool IsTargetedAttack(Control holder) => HolderCardModel(holder) is { } model &&
            _cardType?.GetValue(model)?.ToString() == "Attack" &&
            _targetType?.GetValue(model)?.ToString() is "AnyEnemy" or "AnyAlly";

        public bool IsTargeting()
        {
            try
            {
                object? manager = _targetManagerInstance!.GetValue(null);
                return manager != null && (bool)(_isInSelection!.GetValue(manager) ?? false);
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }

        public int OverlayCount()
        {
            object? stack = _overlayInstance?.GetValue(null);
            return stack == null ? 0 : (int)(_overlayCount?.GetValue(stack) ?? 0);
        }

        public ScreenState ReadScreenState()
        {
            ulong combatId = NodeId(_roomInstance?.GetValue(null), requireVisible: true);

            ulong runRoomId = 0;
            ulong runSubmenuId = 0;
            object? run = _runInstance?.GetValue(null);
            if (run is GodotObject runObj && GodotObject.IsInstanceValid(runObj))
            {
                if (_runRoomContainer?.GetValue(run) is GodotObject rc && GodotObject.IsInstanceValid(rc))
                    runRoomId = NodeId(_sceneContainerCurrent?.GetValue(rc), requireVisible: false);
                if (_runGlobalUi?.GetValue(run) is GodotObject globalUi && GodotObject.IsInstanceValid(globalUi) &&
                    _globalUiSubmenuStack?.GetValue(globalUi) is GodotObject capstoneStack && GodotObject.IsInstanceValid(capstoneStack) &&
                    _capstoneStackInner?.GetValue(capstoneStack) is GodotObject runStack && GodotObject.IsInstanceValid(runStack))
                    runSubmenuId = NodeId(_submenuPeek?.Invoke(runStack, null), requireVisible: false);
            }

            ulong capstoneId = 0;
            if (_capstoneInstance?.GetValue(null) is GodotObject capstone && GodotObject.IsInstanceValid(capstone))
                capstoneId = NodeId(_capstoneCurrent?.GetValue(capstone), requireVisible: false);

            ulong modalId = 0;
            if (_modalInstance?.GetValue(null) is GodotObject modal && GodotObject.IsInstanceValid(modal))
                modalId = NodeId(_modalOpen?.GetValue(modal), requireVisible: false);

            bool mapOpen = false;
            bool mapVisible = false;
            if (_mapInstance?.GetValue(null) is CanvasItem map && GodotObject.IsInstanceValid(map))
            {
                mapOpen = _mapIsOpen?.GetValue(map) is true;
                mapVisible = map.IsVisibleInTree();
            }

            bool shopOpen = false;
            if (_merchantInstance?.GetValue(null) is GodotObject merchant && GodotObject.IsInstanceValid(merchant) &&
                _merchantInventory?.GetValue(merchant) is GodotObject inv && GodotObject.IsInstanceValid(inv))
                shopOpen = _inventoryIsOpen?.GetValue(inv) is true;

            ulong menuSubmenuId = 0;
            bool inspectCard = false;
            bool inspectRelic = false;
            if (_gameInstance?.GetValue(null) is GodotObject game && GodotObject.IsInstanceValid(game))
            {
                if (_gameMainMenu?.GetValue(game) is GodotObject menu && GodotObject.IsInstanceValid(menu) &&
                    _mainMenuSubmenuStack?.GetValue(menu) is GodotObject menuStack && GodotObject.IsInstanceValid(menuStack))
                    menuSubmenuId = NodeId(_submenuPeek?.Invoke(menuStack, null), requireVisible: false);
                if (_inspectCardScreen?.GetValue(game) is CanvasItem cardScreen && GodotObject.IsInstanceValid(cardScreen))
                    inspectCard = cardScreen.IsVisibleInTree();
                if (_inspectRelicScreen?.GetValue(game) is CanvasItem relicScreen && GodotObject.IsInstanceValid(relicScreen))
                    inspectRelic = relicScreen.IsVisibleInTree();
            }

            return new ScreenState(
                combatId,
                runRoomId,
                OverlayCount(),
                capstoneId,
                modalId,
                mapOpen,
                mapVisible,
                shopOpen,
                menuSubmenuId,
                runSubmenuId,
                inspectCard,
                inspectRelic);
        }

        private static ulong NodeId(object? value, bool requireVisible)
        {
            if (value is not GodotObject obj || !GodotObject.IsInstanceValid(obj)) return 0;
            if (requireVisible && obj is CanvasItem item && !item.IsVisibleInTree()) return 0;
            return obj.GetInstanceId();
        }

        public IList NewCardList() => (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(_cardModelType!))!;

        public bool OpenInspect(IList cards, int index)
        {
            object? game = _gameInstance!.GetValue(null);
            if (game == null) return false;
            object? screen = _getInspectScreen!.Invoke(game, null);
            MethodInfo? open = screen?.GetType().GetMethod("Open", InstAll);
            if (screen == null || open == null) return false;
            open.Invoke(screen, [cards, index, false]);
            return true;
        }
    }
}
