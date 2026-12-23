using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Touch selects a card reward for inspection. Choose activates the selected holder through its normal signal, and a press on
/// bare screen (no card or button) lets the selection go.
/// </summary>
internal sealed class PhoneCardRewardChoice
{
    private const string ScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardSelectionScreen";
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string InspectScreensNamespace = "MegaCrit.Sts2.Core.Nodes.Screens.InspectScreens";
    private static readonly Type? Clickable = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl");

    private readonly Dictionary<ulong, ScreenState> _screens = new();
    private readonly Dictionary<ulong, Callable> _wiredHitboxes = new();
    private readonly FieldInfo? _source;
    private readonly FieldInfo? _currentPressedAction;
    private readonly FieldInfo? _options;
    private readonly FieldInfo? _isHovered;
    private readonly FieldInfo? _isClickable;
    private bool _failed;

    private sealed class ScreenState
    {
        public int Selected = -1;
        public ulong SelectedHolder;
        public Control? Choose;
        public bool AllowMouseHover;
        public bool PressSeen;
        public bool TipPressed;
    }

    /// <summary>Leaves landscape alone: drops outlines, clears selections and removes the Choose button.</summary>
    public void Suspend()
    {
        if (_failed) return;
        foreach ((ulong id, ScreenState state) in _screens)
        {
            ClearSelection(state);
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen))
                ClearRowOutlines(screen);
            if (state.Choose is { } choose && GodotObject.IsInstanceValid(choose)) choose.QueueFree();
            state.Choose = null;
            state.AllowMouseHover = false;
            state.PressSeen = false;
        }
    }

    public bool HasVisibleScreen
    {
        get
        {
            foreach (ulong id in _screens.Keys)
                if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) &&
                    screen.IsInsideTree() && screen.IsVisibleInTree())
                    return true;
            return false;
        }
    }

    /// <summary>The selected card's index on a screen, or -1 (for the proof runs).</summary>
    public static int SelectedIndex(Control screen) => Instance?._screens.TryGetValue(screen.GetInstanceId(), out ScreenState? s) == true ? s.Selected : -1;

    /// <summary>Card reward screens and hitboxes registered for touch.</summary>
    public static int TrackedForProof() => Instance == null ? 0 : Instance._screens.Count + Instance._wiredHitboxes.Count;

    internal static PhoneCardRewardChoice? Instance { get; private set; }

    internal event Action<ulong>? TouchPressed;

    /// <summary>The option a card holder on the screen shows, or -1 (for the proof runs).</summary>
    public static int OptionIndexOf(Control screen, Control holder) => Instance?.IndexOfHolder(screen, holder.GetInstanceId()) ?? -1;

    public PhoneCardRewardChoice()
    {
        Instance = this;
        Assembly sts2 = typeof(NGame).Assembly;
        Type? screenType = sts2.GetType(ScreenTypeName);
        _source = screenType?.GetField("_completionSource", InstAll);
        _options = screenType?.GetField("_options", InstAll);
        Type? holder = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder");
        _isHovered = holder?.GetField("_isHovered", InstAll);
        _isClickable = holder?.GetField("_isClickable", InstAll);
        _currentPressedAction = holder?.GetField("_currentPressedAction", InstAll);
        if (_source?.FieldType != typeof(TaskCompletionSource<int?>) || _currentPressedAction == null ||
            _options == null || !PhoneChooseButton.Available)
        {
            _failed = true;
            GD.PrintErr("Phone card reward choice: the game's card reward screen changed; one tap takes a card as in the game.");
        }
    }

    public void OnNodeAdded(Node node)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || node is not Control screen || node.GetType().FullName != ScreenTypeName) return;
        ulong id = screen.GetInstanceId();
        if (_screens.ContainsKey(id)) return;
        var state = new ScreenState();
        _screens[id] = state;
        screen.TreeExiting += () =>
        {
            ClearSelection(state);
            ClearRowOutlines(screen);
            _screens.Remove(id);
        };
        // Add Choose before AfterOverlayOpened slides the alternatives row in so Skip does not shift mid-tween.
        if (screen.IsNodeReady())
        {
            TryEnsureChooseButton(screen, state);
        }
        else
        {
            screen.Connect(Node.SignalName.Ready, Callable.From(() =>
            {
                if (!_failed && SafeAreaCanvas.IsPortrait && GodotObject.IsInstanceValid(screen) && screen.IsInsideTree())
                    TryEnsureChooseButton(screen, state);
            }), (uint)GodotObject.ConnectFlags.OneShot);
        }
    }

    private void TryEnsureChooseButton(Control screen, ScreenState state)
    {
        try
        {
            EnsureChooseButton(screen, state);
        }
        catch (Exception error)
        {
            _failed = true;
            GD.PrintErr("Phone card reward choice: turned off after an error: ", error);
        }
    }

    public void OnWindowInput(InputEvent input)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || _screens.Count == 0) return;
        if (input.Device != InputEvent.DeviceIdEmulation &&
            (input is InputEventMouseButton || input is InputEventMouseMotion motion && motion.Relative != Vector2.Zero))
        {
            foreach (ScreenState state in _screens.Values) state.AllowMouseHover = true;
        }
        if (input is InputEventScreenTouch { Pressed: true })
        {
            foreach (ScreenState state in _screens.Values)
                if (state.Selected < 0) state.AllowMouseHover = false;
        }
        // A holder receives MousePressed before the matching screen touch can reach the window.
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse)
        {
            foreach (ScreenState state in _screens.Values)
            {
                state.TipPressed = mouse.Device == InputEvent.DeviceIdEmulation && PressedTip(state.SelectedHolder, mouse.Position);
                state.PressSeen = !state.TipPressed;
            }
        }
    }

    private static bool PressedTip(ulong holderId, Vector2 position)
    {
        if (holderId == 0 || GodotObject.InstanceFromId(holderId) is not Control holder || !holder.IsInsideTree()) return false;
        Vector2 point = holder.GetWindow().GetFinalTransform().AffineInverse() * position;
        foreach (Rect2 tip in PhoneChoiceConfirm.VisibleTipRects(holderId))
            if (tip.HasPoint(point)) return true;
        return false;
    }

    public void OnProcessFrame()
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || _screens.Count == 0) return;
        try
        {
            List<ulong>? dead = null;
            foreach ((ulong id, ScreenState state) in _screens)
            {
                if (GodotObject.InstanceFromId(id) is not Control screen || !GodotObject.IsInstanceValid(screen))
                {
                    (dead ??= new List<ulong>()).Add(id);
                    continue;
                }
                if (screen.IsInsideTree()) Step(screen, state);
            }
            if (dead != null) foreach (ulong id in dead) _screens.Remove(id);
        }
        catch (Exception error)
        {
            _failed = true;
            GD.PrintErr("Phone card reward choice: turned off after an error: ", error);
        }
    }

    private void Step(Control screen, ScreenState state)
    {
        EnsureChooseButton(screen, state);
        WireCardPresses(screen);
        bool pressed = state.PressSeen;
        state.PressSeen = false;
        bool awaiting = AwaitingChoice(screen);
        if (!awaiting)
        {
            ClearSelection(state);
            ClearRowOutlines(screen);
            RefreshChoose(state, awaiting: false);
            return;
        }
        if (pressed && state.Selected >= 0 && screen.GetNodeOrNull<Control>("UI/CardRow") is { } row && PressedBareScreen(screen, [row]))
            ClearSelection(state);
        if (state.Selected < 0 && !state.AllowMouseHover)
            ClearStaleHover(screen);

        // New cards (a reroll), a card gone, or a card not yet clickable: the selection goes with them.
        if (state.Selected >= 0 && !(GodotObject.InstanceFromId(state.SelectedHolder) is Control holder &&
                GodotObject.IsInstanceValid(holder) && !holder.IsQueuedForDeletion() && holder.IsInsideTree() &&
                IsHolderClickable(holder) && IndexOfHolder(screen, state.SelectedHolder) == state.Selected))
            ClearSelection(state);

        // Pooled card holders can return from NodePool with stale children or outlines from an earlier screen;
        // enforce that only the active selected card keeps an outline while awaiting a choice.
        EnforceSingleOutline(screen, state.Selected >= 0 ? state.SelectedHolder : 0);
        RefreshChoose(state, awaiting: true);
    }

    /// <summary>
    /// Whether the last press landed on bare screen: not inside one of <paramref name="items"/>, not on any button (Choose, Skip,
    /// peek, reroll, the top bar) and not on an inspect screen showing an item large. Asked in the frame step after the press, once
    /// the viewport has handled it and hovers the control under the finger. A press that reaches only the backdrop behind
    /// <paramref name="scope"/> (the treasure room lets presses through) is bare too.
    /// </summary>
    internal static bool PressedBareScreen(Control scope, IEnumerable<Control> items)
    {
        Control? under = scope.GetViewport()?.GuiGetHoveredControl();
        if (under == null) return true;
        foreach (Control item in items)
            if (GodotObject.IsInstanceValid(item) && (item == under || item.IsAncestorOf(under))) return false;
        for (Node? node = under; node != null; node = node.GetParent())
            if (node is BaseButton || Clickable?.IsInstanceOfType(node) == true ||
                node.GetType().Namespace == InspectScreensNamespace || node.GetType().Name == "NInspectCardScreen") return false;
        return true;
    }

    private static void ClearRowOutlines(Control screen)
    {
        if (!GodotObject.IsInstanceValid(screen) || screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row) return;
        foreach (Node child in row.GetChildren())
            PhoneTouchStyle.RemoveOutline(child);
    }

    private static void EnforceSingleOutline(Control screen, ulong selectedHolderId)
    {
        if (screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row) return;
        foreach (Node child in row.GetChildren())
        {
            if (child.GetInstanceId() != selectedHolderId)
                PhoneTouchStyle.RemoveOutline(child);
        }
    }

    private bool IsHolderClickable(Control holder) =>
        _isClickable == null || _isClickable.GetValue(holder) is not false;

    private void ClearStaleHover(Control screen)
    {
        if (_isHovered == null || screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row) return;
        foreach (Node child in row.GetChildren())
        {
            if (child is not Control holder || holder.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) continue;
            if (_isHovered.GetValue(holder) is true)
                hitbox.EmitSignal("Unfocused", hitbox);
        }
    }

    /// <summary>
    /// A press on a card selects it. Selecting takes nothing, so it need not wait for the release, and under touch the release
    /// does not reach the card (the game's own take-on-release never fires for a still tap). The
    /// press also hovers that card, and only that card, for the game's enlarged look.
    /// </summary>
    private void WireCardPresses(Control screen)
    {
        if (screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row) return;
        ulong screenId = screen.GetInstanceId();
        foreach (Node child in row.GetChildren())
        {
            if (child is not Control holder || holder.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) continue;
            ulong hitboxId = hitbox.GetInstanceId();
            if (_wiredHitboxes.ContainsKey(hitboxId)) continue;
            ulong holderId = holder.GetInstanceId();
            Callable onPressed = Callable.From((InputEvent e) => OnCardPressed(screenId, row, holderId, e));
            if (hitbox.Connect("MousePressed", onPressed) != Error.Ok) continue;
            _wiredHitboxes[hitboxId] = onPressed;
            // Card holders are pooled via NodePool: strip any outline and disconnect before the holder returns to the pool.
            hitbox.Connect(Node.SignalName.TreeExiting, Callable.From(() => UnwireHitbox(hitboxId, holderId)), (uint)GodotObject.ConnectFlags.OneShot);
        }
    }

    private void UnwireHitbox(ulong hitboxId, ulong holderId)
    {
        PhoneTouchStyle.RemoveOutline(GodotObject.InstanceFromId(holderId) as Node, exiting: true);
        if (!_wiredHitboxes.Remove(hitboxId, out Callable onPressed)) return;
        if (GodotObject.InstanceFromId(hitboxId) is Control hitbox && GodotObject.IsInstanceValid(hitbox) &&
            hitbox.IsConnected("MousePressed", onPressed))
            hitbox.Disconnect("MousePressed", onPressed);
    }

    private void OnCardPressed(ulong screenId, Control row, ulong holderId, InputEvent e)
    {
        if (!SafeAreaCanvas.IsPortrait || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } ||
            e.Device != InputEvent.DeviceIdEmulation || !GodotObject.IsInstanceValid(row)) return;
        if (GodotObject.InstanceFromId(holderId) is not Control pressedHolder || !GodotObject.IsInstanceValid(pressedHolder)) return;
        _currentPressedAction!.SetValue(pressedHolder, null);
        if (!_screens.TryGetValue(screenId, out ScreenState? state) || state.TipPressed) return;
        if (GodotObject.InstanceFromId(screenId) is not Control screen || !GodotObject.IsInstanceValid(screen)) return;
        if (!AwaitingChoice(screen) || !IsHolderClickable(pressedHolder)) return;
        TouchPressed?.Invoke(holderId);
        if (_isHovered != null)
        {
            foreach (Node child in row.GetChildren())
            {
                if (child is not Control holder || holder.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) continue;
                bool hovered = _isHovered.GetValue(holder) is true;
                bool pressed = holder.GetInstanceId() == holderId;
                if (pressed && !hovered) hitbox.EmitSignal("Focused", hitbox);
                else if (!pressed && hovered) hitbox.EmitSignal("Unfocused", hitbox);
            }
        }
        int index = IndexOfHolder(screen, holderId);
        if (index < 0 || index == state.Selected) return;
        ClearSelection(state);
        ClearRowOutlines(screen);
        state.Selected = index;
        state.SelectedHolder = holderId;
        PhoneTouchStyle.SetOutline(pressedHolder, PhoneTouchStyle.MakeCardOutline());
        PhoneHaptics.Selection();
    }

    /// <summary>
    /// The option a card holder shows, as the game counts it (its <c>_options</c>, matched by card). Not the holder's place in
    /// the row: the game moves a hovered card to the end of the row so it draws on top.
    /// </summary>
    private int IndexOfHolder(Control screen, ulong holderId)
    {
        if (GodotObject.InstanceFromId(holderId) is not Control holder || !GodotObject.IsInstanceValid(holder)) return -1;
        object? card = holder.GetType().GetProperty("CardModel", InstAll)?.GetValue(holder);
        if (card == null || _options!.GetValue(screen) is not IList options) return -1;
        for (int i = 0; i < options.Count; i++)
            if (ReferenceEquals(options[i]?.GetType().GetProperty("Card", InstAll)?.GetValue(options[i]), card)) return i;
        return -1;
    }

    private bool AwaitingChoice(Control screen) => _source!.GetValue(screen) is TaskCompletionSource<int?> { Task.IsCompleted: false };

    private void OnChoosePressed(ulong screenId)
    {
        if (!SafeAreaCanvas.IsPortrait || !_screens.TryGetValue(screenId, out ScreenState? state) || state.Selected < 0) return;
        if (GodotObject.InstanceFromId(screenId) is not Control screen || !AwaitingChoice(screen)) return;
        if (GodotObject.InstanceFromId(state.SelectedHolder) is not Control holder || holder.IsQueuedForDeletion() ||
            IndexOfHolder(screen, state.SelectedHolder) != state.Selected) return;
        PhoneHaptics.PrimaryTap();
        ClearSelection(state);
        holder.EmitSignal("Pressed", holder);
    }

    private static void ClearSelection(ScreenState state)
    {
        PhoneTouchStyle.RemoveOutline(GodotObject.InstanceFromId(state.SelectedHolder) as Node);
        state.Selected = -1;
        state.SelectedHolder = 0;
    }

    private void EnsureChooseButton(Control screen, ScreenState state)
    {
        if (state.Choose != null && GodotObject.IsInstanceValid(state.Choose)) return;
        if (screen.GetNodeOrNull<Control>("UI/RewardAlternatives") is not { } alternatives) return;
        ulong screenId = screen.GetInstanceId();
        if (PhoneChooseButton.Add(alternatives, () => OnChoosePressed(screenId)) is not { } choose) return;
        state.Choose = choose;
        GD.Print($"Phone card reward choice: Choose button added to {alternatives.GetType().Name} ({alternatives.GetChildCount()} buttons).");
    }

    private void RefreshChoose(ScreenState state, bool awaiting)
    {
        if (state.Choose is not { } choose || !GodotObject.IsInstanceValid(choose)) return;
        PhoneChooseButton.SetEnabled(choose, awaiting && state.Selected >= 0);
    }
}
