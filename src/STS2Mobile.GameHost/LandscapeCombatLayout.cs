using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Phone-sized landscape combat layout: enlarges creature HP and enemy intent readouts, tucks the fanned hand below the
/// bottom edge so each card shows its cost, title and art (a tap raises one whole; choosing cards from the hand shows them
/// whole), hides the keyboard shortcut numbers above the cards, scales and insets Energy, End Turn, Draw/Discard/Exhaust
/// piles, and character HUD widgets clear of screen corners and the notch, and lifts creatures clear of the hand without
/// colliding with relics. Restores all desktop state before Portrait Mode runs.
/// </summary>
internal sealed class LandscapeCombatLayout
{
    private const float TextScale = 1.4f;

    private readonly Dictionary<Control, CreatureLabel> _labels = new();
    private readonly Dictionary<ulong, CombatDesktopState> _rooms = new();
    private readonly Dictionary<ulong, bool> _handIndexVisible = new();
    private readonly HashSet<ulong> _wiredHolders = new();
    private readonly HandStillness _stillness = new();
    private readonly Dictionary<ulong, Control.MouseFilterEnum> _endTurnFilters = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    // The enemies' intents on the canvas as the last frame drew them, kept clear of a card raised for reading.
    private readonly List<UiRect> _intentRects = new();
    private readonly List<UiRect> _enemyParts = new();
    private CombatReflection? _reflection;
    private bool _enabled;

    public void Track(Node node)
    {
        if (node is not Control label) return;
        bool hp = label is Label && label.Name == "HpLabel" && label.Owner?.GetType().Name == "NHealthBar";
        bool intent = label is RichTextLabel && label.Name == "Value" && label.Owner?.GetType().Name == "NIntent";
        if ((!hp && !intent) || _labels.ContainsKey(label)) return;

        for (Node? parent = label.GetParent(); parent != null; parent = parent.GetParent())
        {
            if (parent.GetType().Name != "NCreature") continue;
            string? side = parent.GetParent()?.Name;
            if (side is not ("EnemyContainer" or "AllyContainer")) return;
            var entry = new CreatureLabel(label, () => Untrack(label));
            _labels.Add(label, entry);
            label.TreeExiting += entry.OnExit;
            if (_enabled) entry.Enlarge();
            return;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        foreach (CreatureLabel entry in _labels.Values)
        {
            if (enabled) entry.Enlarge();
            else entry.Restore();
        }
        if (!enabled)
            RestoreCombatRooms();
    }

    public void OnProcessFrame(SceneTree tree, float relicsBottomY)
    {
        if (!_enabled || SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(tree.Root)) return;
        CombatReflection refl = EnsureReflection();
        if (refl.GetActiveCombatRoom() is not Control room || !GodotObject.IsInstanceValid(room) || !room.IsInsideTree())
            return;

        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        ApplyCombatRoom(room, refl, safe, relicsBottomY, (float)room.GetProcessDeltaTime());
    }

    public void OnFramePreDraw(SceneTree tree)
    {
        if (!_enabled || SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(tree.Root))
            return;
        CombatReflection refl = EnsureReflection();
        if (refl.GetActiveCombatRoom() is not Control room || !GodotObject.IsInstanceValid(room) || !room.IsInsideTree())
            return;

        Control? ui = room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");
        Control? hand = ui?.GetNodeOrNull<Control>("%Hand") ?? ui?.GetNodeOrNull<Control>("Hand");
        if (hand == null) return;

        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        bool hasStar = ui != null && refl.StarCounterField?.GetValue(ui) is CanvasItem star && star.IsVisibleInTree();
        LandscapeCombatHudLayout hud = LandscapeLayoutMath.ComputeCombatHud(safe, hasStar);
        SyncHand(hand, refl, safe, hud);
    }

    public void Detach()
    {
        SetEnabled(false);
        foreach ((Control label, CreatureLabel entry) in _labels)
            label.TreeExiting -= entry.OnExit;
        _labels.Clear();
        _wiredHolders.Clear();
    }

    public void PruneDead()
    {
        var deadRooms = new List<ulong>();
        foreach (ulong id in _rooms.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) deadRooms.Add(id);
        foreach (ulong id in deadRooms) _rooms.Remove(id);

        _wiredHolders.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _hitTargets.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _hitHolders.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        var deadLabels = new List<ulong>();
        foreach (ulong id in _handIndexVisible.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) deadLabels.Add(id);
        foreach (ulong id in deadLabels) _handIndexVisible.Remove(id);
    }

    private void RestoreCombatRooms()
    {
        CombatReflection refl = EnsureReflection();
        RestoreEndTurnFilters();
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        foreach ((ulong id, bool visible) in _handIndexVisible)
            if (GodotObject.InstanceFromId(id) is Label label && GodotObject.IsInstanceValid(label))
                label.Visible = visible;
        _handIndexVisible.Clear();

        foreach ((ulong id, CombatDesktopState state) in _rooms)
        {
            if (GodotObject.InstanceFromId(id) is Control room && GodotObject.IsInstanceValid(room))
                state.Restore(room, refl);
        }
        _rooms.Clear();
    }

    private void ApplyCombatRoom(
        Control room,
        CombatReflection refl,
        LandscapeSafeBounds safe,
        float relicsBottomY,
        float delta)
    {
        ulong roomId = room.GetInstanceId();
        if (!_rooms.TryGetValue(roomId, out CombatDesktopState? state))
        {
            state = CombatDesktopState.Capture(room, refl);
            _rooms[roomId] = state;
        }

        Control? ui = room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");
        bool hasStar = ui != null && refl.StarCounterField?.GetValue(ui) is CanvasItem star && star.IsVisibleInTree();
        LandscapeCombatHudLayout hud = LandscapeLayoutMath.ComputeCombatHud(safe, hasStar);

        Control? hand = null;
        if (ui != null)
        {
            hand = ui.GetNodeOrNull<Control>("%Hand") ?? ui.GetNodeOrNull<Control>("Hand");
            if (hand != null) SyncHand(hand, refl, safe, hud);
            LayoutHud(ui, room, refl, safe, hud, state, delta);
            KeepEndTurnUnlitWhileHolding(ui, hand, refl);
        }

        LiftStageClearOfHand(room, hand, state, safe, hud, relicsBottomY, delta);
    }

    private void LiftStageClearOfHand(
        Control room,
        Control? hand,
        CombatDesktopState state,
        LandscapeSafeBounds safe,
        LandscapeCombatHudLayout hud,
        float relicsBottomY,
        float delta)
    {
        Control? scene = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
        if (scene == null) return;
        Control? ally = scene.GetNodeOrNull<Control>("%AllyContainer") ?? scene.GetNodeOrNull<Control>("AllyContainer");
        Control? enemy = scene.GetNodeOrNull<Control>("%EnemyContainer") ?? scene.GetNodeOrNull<Control>("EnemyContainer");
        if (ally == null && enemy == null) return;

        float handTopY = ComputeRestingHandTopY(hand, safe, hud);
        float highestTop = float.MaxValue;
        float lowestHpBottom = 0f;
        float allyRight = 0f;
        _intentRects.Clear();
        _enemyParts.Clear();

        foreach (Control? group in new[] { ally, enemy })
        {
            if (group == null) continue;
            foreach (Node child in group.GetChildren())
            {
                if (child is not Control creature || !creature.IsVisibleInTree()) continue;
                foreach (Control part in FindStageControls(creature))
                {
                    string typeName = part.GetType().Name;
                    // The health bar's root has no size; the bar itself is its HpBarContainer.
                    Control measured = typeName == "NHealthBar" ? part.GetNodeOrNull<Control>("%HpBarContainer") ?? part : part;
                    Rect2 rect = measured.GetGlobalRect();
                    if (!rect.HasArea()) continue;
                    float unliftedTop = rect.Position.Y + state.AppliedStageLift;
                    float unliftedBottom = rect.End.Y + state.AppliedStageLift;
                    if (group == enemy)
                        _enemyParts.Add(new UiRect(rect.Position.X + state.AppliedEnemyShift, unliftedTop, rect.Size.X, rect.Size.Y));
                    else
                        allyRight = Math.Max(allyRight, rect.End.X);
                    if (typeName == "NIntent" || group == enemy)
                        highestTop = Math.Min(highestTop, unliftedTop);
                    if (typeName == "NIntent")
                        _intentRects.Add(new UiRect(rect.Position.X - 8f, rect.Position.Y - 8f, rect.Size.X + 16f, rect.Size.Y + 16f));
                    if (typeName == "NHealthBar")
                        lowestHpBottom = Math.Max(lowestHpBottom, unliftedBottom);
                }
            }
        }

        float targetLift;
        if (lowestHpBottom > 1f)
        {
            float ceiling = highestTop < float.MaxValue ? highestTop : relicsBottomY + 260f;
            targetLift = LandscapeLayoutMath.ComputeCombatStageLiftForHand(
                lowestHpBottom, handTopY, ceiling, relicsBottomY, hpClearance: 26f, maxLift: 210f, restingGap: 90f, maxDrop: 110f);
        }
        else
        {
            targetLift = highestTop < float.MaxValue
                ? LandscapeLayoutMath.ComputeCombatStageLift(highestTop, relicsBottomY, desiredLift: 84f)
                : 72f;
        }

        // End Turn stands higher than the tucked hand at the right edge, so the right-most enemy can reach under it.
        float lift = targetLift;
        var parts = _enemyParts.Select(p => p with { Y = p.Y - lift }).ToList();
        (float targetShift, float extraLift) = LandscapeLayoutMath.ComputeStageClearOfEndTurn(
            parts, LandscapeLayoutMath.EndTurnRect(hud), allyRight, clearance: 28f, allyGap: 60f);
        if (extraLift > 0f && highestTop < float.MaxValue)
            targetLift = Math.Max(targetLift, Math.Min(targetLift + extraLift, highestTop - (relicsBottomY + 18f)));

        if (!state.StageLiftInitialized || delta >= 0.5f)
        {
            state.AppliedStageLift = targetLift;
            state.AppliedEnemyShift = targetShift;
            state.StageLiftInitialized = true;
        }
        else
        {
            float alpha = 1f - MathF.Exp(-10f * Math.Max(0.001f, delta));
            state.AppliedStageLift = Mathf.Lerp(state.AppliedStageLift, targetLift, alpha);
            state.AppliedEnemyShift = Mathf.Lerp(state.AppliedEnemyShift, targetShift, alpha);
        }

        Vector2 baseCenter = scene.Size * 0.5f;
        Vector2 lifted = new(baseCenter.X, baseCenter.Y - state.AppliedStageLift);
        if (ally != null) ally.Position = lifted;
        if (enemy != null) enemy.Position = lifted with { X = lifted.X - state.AppliedEnemyShift };
    }

    private static float ComputeRestingHandTopY(Control? hand, LandscapeSafeBounds safe, LandscapeCombatHudLayout hud)
    {
        int count = 5;
        if (hand != null && (hand.GetNodeOrNull<Control>("%CardHolderContainer") ?? hand.GetNodeOrNull<Control>("CardHolderContainer")) is { } container)
        {
            int visible = 0;
            foreach (Node child in container.GetChildren())
            {
                if (child is Control holder && !holder.IsQueuedForDeletion() && holder.IsVisibleInTree() &&
                    holder.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder")
                    visible++;
            }
            if (visible > 0) count = visible;
        }

        // The stage always clears the tucked hand: choosing cards from the hand is brief, and moving the creatures for it
        // would make them jump.
        PortraitCardSlot centerSlot = LandscapeLayoutMath.ComputeHandCardSlot(
            count, count / 2, focusedIndex: -1, playable: true, handDisabled: false, tucked: true,
            safe, hud.HandLeft, hud.HandRight, hud.HandBottomY);
        float centerY = safe.CanvasHeight + centerSlot.LocalY;
        return centerY - LandscapeLayoutMath.CardHeight * 0.5f * centerSlot.Scale;
    }

    private static IEnumerable<Control> FindStageControls(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            if (n is Control c && c.IsVisibleInTree() && c.GetType().Name is "NIntent" or "NHealthBar")
                yield return c;
            foreach (Node child in n.GetChildren()) stack.Push(child);
        }
    }

    private void SyncHand(Control hand, CombatReflection refl, LandscapeSafeBounds safe, LandscapeCombatHudLayout hud)
    {
        Control? container = hand.GetNodeOrNull<Control>("%CardHolderContainer") ?? hand.GetNodeOrNull<Control>("CardHolderContainer");
        if (container == null) return;

        bool combatInProgress = refl.IsCombatInProgress();
        if (!combatInProgress) return;
        bool inCardPlay = (bool)(refl.HandInCardPlayProp?.GetValue(hand) ?? false);
        bool isDisabled = (bool)(refl.HandIsDisabledField?.GetValue(hand) ?? false);
        bool tucked = refl.HandCurrentModeProp?.GetValue(hand)?.ToString() is null or "Play";
        object? focusedObj = refl.HandFocusedHolderProp?.GetValue(hand);

        var activeHolders = new List<Control>();
        foreach (Node child in container.GetChildren())
        {
            if (child is Control holder && !holder.IsQueuedForDeletion() &&
                holder.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder")
            {
                WireHolderFocus(holder, hand);
                if ((holder.GetNodeOrNull<Label>("%HandIndex") ?? holder.GetNodeOrNull<Label>("HandIndex")) is { } idxLabel)
                    HideHandIndex(idxLabel);
                if (holder.IsVisibleInTree()) activeHolders.Add(holder);
            }
        }

        Control? draggedHolder = null;
        foreach (Node child in hand.GetChildren())
        {
            if (child is Control holder && !holder.IsQueuedForDeletion() &&
                holder.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder")
            {
                draggedHolder = holder;
                break;
            }
        }

        Node? currentCardPlay = refl.HandCurrentCardPlayField?.GetValue(hand) as Node;
        bool cardPlayQueuedForDeletion = currentCardPlay != null &&
            (!GodotObject.IsInstanceValid(currentCardPlay) || currentCardPlay.IsQueuedForDeletion());
        int rawDraggedIndex = refl.HandDraggedIndexField?.GetValue(hand) is int dragged ? dragged : -1;
        bool holding = PortraitCombatMath.IsUncommittedCardHold(
            inCardPlay, draggedHolder != null, rawDraggedIndex, cardPlayQueuedForDeletion);
        int effectiveCount = PortraitCombatMath.EffectiveCardCount(activeHolders.Count, holding);
        int heldIndex = holding ? Math.Clamp(rawDraggedIndex, 0, activeHolders.Count) : -1;
        if (draggedHolder != null) _stillness.Forget(draggedHolder);

        int focusedIndex = focusedObj is Control focusedControl ? activeHolders.IndexOf(focusedControl) : -1;

        for (int i = 0; i < activeHolders.Count; i++)
        {
            Control holder = activeHolders[i];
            Control? cardNode = refl.CardHolderCardNodeProp?.GetValue(holder) as Control;
            bool playable = !combatInProgress || refl.CanCardPlay(cardNode);

            int slotIndex = PortraitCombatMath.SlotIndexBesideHeldCard(i, heldIndex);
            int slotCount = heldIndex >= 0 ? effectiveCount : activeHolders.Count;
            int focusedSlot = focusedIndex >= 0 ? PortraitCombatMath.SlotIndexBesideHeldCard(focusedIndex, heldIndex) : -1;

            PortraitCardSlot slot = LandscapeLayoutMath.ComputeHandCardSlot(
                slotCount, slotIndex, focusedSlot, playable, isDisabled, tucked,
                safe, hud.HandLeft, hud.HandRight, hud.HandBottomY);

            bool isFocused = focusedIndex == i;
            if (isFocused && tucked && !holding && holder == PhoneTouchCards.RaisedHolder)
                slot = LandscapeLayoutMath.ComputeReadingCardSlot(activeHolders.Count, slot.LocalX, safe, _intentRects);
            var slotPos = new Vector2(slot.LocalX, slot.LocalY);
            var slotScale = new Vector2(slot.Scale, slot.Scale);
            Vector2 currentTargetPos = (Vector2)(refl.HolderTargetPosField?.GetValue(holder) ?? holder.Position);
            Vector2 currentTargetScale = (Vector2)(refl.HolderTargetScaleField?.GetValue(holder) ?? holder.Scale);
            float currentTargetAngle = (float)(refl.HolderTargetAngleField?.GetValue(holder) ?? holder.RotationDegrees);

            bool retargeted = _stillness.RestoreIfRetargeted(
                holder, currentTargetPos, currentTargetScale, currentTargetAngle);
            if (!retargeted && !isFocused)
                _stillness.ClampOvershoot(holder, slotPos, slotScale, slot.AngleDegrees);

            ApplyHolderTargets(holder, refl, slot, isFocused, retargeted);
            _stillness.Record(holder, slotPos, slotScale, slot.AngleDegrees);
        }

        // Keep the hand selection confirm button clear of notch/Home indicator only while selection mode is active and it is onscreen.
        if (hand.GetNodeOrNull<Control>("%SelectModeConfirmButton") is { } confirmBtn &&
            confirmBtn.IsVisibleInTree() &&
            confirmBtn.GetType().GetProperty("IsEnabled")?.GetValue(confirmBtn) is true)
        {
            LandscapeSafeArea.EnsureHitPad(confirmBtn, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            Rect2 rect = confirmBtn.GetGlobalRect();
            if (rect.Position.X < safe.CanvasWidth - 20f && (rect.End.X > safe.Right - 12f || rect.End.Y > safe.Bottom - 10f))
            {
                float dx = Math.Min(0f, (safe.Right - 12f) - rect.End.X);
                float dy = Math.Min(0f, (safe.Bottom - 10f) - rect.End.Y);
                confirmBtn.GlobalPosition += new Vector2(dx, dy);
            }
        }
    }

    // The numbers are the keyboard shortcuts for the cards; a touch screen has no use for them.
    private void HideHandIndex(Label label)
    {
        _handIndexVisible.TryAdd(label.GetInstanceId(), label.Visible);
        if (label.Visible) label.Visible = false;
    }

    private void WireHolderFocus(Control holder, Control hand)
    {
        if (!_wiredHolders.Add(holder.GetInstanceId())) return;
        ulong handId = hand.GetInstanceId();
        Callable relayout = Callable.From((Control _) => RelayoutHandNow(handId));
        // Deferred: a touch press hovers the card and hit-tests it in the same input event, and raising
        // the card first would pull it out from under a finger on the tucked strip.
        uint deferred = (uint)GodotObject.ConnectFlags.Deferred;
        if (holder.HasSignal("HolderFocused")) holder.Connect("HolderFocused", relayout, deferred);
        if (holder.HasSignal("HolderUnfocused")) holder.Connect("HolderUnfocused", relayout, deferred);
    }

    private void RelayoutHandNow(ulong handId)
    {
        if (!_enabled || SafeAreaCanvas.IsPortrait ||
            GodotObject.InstanceFromId(handId) is not Control hand || !GodotObject.IsInstanceValid(hand) ||
            hand.GetWindow() is not { } window)
            return;
        try
        {
            CombatReflection refl = EnsureReflection();
            LandscapeSafeBounds safe = LandscapeSafeArea.Measure(window);
            Control? ui = hand.GetParent() as Control;
            bool hasStar = ui != null && refl.StarCounterField?.GetValue(ui) is CanvasItem star && star.IsVisibleInTree();
            LandscapeCombatHudLayout hud = LandscapeLayoutMath.ComputeCombatHud(safe, hasStar);
            SyncHand(hand, refl, safe, hud);
        }
        catch (Exception error)
        {
            GD.PrintErr("Landscape hand relayout on focus failed: ", error.Message);
        }
    }

    private static void ApplyHolderTargets(
        Control holder, CombatReflection refl, PortraitCardSlot slot, bool isFocused, bool retargeted)
    {
        var targetPos = new Vector2(slot.LocalX, slot.LocalY);
        var targetScale = new Vector2(slot.Scale, slot.Scale);
        Vector2 currentTargetPos = (Vector2)(refl.HolderTargetPosField?.GetValue(holder) ?? holder.Position);
        Vector2 currentTargetScale = (Vector2)(refl.HolderTargetScaleField?.GetValue(holder) ?? holder.Scale);
        float currentTargetAngle = (float)(refl.HolderTargetAngleField?.GetValue(holder) ?? holder.RotationDegrees);

        if (isFocused)
        {
            if (MathF.Abs(holder.Position.Y - targetPos.Y) > 0.5f)
                holder.Position = new Vector2(holder.Position.X, targetPos.Y);
            if (retargeted || (currentTargetPos - targetPos).LengthSquared() > 0.25f)
                refl.HolderSetTargetPosMethod?.Invoke(holder, [targetPos]);
            if (retargeted || MathF.Abs(holder.Scale.X - targetScale.X) > 0.002f || MathF.Abs(currentTargetScale.X - targetScale.X) > 0.002f)
            {
                refl.HolderTargetScaleField?.SetValue(holder, targetScale);
                refl.HolderSetScaleInstantlyMethod?.Invoke(holder, [targetScale]);
            }
            if (retargeted || MathF.Abs(holder.RotationDegrees) > 0.05f || MathF.Abs(currentTargetAngle) > 0.05f)
            {
                refl.HolderTargetAngleField?.SetValue(holder, 0f);
                refl.HolderSetAngleInstantlyMethod?.Invoke(holder, [0f]);
            }
        }
        else
        {
            if (retargeted || (currentTargetPos - targetPos).LengthSquared() > 0.25f)
                refl.HolderSetTargetPosMethod?.Invoke(holder, [targetPos]);
            if (retargeted || MathF.Abs(currentTargetScale.X - targetScale.X) > 0.002f)
                refl.HolderSetTargetScaleMethod?.Invoke(holder, [targetScale]);
            if (retargeted || MathF.Abs(currentTargetAngle - slot.AngleDegrees) > 0.05f)
                refl.HolderSetTargetAngleMethod?.Invoke(holder, [slot.AngleDegrees]);
        }

        if (isFocused) holder.ZIndex = 2;
        else if (holder.ZIndex > 1) holder.ZIndex = 0;
    }

    private void LayoutHud(
        Control ui,
        Control room,
        CombatReflection refl,
        LandscapeSafeBounds safe,
        LandscapeCombatHudLayout hud,
        CombatDesktopState state,
        float delta)
    {
        if ((ui.GetNodeOrNull<Control>("%EnergyCounterContainer") ?? ui.GetNodeOrNull<Control>("EnergyCounterContainer")) is { } energyContainer)
        {
            energyContainer.AnchorLeft = 0f;
            energyContainer.AnchorRight = 0f;
            energyContainer.AnchorTop = 0f;
            energyContainer.AnchorBottom = 0f;
            energyContainer.Position = new Vector2(hud.EnergyX, hud.EnergyY);
            if (refl.EnergyCounterField?.GetValue(ui) is Control energyCounter)
            {
                energyCounter.PivotOffset = new Vector2(64f, 64f);
                energyCounter.Scale = new Vector2(hud.EnergyScale, hud.EnergyScale);
            }
        }

        if (refl.StarCounterField?.GetValue(ui) is Control starCounter && starCounter.IsVisibleInTree())
        {
            starCounter.Scale = new Vector2(hud.StarScale, hud.StarScale);
            if (starCounter.GetParent()?.Name == "CombatUi")
            {
                starCounter.AnchorLeft = 0f;
                starCounter.AnchorRight = 0f;
                starCounter.AnchorTop = 0f;
                starCounter.AnchorBottom = 0f;
                starCounter.Position = new Vector2(hud.StarX, hud.StarY);
            }
        }

        if (refl.FoolCombatUiField?.GetValue(ui) is Control foolUi && foolUi.IsVisibleInTree())
        {
            foolUi.AnchorLeft = 0f;
            foolUi.AnchorRight = 0f;
            foolUi.AnchorTop = 0f;
            foolUi.AnchorBottom = 0f;
            foolUi.Position = new Vector2(hud.FoolX, hud.FoolY);
        }

        if ((ui.GetNodeOrNull<Control>("%EndTurnButton") ?? ui.GetNodeOrNull<Control>("EndTurnButton")) is { } endTurn)
        {
            endTurn.PivotOffset = new Vector2(110f, 45f);
            endTurn.Scale = new Vector2(hud.EndTurnScale, hud.EndTurnScale);
            LandscapeSafeArea.EnsureHitPad(endTurn, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);

            if (refl.EndTurnPosTweenField?.GetValue(endTurn) is Tween posTween)
            {
                if (posTween.IsRunning()) posTween.Kill();
                refl.EndTurnPosTweenField.SetValue(endTurn, null);
            }

            int btnState = Convert.ToInt32(refl.EndTurnStateField?.GetValue(endTurn) ?? 2);
            bool hidden = btnState == 2;
            var target = new Vector2(hidden ? hud.EndTurnHideX : hud.EndTurnShowX, hud.EndTurnShowY);
            if (!state.EndTurnInitialized || delta >= 0.5f)
            {
                endTurn.Position = target;
                state.EndTurnInitialized = true;
            }
            else
            {
                float a = 1f - MathF.Exp(-14f * Math.Max(0.001f, delta));
                endTurn.Position = new Vector2(Mathf.Lerp(endTurn.Position.X, target.X, a), target.Y);
            }
        }

        if ((ui.GetNodeOrNull<Control>("%PingButton") ?? ui.GetNodeOrNull<Control>("PingButton")) is { } pingBtn && pingBtn.Visible)
        {
            if (refl.PingPosTweenField?.GetValue(pingBtn) is Tween pingTween)
            {
                if (pingTween.IsRunning()) pingTween.Kill();
                refl.PingPosTweenField.SetValue(pingBtn, null);
            }
            int pingState = Convert.ToInt32(refl.PingStateField?.GetValue(pingBtn) ?? 2);
            bool pingHidden = pingState == 2;
            pingBtn.Position = new Vector2(pingHidden ? hud.PingHideX : hud.PingShowX, hud.PingShowY);
            LandscapeSafeArea.EnsureHitPad(pingBtn, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
        }

        if ((room.GetNodeOrNull<Control>("%ProceedButton") ?? room.GetNodeOrNull<Control>("ProceedButton")) is { } proceedBtn)
        {
            LandscapeSafeArea.EnsureHitPad(proceedBtn, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            bool enabled = (bool)(refl.ButtonIsEnabledProp?.GetValue(proceedBtn) ?? false);
            if (enabled)
            {
                if (refl.ProceedAnimTweenField?.GetValue(proceedBtn) is Tween procTween && procTween.IsRunning())
                {
                    procTween.Kill();
                    refl.ProceedAnimTweenField.SetValue(proceedBtn, null);
                }
                float procW = Math.Max(200f, proceedBtn.Size.X);
                float targetX = safe.Right - procW - 22f;
                float targetY = Math.Min(proceedBtn.Position.Y, safe.Bottom - proceedBtn.Size.Y - 18f);
                if (delta >= 0.5f) proceedBtn.Position = new Vector2(targetX, targetY);
                else
                {
                    float a = 1f - MathF.Exp(-12f * Math.Max(0.001f, delta));
                    proceedBtn.Position = new Vector2(Mathf.Lerp(proceedBtn.Position.X, targetX, a), targetY);
                }
            }
        }

        if ((ui.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui.GetNodeOrNull<Control>("CombatPileContainer")) is { } pileContainer)
        {
            if ((pileContainer.GetNodeOrNull<Control>("%DrawPile") ?? pileContainer.GetNodeOrNull<Control>("DrawPile")) is { } drawPile)
                LayoutPile(drawPile, refl, new Vector2(hud.DrawShowX, hud.DrawShowY), new Vector2(hud.DrawHideX, hud.DrawHideY), hud.PileScale);
            if ((pileContainer.GetNodeOrNull<Control>("%DiscardPile") ?? pileContainer.GetNodeOrNull<Control>("DiscardPile")) is { } discardPile)
                LayoutPile(discardPile, refl, new Vector2(hud.DiscardShowX, hud.DiscardShowY), new Vector2(hud.DiscardHideX, hud.DiscardHideY), hud.PileScale);
            if ((pileContainer.GetNodeOrNull<Control>("%ExhaustPile") ?? pileContainer.GetNodeOrNull<Control>("ExhaustPile")) is { } exhaustPile)
                LayoutPile(exhaustPile, refl, new Vector2(hud.ExhaustShowX, hud.ExhaustShowY), new Vector2(hud.ExhaustHideX, hud.ExhaustShowY), hud.PileScale);
        }
    }

    private void LayoutPile(Control pile, CombatReflection refl, Vector2 showPos, Vector2 hidePos, float scale)
    {
        pile.PivotOffset = new Vector2(40f, 40f);
        pile.Scale = new Vector2(scale, scale);
        LandscapeSafeArea.EnsureHitPad(pile, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);

        refl.PileShowPosField?.SetValue(pile, showPos);
        refl.PileHidePosField?.SetValue(pile, hidePos);

        if (refl.PilePosTweenField?.GetValue(pile) is Tween tween && tween.IsRunning())
            return;
        if (pile.Visible && refl.IsCombatInProgress())
            pile.Position = showPos;
    }

    private void KeepEndTurnUnlitWhileHolding(Control ui, Control? hand, CombatReflection refl)
    {
        if ((ui.GetNodeOrNull<Control>("%EndTurnButton") ?? ui.GetNodeOrNull<Control>("EndTurnButton")) is not { } endTurn)
            return;
        bool holding = hand != null && (bool)(refl.HandInCardPlayProp?.GetValue(hand) ?? false);
        ulong id = endTurn.GetInstanceId();
        if (holding)
        {
            if (endTurn.MouseFilter != Control.MouseFilterEnum.Ignore)
            {
                _endTurnFilters[id] = endTurn.MouseFilter;
                endTurn.MouseFilter = Control.MouseFilterEnum.Ignore;
            }
        }
        else if (_endTurnFilters.Remove(id, out Control.MouseFilterEnum filter))
        {
            endTurn.MouseFilter = filter;
        }
    }

    private void RestoreEndTurnFilters()
    {
        foreach ((ulong id, Control.MouseFilterEnum filter) in _endTurnFilters)
            if (GodotObject.InstanceFromId(id) is Control endTurn && GodotObject.IsInstanceValid(endTurn))
                endTurn.MouseFilter = filter;
        _endTurnFilters.Clear();
    }

    private void Untrack(Control label)
    {
        if (!_labels.Remove(label, out CreatureLabel? entry)) return;
        label.TreeExiting -= entry.OnExit;
        if (_enabled) entry.Restore();
    }

    private CombatReflection EnsureReflection() => _reflection ??= new CombatReflection(typeof(NGame).Assembly);

    private sealed class CreatureLabel(Control label, Action onExit)
    {
        public Action OnExit { get; } = onExit;

        private Vector2 _scale;
        private int _fontSize;
        private bool _hadFontOverride;

        public void Enlarge()
        {
            if (label is Label hp)
            {
                _hadFontOverride = hp.HasThemeFontSizeOverride("font_size");
                _fontSize = hp.GetThemeFontSize("font_size");
                hp.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(_fontSize * TextScale));
            }
            else
            {
                _scale = label.Scale;
                label.Scale = _scale * TextScale;
            }
        }

        public void Restore()
        {
            if (label is Label hp)
            {
                if (_hadFontOverride) hp.AddThemeFontSizeOverride("font_size", _fontSize);
                else hp.RemoveThemeFontSizeOverride("font_size");
            }
            else label.Scale = _scale;
        }
    }

    private sealed class CombatDesktopState
    {
        public bool EndTurnInitialized;
        public bool StageLiftInitialized;
        public float AppliedStageLift;
        public float AppliedEnemyShift;

        private readonly float _energyAnchorTop, _energyAnchorBottom, _energyOffLeft, _energyOffTop, _energyOffRight, _energyOffBottom;
        private readonly Vector2 _energyScale, _starScale, _starPos, _foolPos;
        private readonly Vector2 _drawScale, _discardScale, _exhaustScale;

        private CombatDesktopState(
            float energyAnchorTop, float energyAnchorBottom, float energyOffLeft, float energyOffTop, float energyOffRight, float energyOffBottom,
            Vector2 energyScale, Vector2 starScale, Vector2 starPos, Vector2 foolPos,
            Vector2 drawScale, Vector2 discardScale, Vector2 exhaustScale)
        {
            _energyAnchorTop = energyAnchorTop;
            _energyAnchorBottom = energyAnchorBottom;
            _energyOffLeft = energyOffLeft;
            _energyOffTop = energyOffTop;
            _energyOffRight = energyOffRight;
            _energyOffBottom = energyOffBottom;
            _energyScale = energyScale;
            _starScale = starScale;
            _starPos = starPos;
            _foolPos = foolPos;
            _drawScale = drawScale;
            _discardScale = discardScale;
            _exhaustScale = exhaustScale;
        }

        public static CombatDesktopState Capture(Control room, CombatReflection refl)
        {
            Control? ui = room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");
            Control? energyCont = ui?.GetNodeOrNull<Control>("%EnergyCounterContainer") ?? ui?.GetNodeOrNull<Control>("EnergyCounterContainer");
            Control? energy = ui != null ? refl.EnergyCounterField?.GetValue(ui) as Control : null;
            Control? star = ui != null ? refl.StarCounterField?.GetValue(ui) as Control : null;
            Control? fool = ui != null ? refl.FoolCombatUiField?.GetValue(ui) as Control : null;
            Control? piles = ui?.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui?.GetNodeOrNull<Control>("CombatPileContainer");
            Control? draw = piles?.GetNodeOrNull<Control>("%DrawPile") ?? piles?.GetNodeOrNull<Control>("DrawPile");
            Control? discard = piles?.GetNodeOrNull<Control>("%DiscardPile") ?? piles?.GetNodeOrNull<Control>("DiscardPile");
            Control? exhaust = piles?.GetNodeOrNull<Control>("%ExhaustPile") ?? piles?.GetNodeOrNull<Control>("ExhaustPile");

            return new CombatDesktopState(
                energyCont?.AnchorTop ?? 1f,
                energyCont?.AnchorBottom ?? 1f,
                energyCont?.OffsetLeft ?? 100f,
                energyCont?.OffsetTop ?? -252f,
                energyCont?.OffsetRight ?? 100f,
                energyCont?.OffsetBottom ?? -252f,
                energy?.Scale ?? Vector2.One,
                star?.Scale ?? new Vector2(0.8f, 0.8f),
                star?.Position ?? Vector2.Zero,
                fool?.Position ?? Vector2.Zero,
                draw?.Scale ?? Vector2.One,
                discard?.Scale ?? Vector2.One,
                exhaust?.Scale ?? Vector2.One);
        }

        public void Restore(Control room, CombatReflection refl)
        {
            Control? scene = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
            if (scene != null)
            {
                if ((scene.GetNodeOrNull<Control>("%AllyContainer") ?? scene.GetNodeOrNull<Control>("AllyContainer")) is { } ally)
                    ally.Position = scene.Size * 0.5f;
                if ((scene.GetNodeOrNull<Control>("%EnemyContainer") ?? scene.GetNodeOrNull<Control>("EnemyContainer")) is { } enemy)
                    enemy.Position = scene.Size * 0.5f;
            }

            Control? ui = room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");
            if (ui != null)
            {
                if ((ui.GetNodeOrNull<Control>("%EnergyCounterContainer") ?? ui.GetNodeOrNull<Control>("EnergyCounterContainer")) is { } energyCont)
                {
                    energyCont.AnchorLeft = 0f;
                    energyCont.AnchorRight = 0f;
                    energyCont.AnchorTop = _energyAnchorTop;
                    energyCont.AnchorBottom = _energyAnchorBottom;
                    energyCont.OffsetLeft = _energyOffLeft;
                    energyCont.OffsetTop = _energyOffTop;
                    energyCont.OffsetRight = _energyOffRight;
                    energyCont.OffsetBottom = _energyOffBottom;
                }
                if (refl.EnergyCounterField?.GetValue(ui) is Control energy) energy.Scale = _energyScale;
                if (refl.StarCounterField?.GetValue(ui) is Control star)
                {
                    star.Scale = _starScale;
                    star.Position = _starPos;
                }
                if (refl.FoolCombatUiField?.GetValue(ui) is Control fool) fool.Position = _foolPos;

                if ((ui.GetNodeOrNull<Control>("%EndTurnButton") ?? ui.GetNodeOrNull<Control>("EndTurnButton")) is { } endTurn)
                {
                    endTurn.Scale = Vector2.One;
                    int btnState = Convert.ToInt32(refl.EndTurnStateField?.GetValue(endTurn) ?? 2);
                    PropertyInfo? posProp = btnState == 2 ? refl.EndTurnHidePosProp : refl.EndTurnShowPosProp;
                    if (posProp?.GetValue(endTurn) is Vector2 landscapePos) endTurn.Position = landscapePos;
                }

                if ((ui.GetNodeOrNull<Control>("%PingButton") ?? ui.GetNodeOrNull<Control>("PingButton")) is { } pingBtn)
                {
                    int pState = Convert.ToInt32(refl.PingStateField?.GetValue(pingBtn) ?? 2);
                    PropertyInfo? pPos = pState == 2 ? refl.PingHidePosProp : refl.PingShowPosProp;
                    if (pPos?.GetValue(pingBtn) is Vector2 lp) pingBtn.Position = lp;
                }

                if ((ui.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui.GetNodeOrNull<Control>("CombatPileContainer")) is { } piles)
                {
                    Vector2 vpSize = room.GetViewportRect().Size;
                    if ((piles.GetNodeOrNull<Control>("%DrawPile") ?? piles.GetNodeOrNull<Control>("DrawPile")) is { } draw)
                    {
                        draw.Scale = _drawScale;
                        Vector2 show = new(15f, vpSize.Y - 95f);
                        refl.PileShowPosField?.SetValue(draw, show);
                        refl.PileHidePosField?.SetValue(draw, show + new Vector2(-150f, 100f));
                        if (draw.Visible) draw.Position = show;
                    }
                    if ((piles.GetNodeOrNull<Control>("%DiscardPile") ?? piles.GetNodeOrNull<Control>("DiscardPile")) is { } discard)
                    {
                        discard.Scale = _discardScale;
                        Vector2 show = new(vpSize.X - 94f, vpSize.Y - 95f);
                        refl.PileShowPosField?.SetValue(discard, show);
                        refl.PileHidePosField?.SetValue(discard, show + new Vector2(150f, 100f));
                        if (discard.Visible) discard.Position = show;
                    }
                    if ((piles.GetNodeOrNull<Control>("%ExhaustPile") ?? piles.GetNodeOrNull<Control>("ExhaustPile")) is { } exhaust)
                    {
                        exhaust.Scale = _exhaustScale;
                        refl.ExhaustSetAnimPositionsMethod?.Invoke(exhaust, null);
                        if (exhaust.Visible && refl.PileShowPosField?.GetValue(exhaust) is Vector2 show) exhaust.Position = show;
                    }
                }

                if ((ui.GetNodeOrNull<Control>("%Hand") ?? ui.GetNodeOrNull<Control>("Hand")) is { } hand)
                    refl.HandForceRefreshMethod?.Invoke(hand, null);
            }

            if ((room.GetNodeOrNull<Control>("%ProceedButton") ?? room.GetNodeOrNull<Control>("ProceedButton")) is { } proceedBtn)
            {
                bool enabled = (bool)(refl.ButtonIsEnabledProp?.GetValue(proceedBtn) ?? false);
                PropertyInfo? prop = enabled ? refl.ProceedShowPosProp : refl.ProceedHidePosProp;
                if (prop?.GetValue(proceedBtn) is Vector2 p) proceedBtn.Position = p;
            }
        }
    }
}
