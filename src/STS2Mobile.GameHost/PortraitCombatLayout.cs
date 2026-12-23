using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Portrait-mode combat room layout: the hand (<c>NPlayerHand</c>) fanned in two rows when it holds more cards than one row
/// fits, corner piles, and unplayable cards drawn darker. Captures initial desktop layout before any portrait edit so toggling Portrait Mode
/// off mid-fight restores the original landscape combat layout. The End Turn and pile buttons are 44 points
/// across, and each creature's health display and intents are drawn at one size on the canvas so their text is 11 points.
/// </summary>
internal sealed class PortraitCombatLayout
{
    public const string CombatRoomTypeName = "MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom";

    private static readonly Color PlayableHighlightColor = new(
        PortraitCombatMath.PlayableHighlightRgba.R,
        PortraitCombatMath.PlayableHighlightRgba.G,
        PortraitCombatMath.PlayableHighlightRgba.B,
        PortraitCombatMath.PlayableHighlightRgba.A);

    private static readonly Color UnaffordableCostColor = new(
        PortraitCombatMath.UnaffordableCostRgba.R,
        PortraitCombatMath.UnaffordableCostRgba.G,
        PortraitCombatMath.UnaffordableCostRgba.B,
        PortraitCombatMath.UnaffordableCostRgba.A);

    private static readonly HashSet<string> SkippedCardBodyChildren = new(StringComparer.Ordinal)
    {
        "Shadow",
        "Highlight",
        "EnergyIcon",
        "StarIcon",
        "CardVfxContainer",
        "CardSparkles",
    };

    // Text: draw the health display and intents at fixed canvas sizes independent of creature scale so HP, block,
    // names, intents, and power stacks stay readable on a phone across both single and multi-enemy encounters.
    private const float StateDisplayCanvasScale = 1.48f;
    private const float IntentCanvasScale = 1.62f;
    private const int PowerAmountFontSize = 28;
    private const float OrderBadgeLocalWidth = 23f;
    private const float OrderBadgeWideLocalWidth = 28f;
    private const float OrderBadgeLocalHeight = 22f;
    private const float OrderBadgeCanvasGap = 4f;

    /// <summary>What an enemy's intents take above its head at <see cref="IntentCanvasScale"/> (64 units each, and a gap).</summary>
    private const float IntentBandHeight = 64f * IntentCanvasScale + 14f;

    // A lone enemy may use the stage from just right of the player to the canvas's edge, kept a
    // fifth of the width from the player (PortraitCombatMath.EnemyStageLeft), never left of this. With enemies on both sides the player stands in the middle and keeps this much either side of it.
    private const float LoneEnemyLeft = 360f;
    private const float SurroundedPlayerHalf = 160f;
    private const float SurroundedSideGap = 100f;

    private const float MinHealthBarWidth = 170f;
    private const float MinNameplateWidth = 280f;
    private const float StageSideMargin = 8f;
    private const float PowerIconPitch = 48f;

    private readonly Dictionary<ulong, CombatRoomState> _rooms = new();
    private readonly Dictionary<ulong, CreatureDesktopState> _creatures = new();
    private readonly Dictionary<ulong, int> _enlargedFonts = new();
    private readonly Dictionary<ulong, bool> _handIndexVisible = new();
    private readonly Dictionary<ulong, Dictionary<ulong, Color>> _dimmedCardChildren = new();
    private readonly HashSet<ulong> _boostedHighlights = new();
    private readonly HashSet<ulong> _wiredHolders = new();
    private readonly HandStillness _stillness = new();
    private readonly Dictionary<ulong, Control.MouseFilterEnum> _endTurnFilters = new();
    private readonly Dictionary<ulong, (Vector2 Position, Vector2 Scale)> _bossArmOriginals = new();
    private readonly Dictionary<ulong, BossArmFit> _bossArmFits = new();
    private readonly CombatReadouts _readouts = new();
    private readonly Dictionary<ulong, Transform2D> _drawnHand = new();
    private Node? _liftedAttackPlay;
    private float _lastStageTopY = PortraitBands.RunContentTop;
    private float _canvasWidth = SafeAreaCanvas.PortraitWidth;
    private float _lastCanvasHeight = SafeAreaCanvas.MinPortraitHeight;
    private CombatReflection? _reflection;

    private const string KaiserCrabBackgroundTypeName = "MegaCrit.Sts2.Core.Nodes.Vfx.Backgrounds.NKaiserCrabBossBackground";

    public void OnProcessFrame(SceneTree tree, float capHeight, float? stageTopY = null)
    {
        if (!SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(tree.Root))
            return;

        CombatReflection refl = EnsureReflection();
        Node? activeRoom = refl.GetActiveCombatRoom();
        if (activeRoom is not Control roomControl || !GodotObject.IsInstanceValid(roomControl) || !roomControl.IsInsideTree())
            return;

        float canvasHeight = Math.Max(tree.Root.GetVisibleRect().Size.Y, SafeAreaCanvas.MinPortraitHeight);
        float delta = (float)roomControl.GetProcessDeltaTime();
        ApplyCombatRoomPortrait(roomControl, refl, capHeight, stageTopY ?? capHeight + PortraitBands.RunContentTop, canvasHeight, delta);
    }

    /// <summary>
    /// Runs right before rendering on every portrait frame so any <c>NPlayerHand.RefreshLayout</c> triggered after
    /// <see cref="OnProcessFrame"/> (non-targeted card plays, card draws, async removals, or touch cancels) is restored
    /// and retargeted to portrait slots before the frame is drawn.
    /// </summary>
    public void OnFramePreDraw(SceneTree tree)
    {
        if (!SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(tree.Root))
            return;

        CombatReflection refl = EnsureReflection();
        Node? activeRoom = refl.GetActiveCombatRoom();
        if (activeRoom is not Control roomControl || !GodotObject.IsInstanceValid(roomControl) || !roomControl.IsInsideTree())
            return;

        Control? ui = roomControl.GetNodeOrNull<Control>("%CombatUi") ?? roomControl.GetNodeOrNull<Control>("CombatUi");
        Control? hand = ui?.GetNodeOrNull<Control>("%Hand") ?? ui?.GetNodeOrNull<Control>("Hand");
        float canvasHeight = Math.Max(tree.Root.GetVisibleRect().Size.Y, SafeAreaCanvas.MinPortraitHeight);
        float safeBottomInset = SafeBottomInset(roomControl, canvasHeight);
        _lastCanvasHeight = canvasHeight;
        if (_rooms.TryGetValue(roomControl.GetInstanceId(), out CombatRoomState? state) && state.ProceedTarget is { } proceedTarget &&
            ProceedButton(roomControl) is { } proceed && proceed.IsVisibleInTree())
            ProceedButtonSlide.Step(proceed, proceedTarget, (float)roomControl.GetProcessDeltaTime());
        SyncHandAndPlayabilityPortrait(hand, refl, safeBottomInset, beforeDraw: true);
        Rect2 inset = tree.Root.GetVisibleRect().Grow(-6f);
        foreach (var creature in _creatures.Values) creature.FitReticle(inset);
    }

    private static Control? ProceedButton(Control room) =>
        room.GetNodeOrNull<Control>("%ProceedButton") ?? room.GetNodeOrNull<Control>("ProceedButton");

    public void ApplyRoomImmediate(Control roomControl, float capHeight, float canvasHeight, float? stageTopY = null)
    {
        CombatReflection refl = EnsureReflection();
        ApplyCombatRoomPortrait(roomControl, refl, capHeight, stageTopY ?? capHeight + PortraitBands.RunContentTop, canvasHeight, delta: 1f);
    }

    public void RestoreLandscape()
    {
        CombatReflection refl = EnsureReflection();

        if (_liftedAttackPlay is { } play && GodotObject.IsInstanceValid(play) && play.IsInsideTree() &&
            !play.IsQueuedForDeletion() && refl.CardPlayHolderProp?.GetValue(play) is Control held && GodotObject.IsInstanceValid(held))
        {
            held.Call("BeginDrag");
            if (PhoneTouchCards.IsTargeting) play.Call("CenterCard");
        }
        _liftedAttackPlay = null;
        _drawnHand.Clear();
        RestoreAllDimmedCards(refl);
        RestoreEndTurnFilters();
        RestoreBackgroundBosses();

        foreach ((ulong labelId, int fontSize) in _enlargedFonts)
        {
            if (GodotObject.InstanceFromId(labelId) is Label label && GodotObject.IsInstanceValid(label))
                label.AddThemeFontSizeOverride("font_size", fontSize);
        }
        _enlargedFonts.Clear();

        foreach ((ulong labelId, bool visible) in _handIndexVisible)
        {
            if (GodotObject.InstanceFromId(labelId) is Label label && GodotObject.IsInstanceValid(label))
                label.Visible = visible;
        }
        _handIndexVisible.Clear();
        _readouts.Restore();

        foreach ((ulong creatureId, CreatureDesktopState state) in _creatures)
        {
            if (GodotObject.InstanceFromId(creatureId) is Control creature && GodotObject.IsInstanceValid(creature))
                state.Restore(creature, refl);
        }
        _creatures.Clear();

        foreach ((ulong roomId, CombatRoomState roomState) in _rooms)
        {
            if (GodotObject.InstanceFromId(roomId) is Control room && GodotObject.IsInstanceValid(room))
                roomState.Restore(room, refl);
        }
        _rooms.Clear();
    }

    public void PruneDead()
    {
        _readouts.PruneDead();
        var dead = new List<ulong>();
        foreach (ulong id in _rooms.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _rooms.Remove(id);

        dead.Clear();
        foreach (ulong id in _creatures.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _creatures.Remove(id);

        dead.Clear();
        foreach (ulong id in _dimmedCardChildren.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _dimmedCardChildren.Remove(id);

        dead.Clear();
        foreach (ulong id in _wiredHolders)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _wiredHolders.Remove(id);

        dead.Clear();
        foreach (ulong id in _boostedHighlights)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _boostedHighlights.Remove(id);

        dead.Clear();
        foreach (ulong id in _enlargedFonts.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _enlargedFonts.Remove(id);

        dead.Clear();
        foreach (ulong id in _handIndexVisible.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _handIndexVisible.Remove(id);

        dead.Clear();
        foreach (ulong id in _endTurnFilters.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _endTurnFilters.Remove(id);

        dead.Clear();
        foreach (ulong id in _bossArmOriginals.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _bossArmOriginals.Remove(id);

        dead.Clear();
        foreach (ulong id in _bossArmFits.Keys)
            if (!GodotObject.IsInstanceIdValid(id)) dead.Add(id);
        foreach (ulong id in dead) _bossArmFits.Remove(id);
    }

    /// <summary>
    /// Sets a label's font size up to <paramref name="fontSize"/>, keeping the size it had so landscape gets it back.
    /// For labels the game does not size itself (auto size off): it would put its own size back on the next text change.
    /// </summary>
    private void EnlargeLabelFont(Label? label, int fontSize)
    {
        if (label == null || !GodotObject.IsInstanceValid(label)) return;
        int current = label.GetThemeFontSize("font_size");
        if (current >= fontSize) return;
        _enlargedFonts.TryAdd(label.GetInstanceId(), current);
        label.AddThemeFontSizeOverride("font_size", fontSize);
    }

    private void ApplyCombatRoomPortrait(
        Control room,
        CombatReflection refl,
        float capHeight,
        float stageTopY,
        float canvasHeight,
        float delta)
    {
        ulong roomId = room.GetInstanceId();
        if (!_rooms.TryGetValue(roomId, out CombatRoomState? state))
        {
            state = CombatRoomState.Capture(room, refl);
            _rooms[roomId] = state;
        }

        Control? ui = room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");
        if (ui != null)
        {
            ui.AnchorLeft = 0f;
            ui.AnchorTop = 0f;
            ui.AnchorRight = 1f;
            ui.AnchorBottom = 1f;
            ui.OffsetLeft = 0f;
            ui.OffsetTop = 0f;
            ui.OffsetRight = 0f;
            ui.OffsetBottom = 0f;
        }

        float safeBottomInset = SafeBottomInset(room, canvasHeight);
        _canvasWidth = room.GetViewportRect().Size.X;
        _lastStageTopY = stageTopY;
        _lastCanvasHeight = canvasHeight;
        Control? hand = ui?.GetNodeOrNull<Control>("%Hand") ?? ui?.GetNodeOrNull<Control>("Hand");
        SyncHandAndPlayabilityPortrait(hand, refl, safeBottomInset);
        bool hasStarCounter = ui != null && refl.StarCounterField?.GetValue(ui) is CanvasItem starItem && starItem.IsVisibleInTree();
        PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(canvasHeight, hasStarCounter, safeBottomInset, _canvasWidth);
        if (ui != null)
        {
            LayoutCombatHudPortrait(ui, room, refl, hud, state, delta);
            KeepEndTurnUnlitWhileHolding(ui, hand, refl);
        }

        float alpha = delta >= 0.5f ? 1f : 1f - MathF.Exp(-14f * Math.Max(0.001f, delta));
        LayoutCombatStagePortrait(room, refl, state, capHeight, stageTopY, hud.HudTopY, canvasHeight, alpha);
    }

    private static float EaseTowards(ref float? value, float target, float alpha)
    {
        float next = value.HasValue ? Mathf.Lerp(value.Value, target, alpha) : target;
        value = MathF.Abs(next - target) < 0.5f ? target : next;
        return value.Value;
    }

    /// <summary>
    /// In portrait End Turn sits in the hand's band, so a card carried toward an enemy passes
    /// over it, and the button would light up (its hover: brighter, its label red, the playable cards flashed) as if letting go
    /// there would end the turn, which it never does while a card is held. While a card is held the button takes no pointer, so
    /// it cannot light; its filter is put back as soon as the card is played or put back, and when portrait is left.
    /// </summary>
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
        {
            if (GodotObject.InstanceFromId(id) is Control endTurn && GodotObject.IsInstanceValid(endTurn))
                endTurn.MouseFilter = filter;
        }
        _endTurnFilters.Clear();
    }

    private static float SafeBottomInset(Control node, float canvasHeight)
    {
        if (node.GetWindow() is not { } window) return 0f;
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = node.GetViewportRect().Intersection(window.GetFinalTransform().AffineInverse() * display);
        return safe.HasArea() ? Math.Max(0f, canvasHeight - safe.End.Y) : 0f;
    }

    private void SyncHandAndPlayabilityPortrait(Control? hand, CombatReflection refl, float safeBottomInset, bool beforeDraw = false)
    {
        if (hand == null)
            return;

        Control? container = hand.GetNodeOrNull<Control>("%CardHolderContainer") ?? hand.GetNodeOrNull<Control>("CardHolderContainer");
        if (container == null)
            return;

        float extraBottomLift = PortraitCombatMath.ExtraBottomLift(safeBottomInset);
        bool combatInProgress = refl.IsCombatInProgress();
        bool inCardPlay = (bool)(refl.HandInCardPlayProp?.GetValue(hand) ?? false);
        bool isDisabled = (bool)(refl.HandIsDisabledField?.GetValue(hand) ?? false);
        bool inPlayMode = refl.HandCurrentModeProp?.GetValue(hand)?.ToString() is null or "Play";
        // Keep the horizontal slide beside Peek, above either hand layout.
        if (hand.GetNodeOrNull<Control>("%SelectModeConfirmButton") is { } confirm && confirm.IsVisibleInTree())
        {
            float y = (_lastCanvasHeight - confirm.Size.Y) * 0.5f;
            if (Math.Abs(confirm.GlobalPosition.Y - y) > 0.5f)
                confirm.GlobalPosition = new Vector2(confirm.GlobalPosition.X, y);
        }
        object? focusedObj = refl.HandFocusedHolderProp?.GetValue(hand);

        var activeHolders = new List<Control>();
        var allHoldersInHand = new List<Control>();
        foreach (Node child in container.GetChildren())
        {
            if (child is Control holder && !holder.IsQueuedForDeletion() &&
                holder.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder")
            {
                allHoldersInHand.Add(holder);
                if (holder.IsVisibleInTree())
                    activeHolders.Add(holder);
            }
        }

        Node? currentCardPlay = refl.HandCurrentCardPlayField?.GetValue(hand) as Node;
        bool cardPlayQueuedForDeletion = currentCardPlay != null &&
            (!GodotObject.IsInstanceValid(currentCardPlay) || currentCardPlay.IsQueuedForDeletion());
        // A previously queued card can still be a child of the hand when the next drag starts.
        Control? draggedHolder = currentCardPlay != null && !cardPlayQueuedForDeletion &&
            refl.CardPlayHolderProp?.GetValue(currentCardPlay) is Control held && GodotObject.IsInstanceValid(held) &&
            held.GetParent() == hand ? held : null;
        int rawDraggedIndex = refl.HandDraggedIndexField?.GetValue(hand) is int dragged ? dragged : -1;
        bool holding = PortraitCombatMath.IsUncommittedCardHold(
            inCardPlay,
            draggedHolder != null,
            rawDraggedIndex,
            cardPlayQueuedForDeletion);
        int effectiveCount = PortraitCombatMath.EffectiveCardCount(activeHolders.Count, holding);
        bool twoRows = PortraitCombatMath.UsesTwoCardRows(effectiveCount);
        // A held card keeps its slot empty, so the rest of the hand stays still: every touch picks a card up, and closing the gap
        // then opening it again when the card goes back would make the whole hand bounce.
        int heldIndex = holding ? Math.Clamp(rawDraggedIndex, 0, activeHolders.Count) : -1;
        if (draggedHolder != null)
            _stillness.Forget(draggedHolder);

        int focusedIndex = -1;
        if (focusedObj is Control focusedControl)
            focusedIndex = activeHolders.IndexOf(focusedControl);

        var activeDimmedCardIds = new HashSet<ulong>();

        float hudTopY = PortraitCombatMath.ComputeHudLayout(
            _lastCanvasHeight, hasStarCounter: false, safeBottomInset, _canvasWidth).HudTopY;

        foreach (Control holder in allHoldersInHand)
        {
            WireHolderFocus(holder, hand);
            if ((holder.GetNodeOrNull<Label>("%HandIndex") ?? holder.GetNodeOrNull<Label>("HandIndex")) is { } idxLabel)
                HideHandIndex(idxLabel);
        }

        // The game reparents the picked card and starts moving it to the pointer before the next draw.
        bool recordHand = beforeDraw && !holding;
        if (recordHand) _drawnHand.Clear();
        Control? raised = inPlayMode && !holding && focusedIndex >= 0 && activeHolders[focusedIndex] == PhoneTouchCards.RaisedHolder
            ? activeHolders[focusedIndex] : null;
        float points = raised == null ? 0f : (float)SafeAreaCanvas.ShortEdgePoints();
        RichTextLabel? rules = null;
        if (raised != null && points is > 0f and < LandscapeLayoutMath.DesktopShortEdgePoints &&
            PortraitCombatMath.UseBottomRow(_lastCanvasHeight) && refl.CardHolderCardNodeProp?.GetValue(raised) is Control readingCard)
            rules = readingCard.GetNodeOrNull<RichTextLabel>("%DescriptionLabel");
        int rulesFont = _readouts.FitReadingRules(rules, _canvasWidth, points);
        for (int i = 0; i < activeHolders.Count; i++)
        {
            Control holder = activeHolders[i];
            Control? cardNode = refl.CardHolderCardNodeProp?.GetValue(holder) as Control;
            bool playable = !combatInProgress || refl.CanCardPlay(cardNode);

            int slotIndex = PortraitCombatMath.SlotIndexBesideHeldCard(i, heldIndex);
            PortraitCardSlot slot = PortraitCombatMath.ComputeHandCardSlot(
                heldIndex >= 0 ? effectiveCount : activeHolders.Count,
                slotIndex,
                focusedIndex >= 0 ? PortraitCombatMath.SlotIndexBesideHeldCard(focusedIndex, heldIndex) : -1,
                playable,
                isDisabled,
                forceTwoRows: twoRows,
                extraBottomLift: extraBottomLift,
                canvasWidth: _canvasWidth,
                canvasHeight: _lastCanvasHeight);

            bool isFocused = focusedIndex == i;
            if (holder == raised)
            {
                slot = PortraitCombatMath.ComputePortraitReadingCardSlot(
                    slot.LocalX, _lastStageTopY, hudTopY, _lastCanvasHeight, _readouts.Intents, _canvasWidth, _readouts.Counters,
                    points, rulesFont);
            }
            var slotPosition = new Vector2(slot.LocalX, slot.LocalY);
            var slotScale = new Vector2(slot.Scale, slot.Scale);
            Vector2 currentTargetPos = (Vector2)(refl.HolderTargetPosField?.GetValue(holder) ?? holder.Position);
            Vector2 currentTargetScale = (Vector2)(refl.HolderTargetScaleField?.GetValue(holder) ?? holder.Scale);
            float currentTargetAngle = (float)(refl.HolderTargetAngleField?.GetValue(holder) ?? holder.RotationDegrees);

            bool retargeted = _stillness.RestoreIfRetargeted(
                holder,
                currentTargetPos,
                currentTargetScale,
                currentTargetAngle);
            if (!retargeted && !isFocused)
                _stillness.ClampOvershoot(holder, slotPosition, slotScale, slot.AngleDegrees);
            ApplyHolderTargets(holder, refl, slot, isFocused, retargeted);
            _stillness.Record(holder, slotPosition, slotScale, slot.AngleDegrees);
            if (recordHand) _drawnHand[holder.GetInstanceId()] = holder.GetTransform();

            if (cardNode != null)
            {
                ApplyCardPlayabilityVisuals(holder, cardNode, refl, combatInProgress, playable, activeDimmedCardIds);
            }
        }

        if (draggedHolder != null && refl.CardHolderCardNodeProp?.GetValue(draggedHolder) is Control draggedCard)
        {
            // Keep a dragged card at full brightness while held/targeted so art and preview numbers read clearly.
            RestoreSingleCardVisuals(draggedCard, refl);
        }

        if (holding && currentCardPlay != null && draggedHolder != null &&
            PhoneTouchCards.TargetedAttackDrag(draggedHolder, currentCardPlay) is float upwardDrag)
        {
            _liftedAttackPlay = currentCardPlay;
            LiftAttack(draggedHolder, container, refl, effectiveCount, heldIndex, extraBottomLift, upwardDrag);
        }
        else if (beforeDraw)
            _liftedAttackPlay = null;

        // Undim any previously dimmed card that left the active unplayable hand set (played, discarded, pooled, or now affordable).
        if (_dimmedCardChildren.Count > 0)
        {
            var restoreIds = new List<ulong>();
            foreach (ulong cardId in _dimmedCardChildren.Keys)
            {
                if (!activeDimmedCardIds.Contains(cardId))
                    restoreIds.Add(cardId);
            }
            foreach (ulong cardId in restoreIds)
            {
                if (GodotObject.InstanceFromId(cardId) is Control card && GodotObject.IsInstanceValid(card))
                    RestoreSingleCardVisuals(card, refl);
                else
                    _dimmedCardChildren.Remove(cardId);
            }
        }
    }

    private void LiftAttack(Control holder, Control container, CombatReflection refl, int count, int index,
        float extraBottomLift, float upwardDrag)
    {
        if (!_drawnHand.TryGetValue(holder.GetInstanceId(), out Transform2D pose))
        {
            PortraitCardSlot slot = PortraitCombatMath.ComputeHandCardSlot(count, index, -1,
                playable: true, handDisabled: false, extraBottomLift: extraBottomLift, canvasWidth: _canvasWidth,
                canvasHeight: _lastCanvasHeight);
            pose = new Transform2D(Mathf.DegToRad(slot.AngleDegrees), Vector2.One * slot.Scale, 0f,
                new Vector2(slot.LocalX, slot.LocalY));
            _drawnHand[holder.GetInstanceId()] = pose;
        }
        pose.Origin += Vector2.Up * PortraitCombatMath.TargetedAttackLift(upwardDrag);
        Transform2D local = holder.GetParentControl().GetGlobalTransformWithCanvas().AffineInverse() *
            container.GetGlobalTransformWithCanvas() * pose;
        holder.Position = local.Origin;
        holder.Rotation = local.Rotation;
        holder.Scale = local.Scale;

        // The arrow reads the holder during processing, before the next draw.
        if (refl.HolderTargetPosField?.GetValue(holder) is Vector2 target && !target.IsEqualApprox(local.Origin))
            refl.HolderSetTargetPosMethod?.Invoke(holder, [local.Origin]);

        // On cancel the game puts the holder back in its container and immediately starts a desktop layout tween.
        _stillness.Record(holder, pose.Origin, pose.Scale, Mathf.RadToDeg(pose.Rotation), pose);
    }

    /// <summary>
    /// Under a finger the hover and the press come in one event. Hovering a card runs the game's desktop hand
    /// layout at once (<c>NPlayerHand.RefreshLayout</c>), which in portrait drops the focused card about 330 units, out from
    /// under the finger, so the press would pick the card beside it or nothing. Connected after the hand's own handler, this puts
    /// the portrait layout back in the same moment, before the press is delivered.
    /// </summary>
    private void WireHolderFocus(Control holder, Control hand)
    {
        if (!_wiredHolders.Add(holder.GetInstanceId())) return;
        ulong handId = hand.GetInstanceId();
        Callable relayout = Callable.From((Control _) => RelayoutHandNow(handId));
        if (holder.HasSignal("HolderFocused")) holder.Connect("HolderFocused", relayout);
        if (holder.HasSignal("HolderUnfocused")) holder.Connect("HolderUnfocused", relayout);
    }

    // Keyboard shortcut numbers have no use on a touch screen.
    private void HideHandIndex(Label label)
    {
        _handIndexVisible.TryAdd(label.GetInstanceId(), label.Visible);
        if (label.Visible) label.Visible = false;
    }

    private void RelayoutHandNow(ulong handId)
    {
        if (!SafeAreaCanvas.IsPortrait || GodotObject.InstanceFromId(handId) is not Control hand || !GodotObject.IsInstanceValid(hand))
            return;
        try
        {
            float canvasHeight = hand.GetWindow() is { } window
                ? Math.Max(window.GetVisibleRect().Size.Y, SafeAreaCanvas.MinPortraitHeight)
                : SafeAreaCanvas.MinPortraitHeight;
            float safeBottomInset = SafeBottomInset(hand, canvasHeight);
            _lastCanvasHeight = canvasHeight;
            SyncHandAndPlayabilityPortrait(hand, EnsureReflection(), safeBottomInset);
        }
        catch (Exception error)
        {
            GD.PrintErr("Portrait hand relayout on focus failed: ", error.Message);
        }
    }

    private static void ApplyHolderTargets(Control holder, CombatReflection refl, PortraitCardSlot slot, bool isFocused, bool retargeted)
    {
        var targetPos = new Vector2(slot.LocalX, slot.LocalY);
        var targetScale = new Vector2(slot.Scale, slot.Scale);

        Vector2 currentTargetPos = (Vector2)(refl.HolderTargetPosField?.GetValue(holder) ?? holder.Position);
        Vector2 currentTargetScale = (Vector2)(refl.HolderTargetScaleField?.GetValue(holder) ?? holder.Scale);
        float currentTargetAngle = (float)(refl.HolderTargetAngleField?.GetValue(holder) ?? holder.RotationDegrees);

        if (isFocused)
        {
            // The focused card snaps to its spot (the game's own focus layout snaps it elsewhere first), so it stays under a finger.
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

        if (isFocused)
            holder.ZIndex = 3;
        else if (holder.ZIndex > 1)
            holder.ZIndex = 0;
    }

    private void ApplyCardPlayabilityVisuals(
        Control holder,
        Control cardNode,
        CombatReflection refl,
        bool combatInProgress,
        bool playable,
        HashSet<ulong> activeDimmedCardIds)
    {
        ulong cardId = cardNode.GetInstanceId();
        Control? body = refl.CardBodyProp?.GetValue(cardNode) as Control ?? cardNode.GetNodeOrNull<Control>("%CardContainer");
        Control? highlight = refl.CardHighlightProp?.GetValue(cardNode) as Control ?? body?.GetNodeOrNull<Control>("Highlight");

        if (!combatInProgress || playable)
        {
            RestoreSingleCardVisuals(cardNode, refl);
            if (combatInProgress && highlight != null)
            {
                bool glowGold = (bool)(refl.HolderGlowGoldProp?.GetValue(holder) ?? false);
                bool glowRed = (bool)(refl.HolderGlowRedProp?.GetValue(holder) ?? false);
                if (!glowGold && !glowRed)
                    highlight.Modulate = PlayableHighlightColor;

                if (highlight.Material is ShaderMaterial mat)
                {
                    Tween? tween = refl.HighlightTweenField?.GetValue(highlight) as Tween;
                    if (tween == null || !tween.IsRunning())
                    {
                        mat.SetShaderParameter("width", 0.095f);
                        _boostedHighlights.Add(highlight.GetInstanceId());
                    }
                }
            }
            return;
        }

        activeDimmedCardIds.Add(cardId);
        if (body != null)
        {
            if (!_dimmedCardChildren.TryGetValue(cardId, out Dictionary<ulong, Color>? saved))
            {
                saved = new Dictionary<ulong, Color>();
                _dimmedCardChildren[cardId] = saved;
            }

            float dim = PortraitCombatMath.UnplayableBodyBrightness;
            foreach (Node child in body.GetChildren())
            {
                if (child is not CanvasItem item || SkippedCardBodyChildren.Contains(item.Name.ToString()))
                    continue;
                ulong childId = item.GetInstanceId();
                if (!saved.TryGetValue(childId, out Color orig))
                {
                    orig = item.Modulate;
                    saved[childId] = orig;
                }
                item.Modulate = new Color(orig.R * dim, orig.G * dim, orig.B * dim, orig.A);
            }
        }

        // Keep energy and star icons at 100% brightness and sharpen unaffordable red cost digits (#FF5252).
        if (body?.GetNodeOrNull<CanvasItem>("EnergyIcon") is { } energyIcon)
            energyIcon.Modulate = Colors.White;
        if (body?.GetNodeOrNull<CanvasItem>("StarIcon") is { } starIcon)
            starIcon.Modulate = Colors.White;

        if (refl.CardEnergyLabelField?.GetValue(cardNode) is Control energyLabel)
        {
            CanvasItem? slashIcon = refl.CardUnplayableEnergyIconField?.GetValue(cardNode) as CanvasItem;
            bool hasNonResourceSlash = slashIcon != null && slashIcon.Visible;
            if (!hasNonResourceSlash && energyLabel.HasThemeColorOverride("font_color"))
            {
                Color c = energyLabel.GetThemeColor("font_color");
                if (c.R > 0.85f && c.G < 0.45f)
                    energyLabel.AddThemeColorOverride("font_color", UnaffordableCostColor);
            }
        }
    }

    private void RestoreSingleCardVisuals(Control cardNode, CombatReflection refl)
    {
        ulong cardId = cardNode.GetInstanceId();
        if (_dimmedCardChildren.TryGetValue(cardId, out Dictionary<ulong, Color>? saved))
        {
            foreach ((ulong childId, Color orig) in saved)
            {
                if (GodotObject.InstanceFromId(childId) is CanvasItem item && GodotObject.IsInstanceValid(item))
                    item.Modulate = orig;
            }
            _dimmedCardChildren.Remove(cardId);
        }

        if ((refl.CardHighlightProp?.GetValue(cardNode) as Control) is { } highlight &&
            _boostedHighlights.Remove(highlight.GetInstanceId()) &&
            highlight.Material is ShaderMaterial mat)
        {
            float current = mat.GetShaderParameter("width").AsSingle();
            if (current > 0.08f)
                mat.SetShaderParameter("width", 0.075f);
        }
    }

    private void RestoreAllDimmedCards(CombatReflection refl)
    {
        foreach ((ulong cardId, Dictionary<ulong, Color> saved) in _dimmedCardChildren)
        {
            foreach ((ulong childId, Color orig) in saved)
            {
                if (GodotObject.InstanceFromId(childId) is CanvasItem item && GodotObject.IsInstanceValid(item))
                    item.Modulate = orig;
            }
            if (GodotObject.InstanceFromId(cardId) is Control card && GodotObject.IsInstanceValid(card) &&
                refl.CardDisplayingPileProp?.GetValue(card) is { } pileEnum)
            {
                refl.CardUpdateEnergyCostMethod?.Invoke(card, [pileEnum]);
            }
        }
        _dimmedCardChildren.Clear();

        foreach (ulong hlId in _boostedHighlights)
        {
            if (GodotObject.InstanceFromId(hlId) is Control hl && GodotObject.IsInstanceValid(hl) && hl.Material is ShaderMaterial mat)
            {
                float current = mat.GetShaderParameter("width").AsSingle();
                if (current > 0.08f)
                    mat.SetShaderParameter("width", 0.075f);
                if (MathF.Abs(hl.Modulate.R - PlayableHighlightColor.R) < 0.02f)
                    hl.Modulate = new Color(0.298f, 0.980f, 1.0f, hl.Modulate.A);
            }
        }
        _boostedHighlights.Clear();
    }

    private void LayoutCombatHudPortrait(
        Control ui,
        Control room,
        CombatReflection refl,
        PortraitHudLayout hud,
        CombatRoomState state,
        float delta)
    {
        if ((ui.GetNodeOrNull<Control>("%EnergyCounterContainer") ?? ui.GetNodeOrNull<Control>("EnergyCounterContainer")) is { } energyContainer)
        {
            energyContainer.AnchorLeft = 0f;
            energyContainer.AnchorRight = 0f;
            energyContainer.AnchorTop = 0f;
            energyContainer.AnchorBottom = 0f;
            Vector2 energyPos = new(hud.EnergyContainerX, hud.EnergyContainerY);
            energyContainer.Position = energyPos;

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
            else
            {
                // Reparented under _energyCounter during NCombatUi.Activate.
                starCounter.Position = new Vector2(108f, 4f);
            }
        }

        if (refl.FoolCombatUiField?.GetValue(ui) is Control foolUi && foolUi.IsVisibleInTree())
        {
            foolUi.AnchorLeft = 0f;
            foolUi.AnchorRight = 0f;
            foolUi.AnchorTop = 0f;
            foolUi.AnchorBottom = 0f;
            foolUi.Scale = new Vector2(0.72f, 0.72f);
            float foolY = PortraitCombatMath.UseBottomRow(_lastCanvasHeight)
                ? _lastStageTopY + 12f
                : hud.HudTopY - 190f;
            foolUi.Position = new Vector2(14f, foolY);
        }

        // End Turn button: kill desktop ShowPos/HidePos tween and glide horizontally from right edge of the HUD row above the hand.
        float endTurnShowX = hud.EndTurnShowX;
        float endTurnLeftEdge = endTurnShowX + 110f * (1f - hud.EndTurnScale);
        if ((ui.GetNodeOrNull<Control>("%EndTurnButton") ?? ui.GetNodeOrNull<Control>("EndTurnButton")) is { } endTurn)
        {
            endTurn.PivotOffset = new Vector2(110f, 45f);
            endTurn.Scale = new Vector2(hud.EndTurnScale, hud.EndTurnScale);

            if (refl.EndTurnPosTweenField?.GetValue(endTurn) is Tween posTween)
            {
                if (posTween.IsRunning()) posTween.Kill();
                refl.EndTurnPosTweenField.SetValue(endTurn, null);
            }

            int btnState = Convert.ToInt32(refl.EndTurnStateField?.GetValue(endTurn) ?? 2);
            bool hidden = btnState == 2;
            Vector2 targetEndTurn = new(hidden ? hud.EndTurnHideX : endTurnShowX, hud.EndTurnShowY);
            if (!state.EndTurnInitialized || delta >= 0.5f)
            {
                endTurn.Position = targetEndTurn;
                state.EndTurnInitialized = true;
            }
            else
            {
                float a = 1f - MathF.Exp(-14f * Math.Max(0.001f, delta));
                endTurn.Position = new Vector2(Mathf.Lerp(endTurn.Position.X, targetEndTurn.X, a), targetEndTurn.Y);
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
            pingBtn.Scale = new Vector2(0.85f, 0.85f);
            // 150 by 70 about its centre (75, 35): its right edge stops short of the End Turn button, and its touch area
            // reaches 40 units above and below the picture (44 points tall, the picture stays as it was).
            float pingShowX = endTurnLeftEdge - 8f - 75f * (1f + 0.85f);
            pingBtn.Position = new Vector2(pingHidden ? _canvasWidth + 60f : pingShowX, hud.EndTurnShowY + 10f);
            PhoneHitArea.Grow(pingBtn, 0f, 40f, 0f, 40f);
        }

        if (ProceedButton(room) is { } proceedBtn)
        {
            state.ProceedTarget = new Vector2(_canvasWidth - Math.Max(200f, proceedBtn.Size.X) - 24f, hud.EndTurnShowY - 6f);
            if (delta >= 0.5f) ProceedButtonSlide.Step(proceedBtn, state.ProceedTarget.Value, delta);
        }

        // Draw, Discard, and Exhaust piles: 80 by 80 about their centre, drawn 44 points across.
        if ((ui.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui.GetNodeOrNull<Control>("CombatPileContainer")) is { } pileContainer)
        {
            pileContainer.AnchorLeft = 0f;
            pileContainer.AnchorTop = 0f;
            pileContainer.AnchorRight = 1f;
            pileContainer.AnchorBottom = 1f;
            pileContainer.OffsetLeft = 0f;
            pileContainer.OffsetTop = 0f;
            pileContainer.OffsetRight = 0f;
            pileContainer.OffsetBottom = 0f;

            if ((pileContainer.GetNodeOrNull<Control>("%DrawPile") ?? pileContainer.GetNodeOrNull<Control>("DrawPile")) is { } drawPile)
            {
                LayoutPileButton(
                    drawPile,
                    refl,
                    new Vector2(hud.DrawShowX, hud.DrawShowY),
                    new Vector2(hud.DrawHideX, hud.DrawHideY),
                    hud.PileScale);
            }

            if ((pileContainer.GetNodeOrNull<Control>("%DiscardPile") ?? pileContainer.GetNodeOrNull<Control>("DiscardPile")) is { } discardPile)
            {
                LayoutPileButton(
                    discardPile,
                    refl,
                    new Vector2(hud.DiscardShowX, hud.DiscardShowY),
                    new Vector2(hud.DiscardHideX, hud.DiscardHideY),
                    hud.PileScale);
            }

            if ((pileContainer.GetNodeOrNull<Control>("%ExhaustPile") ?? pileContainer.GetNodeOrNull<Control>("ExhaustPile")) is { } exhaustPile)
            {
                LayoutPileButton(
                    exhaustPile,
                    refl,
                    new Vector2(hud.ExhaustShowX, hud.ExhaustShowY),
                    new Vector2(hud.ExhaustHideX, hud.ExhaustShowY),
                    hud.ExhaustScale);
            }
        }
    }

    private static void LayoutPileButton(Control pile, CombatReflection refl, Vector2 showPos, Vector2 hidePos, float scale)
    {
        pile.PivotOffset = new Vector2(40f, 40f);
        pile.Scale = new Vector2(scale, scale);

        refl.PileShowPosField?.SetValue(pile, showPos);
        refl.PileHidePosField?.SetValue(pile, hidePos);

        Tween? tween = refl.PilePosTweenField?.GetValue(pile) as Tween;
        if (tween != null && tween.IsRunning())
            return;

        if (pile.Visible && refl.IsCombatInProgress())
            pile.Position = showPos;
    }

    private void LayoutCombatStagePortrait(
        Control room,
        CombatReflection refl,
        CombatRoomState state,
        float capHeight,
        float stageTopY,
        float hudTopY,
        float canvasHeight,
        float alpha)
    {
        Control? sceneContainer = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
        if (sceneContainer == null)
            return;

        sceneContainer.Scale = Vector2.One;
        sceneContainer.PivotOffset = sceneContainer.Size * 0.5f;

        bool compact = hudTopY - stageTopY < 720f;
        float frontFeetY = PortraitCombatMath.ComputeFrontFeetY(hudTopY, compact);
        LayoutStageBackgroundPortrait(sceneContainer, capHeight, frontFeetY, canvasHeight);

        Control? allyContainer = sceneContainer.GetNodeOrNull<Control>("%AllyContainer") ?? sceneContainer.GetNodeOrNull<Control>("AllyContainer");
        Control? enemyContainer = sceneContainer.GetNodeOrNull<Control>("%EnemyContainer") ?? sceneContainer.GetNodeOrNull<Control>("EnemyContainer");
        Vector2 centerOrigin = new(SafeAreaCanvas.PortraitWidth * 0.5f, canvasHeight * 0.5f);
        float stageInset = (_canvasWidth - SafeAreaCanvas.PortraitWidth) * 0.5f;
        Vector2 stageCenter = centerOrigin + new Vector2(stageInset, 0f);

        if (allyContainer != null)
        {
            allyContainer.Scale = Vector2.One;
            allyContainer.Position = stageCenter;
        }
        if (enemyContainer != null)
        {
            enemyContainer.Scale = Vector2.One;
            enemyContainer.Position = stageCenter;
        }

        var players = new List<Control>();
        var pets = new List<Control>();
        var currentEnemies = new List<Control>();
        bool hasOrbs = false;

        if (refl.RoomCreatureNodesField?.GetValue(room) is IEnumerable creatureList)
        {
            foreach (object? item in creatureList)
            {
                if (item is not Control creature || !GodotObject.IsInstanceValid(creature) || creature.IsQueuedForDeletion())
                    continue;

                CaptureCreatureIfNeeded(creature, refl);
                object? entity = refl.CreatureEntityProp?.GetValue(creature);
                if (entity == null) continue;

                bool isPlayerSide = refl.IsPlayerSide(entity);
                if (isPlayerSide)
                {
                    bool isPlayer = (bool)(refl.EntityIsPlayerProp?.GetValue(entity) ?? false);
                    if (isPlayer)
                    {
                        players.Add(creature);
                        if (refl.CreatureHasOrbs(creature))
                            hasOrbs = true;
                    }
                    else
                    {
                        pets.Add(creature);
                    }
                }
                else
                {
                    currentEnemies.Add(creature);
                }
            }
        }

        // Sort enemies by captured DesktopX and keep survivor slots stable across mid-fight deaths and summons.
        state.SyncEnemySlotOrder(currentEnemies, _creatures);

        PortraitCreatureSlot[] allySlots = PortraitCombatMath.ComputeAllyStageSlots(
            players.Count, pets.Count, hasOrbs, stageTopY, hudTopY, compact);

        // The game stands some enemies on the player's left (the Kaiser Crab's Crusher, with the
        // player in the middle and the Rocket on the right; its Surrounded power makes the side the player faces matter).
        // Those keep their side: the player moves to the middle and the enemies the game has on the left stand left of it.
        var leftEnemies = new List<Control>();
        if (players.Count > 0 && _creatures.TryGetValue(players[0].GetInstanceId(), out CreatureDesktopState? playerDesktop))
        {
            foreach (Control enemy in currentEnemies)
            {
                if (_creatures.TryGetValue(enemy.GetInstanceId(), out CreatureDesktopState? enemyDesktop) &&
                    enemyDesktop.DesktopX < playerDesktop.DesktopX - SurroundedSideGap)
                    leftEnemies.Add(enemy);
            }
        }
        bool surrounded = leftEnemies.Count > 0;
        if (surrounded && allySlots.Length > 0)
        {
            // The player's hit box in the middle, not its feet: the hit box sits a little right of them.
            (float lo, float hi) = HitboxLocalExtent(players[0], refl);
            float shift = SafeAreaCanvas.PortraitWidth * 0.5f - (allySlots[0].CanvasX + (lo + hi) * 0.5f * allySlots[0].BaseScale);
            for (int i = 0; i < allySlots.Length; i++)
                allySlots[i] = allySlots[i] with { CanvasX = allySlots[i].CanvasX + shift };
        }

        var orderedAllies = new List<Control>(players.Count + pets.Count);
        orderedAllies.AddRange(players);
        orderedAllies.AddRange(pets);

        float maxAllyW = orderedAllies.Count > 1 ? 265f : 375f;
        float maxAllyH = orderedAllies.Count > 1 ? 350f : 520f;
        // The widest health bar a creature may have, so the bars of neighbours in one row stay apart.
        float maxAllyBar = orderedAllies.Count > 1 ? 186f : 340f;
        float allyMinLeft = surrounded ? StageSideMargin : StageSideMargin + 16f;
        float orbMaxRight = surrounded ? SafeAreaCanvas.PortraitWidth - PortraitCombatMath.OrbEdgeMargin : LoneEnemyLeft + 10f;
        for (int i = 0; i < orderedAllies.Count && i < allySlots.Length; i++)
        {
            ApplyCreatureSlot(orderedAllies[i], refl, allySlots[i], centerOrigin, maxAllyW, maxAllyH, stageTopY, maxAllyBar, isAlly: true,
                minLeft: allyMinLeft, orbMaxRight: orbMaxRight);
        }

        if (surrounded)
        {
            LayoutSurroundingEnemies(refl, state, sceneContainer, leftEnemies, currentEnemies, centerOrigin, stageTopY, hudTopY, compact);
            return;
        }

        // The enemies' hit boxes start a fifth of the width right of the player's (half of it from pets and other players),
        // measured from where the allies stand now; the desktop places would stand the enemy much closer to the player.
        float playersRight = 0f, alliesRight = 0f;
        // Screen shake moves the whole scene and must not change the gaps between enemies.
        Transform2D toStage = sceneContainer.GetGlobalTransformWithCanvas().AffineInverse();
        foreach (Control ally in orderedAllies)
        {
            if (HitboxStageRight(ally, toStage) is not float right) continue;
            right -= stageInset;
            alliesRight = Math.Max(alliesRight, right);
            if (players.Contains(ally)) playersRight = Math.Max(playersRight, right);
        }
        float enemyLeft = PortraitCombatMath.EnemyStageLeft(playersRight, alliesRight, LoneEnemyLeft);

        int slotCount = state.EnemySlotOrder.Count;
        if (slotCount == 3 && PortraitLayout.Current?.RelicsEndBefore(stageInset + enemyLeft - IntentBandHeight) == true)
            stageTopY = capHeight + PortraitBands.TopBarHeight + PortraitCombatMath.RelicBandTopGap;
        PortraitCreatureSlot[] enemySlots = PortraitCombatMath.ComputeEnemyStageSlots(
            slotCount, stageTopY, hudTopY, compact);
        if (slotCount < 4) state.RearFeetY = null;
        // A lone enemy may take the whole stage right of the player, so elites and bosses stand taller than the player,
        // and enemies in a group may stand taller; the intents above their heads still stay under the relic strip (ApplyCreatureSlot).
        float maxEnemyW = slotCount >= 5 ? 300f : (slotCount == 4 ? 330f : (slotCount >= 2 ? 390f : PortraitCombatMath.EnemyStageRight - enemyLeft));
        float maxEnemyH = slotCount >= 4 ? 430f : (slotCount == 3 ? 510f : (slotCount == 2 ? 570f : 740f));
        // Short enemies grow toward about the player's height (PortraitCombatMath.FitCreatureScale), in groups of four or
        // more only as far as the back row leaves room.
        float enemyGrowTo = slotCount >= 4 && enemySlots.Length >= 2
            ? PortraitCombatMath.GrowHeightUnderBackRow(enemySlots[0].CanvasFeetY - enemySlots[1].CanvasFeetY, IntentBandHeight, compact)
            : PortraitCombatMath.CreatureGrowHeight(compact);
        float maxEnemyBar = slotCount switch
        {
            <= 1 => 440f,
            2 => 285f,
            3 => 270f,
            4 => 235f,
            5 => 178f,
            _ => 146f,
        };

        var enemies = new Control?[Math.Min(slotCount, enemySlots.Length)];
        for (int i = 0; i < enemies.Length; i++)
        {
            ulong cid = state.EnemySlotOrder[i];
            if (cid != 0 && GodotObject.InstanceFromId(cid) is Control enemy && GodotObject.IsInstanceValid(enemy) && !enemy.IsQueuedForDeletion())
                enemies[i] = enemy;
        }

        // A group whose leftmost hit box would start nearer the player than enemyLeft is drawn smaller and nearer the right
        // edge, the same factor for every slot and size limit, so it keeps its arrangement. Measured before short enemies
        // grow, so a growing neighbour never draws an enemy that does not grow any smaller.
        if (slotCount > 1)
        {
            float leftmost = float.MaxValue;
            for (int i = 0; i < enemies.Length; i++)
            {
                if (enemies[i] is not Control enemy) continue;
                float scale = FittedCreatureScale(enemy, refl, enemySlots[i], maxEnemyW, maxEnemyH, stageTopY, isAlly: false);
                (float lo, _) = HitboxLocalExtent(enemy, refl);
                leftmost = Math.Min(leftmost, enemySlots[i].CanvasX + lo * scale);
            }
            float k = leftmost < float.MaxValue ? PortraitCombatMath.EnemyGroupSqueeze(leftmost, enemyLeft) : 1f;
            if (k < 1f)
            {
                for (int i = 0; i < enemySlots.Length; i++)
                    enemySlots[i] = PortraitCombatMath.SqueezeEnemySlot(enemySlots[i], k);
                maxEnemyW *= k;
                maxEnemyH *= k;
                enemyGrowTo *= k;
                maxEnemyBar = Math.Max(slotCount >= 5 ? 142f : MinHealthBarWidth, maxEnemyBar * k);
            }
        }

        if (slotCount == 3 && enemies.Length == 3)
        {
            ref float tallest = ref state.MiddleFrontHeight[compact ? 1 : 0];
            foreach (int i in new[] { 0, 2 })
            {
                if (enemies[i] is not Control front) continue;
                float scale = FittedCreatureScale(front, refl, enemySlots[i], maxEnemyW, maxEnemyH, stageTopY, isAlly: false, enemyGrowTo);
                float headAboveFloor = enemySlots[0].CanvasFeetY - enemySlots[i].CanvasFeetY + refl.GetCreatureRawBoundsSize(front).Y * scale;
                tallest = Math.Max(tallest, headAboveFloor);
            }
            if (tallest > 0f)
            {
                float floorY = enemySlots[0].CanvasFeetY;
                enemySlots[1] = enemySlots[1] with
                {
                    CanvasFeetY = PortraitCombatMath.GroundedMiddleFeetY(floorY, floorY - tallest, stageTopY, IntentBandHeight, compact),
                };
            }
        }

        // The middle enemy cannot rise past the relics. Once the front pair reach their minimum height,
        // the middle bar and badge must fit between their intents. A double intent takes more space on the right.
        const float minHeight = 140f;
        const float headroom = PortraitCombatMath.HealthBarDrop + IntentBandHeight + 36f;
        bool tight = slotCount == 3 && enemySlots[2].CanvasFeetY - enemySlots[1].CanvasFeetY < minHeight + headroom;
        if (tight)
            enemySlots[1] = enemySlots[1] with { CanvasX = enemySlots[1].CanvasX - OrderBadgeLocalWidth * StateDisplayCanvasScale * 0.5f };

        float HeightLimit(int index)
        {
            if (slotCount < 3 || enemySlots[index].RowDepth == 0) return maxEnemyH;
            float lift = enemySlots[index].CanvasFeetY - enemySlots[1].CanvasFeetY;
            if (slotCount >= 4 && lift < minHeight + headroom) return maxEnemyH;
            return Math.Min(maxEnemyH, Math.Max(minHeight, lift - headroom));
        }

        // Clamp every living enemy to [enemyLeft, EnemyStageRight], then enforce post-clamp horizontal monotonicity
        // so a wide right-side enemy clamped inward never crosses left of a neighbour.
        var aliveIndices = new List<int>(enemies.Length);
        for (int i = 0; i < enemies.Length; i++)
        {
            if (enemies[i] != null)
                aliveIndices.Add(i);
        }

        int aliveCount = aliveIndices.Count;
        float[] centers = new float[aliveCount];
        float[] minCenters = new float[aliveCount];
        float[] maxCenters = new float[aliveCount];
        float[] centerOffsets = new float[aliveCount];

        for (int a = 0; a < aliveCount; a++)
        {
            int slotIndex = aliveIndices[a];
            Control enemy = enemies[slotIndex]!;
            float fittedScale = FittedCreatureScale(enemy, refl, enemySlots[slotIndex], maxEnemyW, HeightLimit(slotIndex), stageTopY, isAlly: false, enemyGrowTo);
            (float lo, float hi) = HitboxLocalExtent(enemy, refl);
            float centerOffset = (lo + hi) * 0.5f * fittedScale;
            float fromX = enemyLeft - lo * fittedScale;
            float toX = Math.Max(fromX, PortraitCombatMath.EnemyStageRight - hi * fittedScale);
            float clampedX = Math.Clamp(enemySlots[slotIndex].CanvasX, fromX, toX);

            centerOffsets[a] = centerOffset;
            centers[a] = clampedX + centerOffset;
            minCenters[a] = fromX + centerOffset;
            maxCenters[a] = toX + centerOffset;
        }

        PortraitCombatMath.EnforceMonotonicCenters(centers, minCenters, maxCenters);

        float rearY = slotCount >= 4 ? EaseTowards(ref state.RearFeetY, enemySlots[1].CanvasFeetY, alpha) : 0f;
        if (slotCount >= 4)
        {
            float badge = OrderBadgeLocalWidth * StateDisplayCanvasScale + OrderBadgeCanvasGap;
            Span<float> previous = stackalloc float[2] { float.NegativeInfinity, float.NegativeInfinity };
            for (int a = 0; a < aliveCount; a++)
            {
                int depth = enemySlots[aliveIndices[a]].RowDepth;
                float available = centers[a] - previous[depth] - badge - 8f;
                maxEnemyBar = Math.Min(maxEnemyBar, Math.Max(142f, available));
                previous[depth] = centers[a];
            }
        }
        bool showOrderBadges = slotCount >= 3;
        for (int a = 0; a < aliveCount; a++)
        {
            int slotIndex = aliveIndices[a];
            Control enemy = enemies[slotIndex]!;
            float canvasX = centers[a] - centerOffsets[a];
            int orderNumber = showOrderBadges ? slotIndex + 1 : 0;
            float barWidth = tight && slotIndex == 1 ? MinHealthBarWidth : maxEnemyBar;
            PortraitCreatureSlot slot = enemySlots[slotIndex];
            if (slotCount >= 4) slot = slot with { CanvasFeetY = slot.RowDepth == 0 ? rearY : frontFeetY };
            ApplyCreatureSlot(enemy, refl, slot, centerOrigin, maxEnemyW, HeightLimit(slotIndex), stageTopY, barWidth, isAlly: false,
                minLeft: enemyLeft, maxRight: PortraitCombatMath.EnemyStageRight,
                overrideCanvasX: canvasX, orderNumber: orderNumber, growTo: enemyGrowTo);
        }

        RefreshCombatReadouts(sceneContainer);
    }

    private void RefreshCombatReadouts(Control sceneContainer)
    {
        _readouts.BeginFrame();
        float points = (float)SafeAreaCanvas.ShortEdgePoints();
        float orbFont = MathF.Ceiling(LandscapeLayoutMath.MinReadableFontPoints * _canvasWidth /
            (points > 0 ? points : LandscapeLayoutMath.PhoneBaselineShortEdgePoints));
        foreach (string name in new[] { "EnemyContainer", "AllyContainer" })
        {
            if ((sceneContainer.GetNodeOrNull<Control>("%" + name) ?? sceneContainer.GetNodeOrNull<Control>(name))
                is not { } group || !group.IsVisibleInTree()) continue;
            foreach (Control part in CombatReadouts.VisibleParts(group)) _readouts.Measure(part, orbFont);
        }
    }

    private float? HitboxStageRight(Control creature, Transform2D toStage)
    {
        if (!_creatures.TryGetValue(creature.GetInstanceId(), out CreatureDesktopState? st) || st.Hitbox is not { } hit ||
            !GodotObject.IsInstanceValid(hit) || hit.Size.X < 1f)
            return null;
        Transform2D t = toStage * hit.GetGlobalTransformWithCanvas();
        return Math.Max((t * Vector2.Zero).X, (t * new Vector2(hit.Size.X, 0f)).X);
    }

    /// <summary>
    /// Where a creature's hit box starts and ends across it, in its own units from its feet (scale 1): the hit box of
    /// some creatures is not centred on the feet (the Waterfall Giant's is 30 units right of them). Without a hit box,
    /// its bounds centred on the feet.
    /// </summary>
    private (float Left, float Right) HitboxLocalExtent(Control creature, CombatReflection refl)
    {
        if (_creatures.TryGetValue(creature.GetInstanceId(), out CreatureDesktopState? st) && st.Hitbox is { } hit &&
            GodotObject.IsInstanceValid(hit) && hit.Size.X >= 1f && MathF.Abs(creature.Scale.X) > 0.05f)
        {
            Transform2D toLocal = creature.GetGlobalTransformWithCanvas().AffineInverse() * hit.GetGlobalTransformWithCanvas();
            float a = (toLocal * Vector2.Zero).X, b = (toLocal * new Vector2(hit.Size.X, 0f)).X;
            return (Math.Min(a, b), Math.Max(a, b));
        }
        float half = refl.GetCreatureRawBoundsSize(creature).X * 0.5f;
        return (-half, half);
    }

    /// <summary>The scale <see cref="ApplyCreatureSlot"/> draws a creature at in a slot.</summary>
    private static float FittedCreatureScale(
        Control creature, CombatReflection refl, PortraitCreatureSlot slot, float maxW, float maxH, float stageTopY, bool isAlly,
        float growTo = 0f)
    {
        // Intents stay the same size above the enemy's head and must clear the relics.
        if (!isAlly)
            maxH = Math.Min(maxH, Math.Max(140f, slot.CanvasFeetY - stageTopY - IntentBandHeight));
        Vector2 rawBounds = refl.GetCreatureRawBoundsSize(creature);
        return PortraitCombatMath.FitCreatureScale(slot.BaseScale, rawBounds.X, rawBounds.Y, maxW, maxH, growTo);
    }

    /// <summary>
    /// Enemies on both sides of a player in the middle (the Kaiser Crab): each side gets the stage between the
    /// player and its edge, its enemies side by side in the order the game has them, at the lone enemy's size rules.
    /// </summary>
    private void LayoutSurroundingEnemies(
        CombatReflection refl,
        CombatRoomState state,
        Control sceneContainer,
        List<Control> leftEnemies,
        List<Control> currentEnemies,
        Vector2 centerOrigin,
        float stageTopY,
        float hudTopY,
        bool compact)
    {
        float frontFeetY = PortraitCombatMath.ComputeFrontFeetY(hudTopY, compact);
        float middle = SafeAreaCanvas.PortraitWidth * 0.5f;
        var right = new List<Control>();
        foreach (Control enemy in currentEnemies)
            if (!leftEnemies.Contains(enemy)) right.Add(enemy);
        // Sort each surrounded side by captured DesktopX (matching EnemySlotOrder) so left-to-right order stays stable.
        int Order(Control c)
        {
            int idx = state.EnemySlotOrder.IndexOf(c.GetInstanceId());
            return idx >= 0 ? idx : int.MaxValue;
        }
        float CapturedX(Control c) =>
            _creatures.TryGetValue(c.GetInstanceId(), out CreatureDesktopState? s) ? s.DesktopX : c.Position.X;
        int CompareSide(Control a, Control b)
        {
            int cmp = Order(a).CompareTo(Order(b));
            return cmp != 0 ? cmp : CapturedX(a).CompareTo(CapturedX(b));
        }
        leftEnemies.Sort(CompareSide);
        right.Sort(CompareSide);

        bool showOrderBadges = state.EnemySlotOrder.Count >= 3;
        void Side(List<Control> side, float from, float to)
        {
            if (side.Count == 0) return;
            float width = (to - from) / side.Count;
            for (int i = 0; i < side.Count; i++)
            {
                int slotIdx = state.EnemySlotOrder.IndexOf(side[i].GetInstanceId());
                int orderNumber = showOrderBadges && slotIdx >= 0 ? slotIdx + 1 : 0;
                var slot = new PortraitCreatureSlot(from + (i + 0.5f) * width, frontFeetY - 14f, compact ? 0.90f : 0.98f, 1);
                ApplyCreatureSlot(side[i], refl, slot, centerOrigin, width, 660f, stageTopY, Math.Min(width - 16f, 360f), isAlly: false,
                    minLeft: from + i * width, maxRight: from + (i + 1) * width, orderNumber: orderNumber);
            }
        }

        Side(leftEnemies, StageSideMargin, middle - SurroundedPlayerHalf);
        Side(right, middle + SurroundedPlayerHalf, SafeAreaCanvas.PortraitWidth - StageSideMargin);
        if (leftEnemies.Count == 1 && right.Count == 1)
            FitBackgroundBossArms(sceneContainer, leftEnemies[0], right[0]);
        RefreshCombatReadouts(sceneContainer);
    }

    /// <summary>
    /// The Kaiser Crab is one skeleton drawn in the fight's background (<c>NKaiserCrabBossBackground</c>): its body and both
    /// arms; the Crusher and the Rocket are invisible hit areas the game stands over the claws. The portrait background is
    /// drawn larger and cut at the sides, so both arms would be off the screen. Where the game stood the two hit areas gives
    /// where the claws are in the background; the skeleton is drawn smaller and moved so those places land on the hit areas'
    /// portrait places (outer edge to outer edge), the whole crab across the width as the game shows it. Fitted once, and
    /// again only when the hit areas move (the hand's rows change the stage); landscape gets the game's own place back.
    /// </summary>
    private void FitBackgroundBossArms(Control sceneContainer, Control left, Control right)
    {
        Control? bgContainer = sceneContainer.GetNodeOrNull<Control>("%BgContainer") ?? sceneContainer.GetNodeOrNull<Control>("BgContainer");
        if (FindByTypeName(bgContainer, KaiserCrabBackgroundTypeName, 6) is not Node2D body || body.GetParent() is not CanvasItem parent) return;
        if (!_creatures.TryGetValue(left.GetInstanceId(), out CreatureDesktopState? l) || l.Hitbox is not { } hitL || !GodotObject.IsInstanceValid(hitL) ||
            !_creatures.TryGetValue(right.GetInstanceId(), out CreatureDesktopState? r) || r.Hitbox is not { } hitR || !GodotObject.IsInstanceValid(hitR))
            return;

        // The portrait places: the hit areas' outer edges, at their middle height.
        Vector2 targetL = hitL.GetGlobalTransformWithCanvas() * new Vector2(0f, hitL.Size.Y * 0.5f);
        Vector2 targetR = hitR.GetGlobalTransformWithCanvas() * new Vector2(hitR.Size.X, hitR.Size.Y * 0.5f);
        ulong id = body.GetInstanceId();
        if (_bossArmFits.TryGetValue(id, out BossArmFit fit) &&
            (fit.TargetL - targetL).LengthSquared() < 400f && (fit.TargetR - targetR).LengthSquared() < 400f)
            return;

        // The same points where the game laid them out: in the enemies' container, whose middle is the stage's middle, as
        // the background's container (23 units right of it in the combat room's scene, both unscaled on a desktop).
        Vector2 inLeft = left.GetGlobalTransformWithCanvas().AffineInverse() * targetL;
        Vector2 inRight = right.GetGlobalTransformWithCanvas().AffineInverse() * targetR;
        Vector2 bgOffset = new(DesktopBackgroundOffsetX, 0f);
        Transform2D bgCanvas = bgContainer!.GetGlobalTransformWithCanvas();
        Vector2 clawL = bgCanvas * (l.DesktopPoint(inLeft) - bgOffset);
        Vector2 clawR = bgCanvas * (r.DesktopPoint(inRight) - bgOffset);
        float span = clawR.X - clawL.X;
        if (span < 100f || targetR.X - targetL.X < 100f) return;

        if (!_bossArmOriginals.TryGetValue(id, out (Vector2 Position, Vector2 Scale) original))
            _bossArmOriginals[id] = original = (body.Position, body.Scale);
        Transform2D parentCanvas = parent.GetGlobalTransformWithCanvas();
        Vector2 origin = parentCanvas * original.Position;
        float f = (targetR.X - targetL.X) / span;
        Vector2 newOrigin = (targetL + targetR) * 0.5f + f * (origin - (clawL + clawR) * 0.5f);
        body.Position = parentCanvas.AffineInverse() * newOrigin;
        body.Scale = original.Scale * f;
        _bossArmFits[id] = new BossArmFit(targetL, targetR);
        GD.Print($"Portrait combat: the Kaiser Crab drawn at {body.Scale.X:F2} with its arms on the Crusher ({targetL.X:F0}) and the Rocket ({targetR.X:F0}).");
    }

    /// <summary>The combat room's background container sits this far right of the stage's middle (<c>offset_left</c>).</summary>
    private const float DesktopBackgroundOffsetX = 23f;

    private static Node? FindByTypeName(Node? node, string typeName, int depth)
    {
        if (node == null || depth < 0) return null;
        if (node.GetType().FullName == typeName) return node;
        foreach (Node child in node.GetChildren())
            if (FindByTypeName(child, typeName, depth - 1) is { } found) return found;
        return null;
    }

    private void RestoreBackgroundBosses()
    {
        foreach ((ulong id, (Vector2 position, Vector2 scale)) in _bossArmOriginals)
        {
            if (GodotObject.InstanceFromId(id) is Node2D body && GodotObject.IsInstanceValid(body))
            {
                body.Position = position;
                body.Scale = scale;
            }
        }
        _bossArmOriginals.Clear();
        _bossArmFits.Clear();
    }

    private readonly record struct BossArmFit(Vector2 TargetL, Vector2 TargetR);

    private void ApplyCreatureSlot(
        Control creature,
        CombatReflection refl,
        PortraitCreatureSlot slot,
        Vector2 containerOrigin,
        float maxW,
        float maxH,
        float stageTopY,
        float maxBarWidth,
        bool isAlly,
        float minLeft = 0f,
        float maxRight = SafeAreaCanvas.PortraitWidth,
        float? overrideCanvasX = null,
        int orderNumber = 0,
        float orbMaxRight = 460f,
        float growTo = 0f)
    {
        float fittedScale = FittedCreatureScale(creature, refl, slot, maxW, maxH, stageTopY, isAlly, growTo);

        // A wide creature moves in so its hit box stays between minLeft and maxRight (the hit box itself,
        // which is not always centred on the feet).
        float canvasX;
        if (overrideCanvasX.HasValue)
        {
            canvasX = overrideCanvasX.Value;
        }
        else
        {
            (float lo, float hi) = HitboxLocalExtent(creature, refl);
            float fromX = minLeft - lo * fittedScale;
            canvasX = Math.Clamp(slot.CanvasX, fromX, Math.Max(fromX, maxRight - hi * fittedScale));
        }
        Vector2 targetLocalPos = new(canvasX - containerOrigin.X, slot.CanvasFeetY - containerOrigin.Y);
        Vector2 targetScale = new(fittedScale, fittedScale);

        creature.PivotOffset = Vector2.Zero;
        creature.ZIndex = slot.RowDepth;

        bool posChanged = (creature.Position - targetLocalPos).LengthSquared() > 0.25f;
        bool scaleChanged = MathF.Abs(creature.Scale.X - fittedScale) > 0.003f;

        if (posChanged) creature.Position = targetLocalPos;
        if (scaleChanged) creature.Scale = targetScale;

        Vector2 visualsScale = refl.GetCreatureVisualsScale(creature);
        ulong id = creature.GetInstanceId();
        bool visualsChanged = false;
        if (_creatures.TryGetValue(id, out CreatureDesktopState? cState))
        {
            if ((cState.LastSyncedVisualsScale - visualsScale).LengthSquared() > 0.0004f)
            {
                cState.LastSyncedVisualsScale = visualsScale;
                visualsChanged = true;
            }
        }

        if (isAlly && refl.CreatureOrbManagerProp?.GetValue(creature) is Control orbMgr)
        {
            int orbCap = refl.CreatureOrbCapacity(creature);
            bool isLocal = refl.OrbManagerIsLocalProp?.GetValue(orbMgr) is not false;
            Vector2 desktopOrbPos = cState?.OrbDesktopPosition ?? orbMgr.Position;
            PortraitOrbLayout orbLayout = PortraitCombatMath.ComputeOrbManagerLayout(
                orbCap, isLocal, canvasX, fittedScale, desktopOrbPos.X,
                minCanvasX: PortraitCombatMath.OrbEdgeMargin,
                maxCanvasX: orbMaxRight);
            var orbScale = new Vector2(orbLayout.Scale, orbLayout.Scale);
            if ((orbMgr.Scale - orbScale).LengthSquared() > 0.001f)
                orbMgr.Scale = orbScale;
            float y = desktopOrbPos.Y;
            if (orbCap > 0)
            {
                // The arc rises as slots are added. Measure from its unshifted origin so it can come back up.
                float origin = orbMgr.Position.Y;
                foreach (Node child in orbMgr.FindChildren("Bounds", "Control", recursive: true, owned: false))
                {
                    if (child is not Control bounds || !bounds.IsVisibleInTree()) continue;
                    float top = bounds.GetGlobalTransformWithCanvas().Origin.Y;
                    y = Math.Max(y, origin + (stageTopY - top) / fittedScale);
                }
            }
            var orbPos = new Vector2(orbLayout.LocalX, y);
            if ((orbMgr.Position - orbPos).LengthSquared() > 0.25f)
                orbMgr.Position = orbPos;
        }

        if (posChanged || scaleChanged || visualsChanged)
            refl.InvokeUpdateBounds(creature);

        if (cState != null)
            ApplyCreatureLabelsPortrait(creature, cState, refl, maxBarWidth, isAlly, orderNumber);
    }

    /// <summary>
    /// A creature's intents and its health display (bar, block, name, powers) are drawn at one size on the canvas
    /// (<see cref="IntentCanvasScale"/>, <see cref="StateDisplayCanvasScale"/>) whatever scale the creature has, so their
    /// text is 11 points. The game lays the health display out from the creature's hit box, as wide as the creature;
    /// scaled up, that would be up to twice as wide and start at the hit box's left edge. So the display is laid out again
    /// from a stand-in for the hit box (a hidden control) sized for a bar of the creature's width on the canvas, centred
    /// under it, no wider than <paramref name="maxBarWidth"/> and inside the canvas. This runs after the game's own layout
    /// (<c>NCreature.UpdateBounds</c>), and again whenever the game has laid the display out since.
    /// </summary>
    private void ApplyCreatureLabelsPortrait(
        Control creature,
        CreatureDesktopState cState,
        CombatReflection refl,
        float maxBarWidth,
        bool isAlly,
        int orderNumber)
    {
        float creatureScale = creature.GetGlobalTransform().Scale.X;
        if (creatureScale < 0.05f)
            return;

        if (!isAlly && cState.Intents is { } intents && GodotObject.IsInstanceValid(intents))
        {
            // Keep intents relative to CombatSceneContainer (-10) at +2 so back-row intents (-8) stay above
            // front-row sprites (-9) without bleeding over ZIndex 0 overlays (inspect, grids, menus).
            if (!intents.ZAsRelative)
                intents.ZAsRelative = true;
            if (intents.ZIndex != 2)
                intents.ZIndex = 2;

            // Grown from the bottom centre, so the intents rise above the head instead of sinking into it. The game owns
            // the row's position, so any intent row that would pass a side of the canvas is moved back in through the
            // pivot: a pivot d units right of the centre moves the scaled row d * (scale - 1) left.
            float intentScale = IntentCanvasScale / creatureScale;
            float pivotX = intents.Size.X * 0.5f;
            int shown = 0;
            foreach (Node intent in intents.GetChildren())
            {
                if (intent is Control { Visible: true } && !intent.IsQueuedForDeletion())
                    shown++;
            }
            if (shown >= 1 && intentScale > 1.05f)
            {
                float rowHalf = (shown * 64f - (shown - 1) * 10f) * IntentCanvasScale * 0.5f;
                float center = creature.GlobalPosition.X + (intents.Position.X + intents.Size.X * 0.5f) * creatureScale;
                float clamped = LeftEdgeOnCanvas(center, rowHalf * 2f) + rowHalf;
                pivotX += (center - clamped) / (creatureScale * (intentScale - 1f));
            }
            var intentPivot = new Vector2(pivotX, intents.Size.Y);
            if ((intents.PivotOffset - intentPivot).LengthSquared() > 0.25f)
                intents.PivotOffset = intentPivot;
            if (MathF.Abs(intents.Scale.X - intentScale) > 0.002f)
                intents.Scale = new Vector2(intentScale, intentScale);
        }

        if (!isAlly && cState.Display is { } enemyDisplay && GodotObject.IsInstanceValid(enemyDisplay))
        {
            // Keep health bars relative to CombatSceneContainer (-10) at +2 so back-row bars (-8) stay above
            // front-row sprites (-9) without bleeding over ZIndex 0 overlays (inspect, grids, menus).
            if (!enemyDisplay.ZAsRelative)
                enemyDisplay.ZAsRelative = true;
            if (enemyDisplay.ZIndex != 2)
                enemyDisplay.ZIndex = 2;
        }

        if (!refl.CanLayOutStateDisplay || cState.StateDisplayLayoutFailed ||
            cState.Display is not { } display || !GodotObject.IsInstanceValid(display) ||
            cState.Hitbox is not { } hitbox || !GodotObject.IsInstanceValid(hitbox) ||
            cState.Nameplate is not { } nameplate || !GodotObject.IsInstanceValid(nameplate) ||
            cState.HpBar is not { } hpBar || !GodotObject.IsInstanceValid(hpBar))
            return;

        float displayScale = StateDisplayCanvasScale / creatureScale;
        if (display.PivotOffset != Vector2.Zero)
            display.PivotOffset = Vector2.Zero;
        if (MathF.Abs(display.Scale.X - displayScale) > 0.002f)
            display.Scale = new Vector2(displayScale, displayScale);

        Control? powerContainer = cState.PowerContainer is { } p && GodotObject.IsInstanceValid(p) ? p : null;
        int powerCount = powerContainer?.GetChildCount() ?? 0;
        if (powerContainer != null)
        {
            foreach (Node power in powerContainer.GetChildren())
                EnlargeLabelFont(power.GetNodeOrNull<Label>("%AmountLabel") ?? power.GetNodeOrNull<Label>("AmountLabel"), PowerAmountFontSize);
        }

        // One unit of the display on the canvas, and the bar's place there: as wide as the game draws it (the hit box and
        // what the game adds to it), centred under the hit box.
        float unit = creatureScale * display.Scale.X;
        float hitWidth = hitbox.Size.X * creatureScale;
        float barWidth = Math.Clamp(
            hitWidth + cState.BarExtraWidth * creatureScale, Math.Min(MinHealthBarWidth, maxBarWidth), maxBarWidth);
        float badgeLocalW = orderNumber >= 10 ? OrderBadgeWideLocalWidth : OrderBadgeLocalWidth;
        float badgeFootprint = !isAlly && orderNumber > 0 ? badgeLocalW * unit + OrderBadgeCanvasGap : 0f;
        float barLeft = LeftEdgeOnCanvas(
            hitbox.GlobalPosition.X + hitWidth * 0.5f,
            barWidth + badgeFootprint,
            StageSideMargin + PortraitCombatMath.BlockShieldLeftOverhang);
        // The name may be wider than the bar: the game shrinks a name that does not fit, and only one name shows at a time.
        float nameWidth = Math.Max(barWidth, MinNameplateWidth);
        float nameLeft = LeftEdgeOnCanvas(barLeft + barWidth * 0.5f, nameWidth);
        float nameLocalX = (nameLeft - display.GlobalPosition.X) / unit;
        float nameLocalWidth = nameWidth / unit;

        bool layoutMatches =
            MathF.Abs(nameplate.Position.X - nameLocalX) <= 0.75f &&
            MathF.Abs(nameplate.Size.X - nameLocalWidth) <= 0.75f &&
            MathF.Abs(cState.LastLaidOutBarWidth - barWidth) <= 0.75f &&
            MathF.Abs(cState.LastLaidOutBarLeft - barLeft) <= 0.75f &&
            cState.LastLaidOutPowerCount == powerCount;

        if (!layoutMatches)
        {
            Control? bounds = cState.EnsureBoundsStandIn(creature);
            if (bounds == null)
                return;

            // The bar: the game makes it wider than the bounds by its extra width in display units, and starts it half that
            // many canvas units left of them.
            float boundsY = hitbox.GlobalPosition.Y;
            bounds.Size = new Vector2(Math.Max(8f, barWidth / unit - cState.BarExtraWidth), 8f);
            bounds.GlobalPosition = new Vector2(barLeft + cState.BarExtraWidth * 0.5f, boundsY);
            if (!refl.LayOutStateDisplay(display, bounds))
            {
                // Scaled up with the game's own layout the display would be far wider than its creature: this creature keeps
                // the game's size and layout from here on.
                cState.GiveUpStateDisplay(creature, refl);
                return;
            }

            // The powers: rows of as many icons as fit under the bar, from its left end (the game adds 25 units to the width
            // and rounds the icons in a row up).
            if (powerContainer != null)
            {
                int perRow = Math.Max(1, (int)MathF.Floor(barWidth / (PowerIconPitch * unit)));
                bounds.Size = new Vector2(perRow * PowerIconPitch - 26f, 8f);
                bounds.GlobalPosition = new Vector2(barLeft, boundsY);
                refl.LayOutPowerContainer(powerContainer, bounds);
            }

            nameplate.Position = new Vector2(nameLocalX, nameplate.Position.Y);
            nameplate.Size = new Vector2(nameLocalWidth, nameplate.Size.Y);

            // The bar's touch area (258 units wide in the scene) follows the bar, so it does not reach over a neighbour's bar.
            if (cState.HpBarHitbox is { } barHitbox && GodotObject.IsInstanceValid(barHitbox))
            {
                barHitbox.OffsetLeft = hpBar.Position.X - 8f;
                barHitbox.OffsetRight = hpBar.Position.X + barWidth / unit + 8f;
            }

            cState.LastLaidOutBarWidth = barWidth;
            cState.LastLaidOutBarLeft = barLeft;
            cState.LastLaidOutPowerCount = powerCount;
        }

        if (!isAlly && orderNumber > 0 && display.IsVisibleInTree() && hpBar.IsVisibleInTree())
        {
            float badgeLocalX = (barLeft + barWidth + OrderBadgeCanvasGap - display.GlobalPosition.X) / unit;
            float hpCenterCanvasY = hpBar.Size.Y > 4f
                ? hpBar.GlobalPosition.Y + hpBar.Size.Y * unit * 0.5f
                : hpBar.GlobalPosition.Y + OrderBadgeLocalHeight * unit * 0.5f;
            float badgeLocalY = (hpCenterCanvasY - display.GlobalPosition.Y) / unit - OrderBadgeLocalHeight * 0.5f;
            cState.SyncOrderBadge(orderNumber, badgeLocalX, badgeLocalY, badgeLocalW, OrderBadgeLocalHeight);
        }
        else
        {
            cState.RemoveOrderBadge();
        }
    }

    /// <summary>The left edge of something <paramref name="width"/> wide centred on <paramref name="centerX"/>, kept on the canvas.</summary>
    private float LeftEdgeOnCanvas(float centerX, float width, float minLeftMargin = StageSideMargin)
    {
        float half = width * 0.5f;
        float min = minLeftMargin + half;
        float max = _canvasWidth - StageSideMargin - half;
        return (max < min ? _canvasWidth * 0.5f : Math.Clamp(centerX, min, max)) - half;
    }

    private static void LayoutStageBackgroundPortrait(
        Control sceneContainer,
        float capHeight,
        float frontFeetY,
        float canvasHeight)
    {
        Control? bgContainer = sceneContainer.GetNodeOrNull<Control>("%BgContainer") ?? sceneContainer.GetNodeOrNull<Control>("BgContainer");
        if (bgContainer == null)
            return;

        Control? bgRoot = null;
        foreach (Node child in bgContainer.GetChildren())
        {
            if (child is Control c)
            {
                bgRoot = c;
                break;
            }
        }

        int populatedLayers = 0;
        Control? layer00 = null;
        Control? foreground = null;
        if (bgRoot != null)
        {
            foreach (Node child in bgRoot.GetChildren())
            {
                if (child is not Control layer) continue;
                string name = layer.Name.ToString();
                if (name.StartsWith("Layer_", StringComparison.Ordinal) && layer.GetChildCount() > 0)
                {
                    populatedLayers++;
                    if (name == "Layer_00") layer00 = layer;
                }
                else if (name == "Foreground" && layer.GetChildCount() > 0)
                {
                    foreground = layer;
                }
            }
        }

        if (populatedLayers >= 2 && layer00 != null)
        {
            const float wallScale = 1.28f;
            // Place wall/floor horizon slightly higher so staggered back-row enemies stay grounded on the floor plane
            // while keeping the top edge of the wall above the opaque top bar row.
            float desiredCenterY = frontFeetY - 205f * wallScale;
            float maxCenterY = capHeight + PortraitBands.TopBarRowHeight - 16f + 648f * wallScale;
            float bgCenterY = Math.Min(desiredCenterY, maxCenterY);
            float offsetY = bgCenterY - canvasHeight * 0.5f;

            bgContainer.Scale = new Vector2(wallScale, wallScale);
            bgContainer.OffsetLeft = 0f;
            bgContainer.OffsetRight = 0f;
            bgContainer.OffsetTop = offsetY;
            bgContainer.OffsetBottom = offsetY;

            // Extend the base stone/moss floor layer down behind the hand and bottom piles, with no gap.
            layer00.Scale = new Vector2(1.55f, 2.35f);
            layer00.Position = new Vector2(0f, 380f);

            if (foreground != null)
            {
                float bottomDeltaLocal = (canvasHeight - (bgCenterY + 648f * wallScale)) / wallScale;
                foreground.Position = new Vector2(0f, Math.Max(0f, bottomDeltaLocal));
            }
        }
        else
        {
            float fullCoverScale = Math.Max(1.92f, (canvasHeight + 220f) / 1296f);
            bgContainer.Scale = new Vector2(fullCoverScale, fullCoverScale);
            bgContainer.OffsetLeft = 0f;
            bgContainer.OffsetRight = 0f;
            bgContainer.OffsetTop = 0f;
            bgContainer.OffsetBottom = 0f;
        }
    }

    private void CaptureCreatureIfNeeded(Control creature, CombatReflection refl)
    {
        ulong id = creature.GetInstanceId();
        if (_creatures.ContainsKey(id))
            return;
        _creatures[id] = CreatureDesktopState.Capture(creature, refl);
    }

    private CombatReflection EnsureReflection() => _reflection ??= new CombatReflection(typeof(NGame).Assembly);

    private sealed class CreatureDesktopState
    {
        private const string BoundsStandInName = "PortraitStateBounds";
        private const string OrderBadgeName = "PortraitOrderBadge";

        private readonly Vector2 _position;
        private readonly Vector2 _scale;
        private readonly Vector2 _pivotOffset;
        private readonly int _zIndex;
        private readonly Vector2 _orbScale;
        private readonly Vector2 _orbPosition;
        private readonly Vector2 _displayScale, _displayPivot;
        private readonly int _displayZIndex, _intentZIndex;
        private readonly bool _displayZAsRelative, _intentZAsRelative;
        private readonly Vector2 _intentScale, _intentPivot;
        private readonly float _barHitboxLeft, _barHitboxRight;
        private readonly Control? _reticle;
        private readonly List<(TextureRect Corner, float Left)> _corners = new(4);
        private Control? _boundsStandIn;
        private PanelContainer? _orderBadge;
        private Label? _orderBadgeLabel;
        private int _orderBadgeNumber;
        public Vector2 LastSyncedVisualsScale;
        public float LastLaidOutBarWidth = -1f;
        public float LastLaidOutBarLeft = float.NaN;
        public int LastLaidOutPowerCount = -1;

        /// <summary>
        /// What the game adds to the hit box's width for this creature's health bar (<c>NHealthBar.UpdateLayoutForCreatureBounds</c>):
        /// nothing for a player, 24 for a monster less the monster's own reduction.
        /// </summary>
        public readonly float BarExtraWidth;

        /// <summary>The game's layout call failed for this creature: its health display stays as the game draws it.</summary>
        public bool StateDisplayLayoutFailed { get; private set; }

        /// <summary>The creature's parts drawn larger in portrait combat: its health display and what that holds, its hit box and its intents.</summary>
        public readonly Control? Display, Hitbox, Intents, Nameplate, HpBar, HpBarHitbox, PowerContainer;

        private CreatureDesktopState(Control creature, CombatReflection refl)
        {
            _position = creature.Position;
            _scale = creature.Scale;
            _pivotOffset = creature.PivotOffset;
            _zIndex = creature.ZIndex;
            Control? orbMgr = refl.CreatureOrbManagerProp?.GetValue(creature) as Control;
            _orbScale = orbMgr?.Scale ?? Vector2.One;
            _orbPosition = orbMgr?.Position ?? Vector2.Zero;
            _reticle = creature.GetNodeOrNull<Control>("%SelectionReticle");
            if (_reticle != null)
                foreach (Node child in _reticle.GetChildren())
                    if (child is TextureRect corner) _corners.Add((corner, corner.OffsetLeft));

            // In the creature's scene the health display (NCreatureStateDisplay) is the node named HealthBar; inside it the
            // bar itself (NHealthBar) has that name again.
            Display = creature.GetNodeOrNull<Control>("%HealthBar") ?? creature.GetNodeOrNull<Control>("HealthBar");
            Hitbox = creature.GetNodeOrNull<Control>("%Hitbox") ?? creature.GetNodeOrNull<Control>("Hitbox");
            Intents = creature.GetNodeOrNull<Control>("%Intents") ?? creature.GetNodeOrNull<Control>("Intents");
            Control? healthBar = Display?.GetNodeOrNull<Control>("%HealthBar") ?? Display?.GetNodeOrNull<Control>("HealthBar");
            HpBar = healthBar?.GetNodeOrNull<Control>("%HpBarContainer") ?? healthBar?.GetNodeOrNull<Control>("HpBarContainer");
            HpBarHitbox = Display?.GetNodeOrNull<Control>("%HpBarHitbox") ?? healthBar?.GetNodeOrNull<Control>("HpBarHitbox");
            Nameplate = Display?.GetNodeOrNull<Control>("%NameplateContainer") ?? Display?.GetNodeOrNull<Control>("NameplateContainer");
            PowerContainer = Display?.GetNodeOrNull<Control>("%PowerContainer") ?? Display?.GetNodeOrNull<Control>("PowerContainer");

            _displayScale = Display?.Scale ?? Vector2.One;
            _displayPivot = Display?.PivotOffset ?? Vector2.Zero;
            _displayZIndex = Display?.ZIndex ?? 0;
            _displayZAsRelative = Display?.ZAsRelative ?? true;
            _intentScale = Intents?.Scale ?? Vector2.One;
            _intentPivot = Intents?.PivotOffset ?? new Vector2(500f, 20f);
            _intentZIndex = Intents?.ZIndex ?? 0;
            _intentZAsRelative = Intents?.ZAsRelative ?? true;
            _barHitboxLeft = HpBarHitbox?.OffsetLeft ?? -138f;
            _barHitboxRight = HpBarHitbox?.OffsetRight ?? 120f;
            BarExtraWidth = refl.GetHealthBarExtraWidth(creature);
        }

        public static CreatureDesktopState Capture(Control creature, CombatReflection refl) => new(creature, refl);

        public void FitReticle(Rect2 inset)
        {
            if (_reticle == null || !GodotObject.IsInstanceValid(_reticle) || !_reticle.IsVisibleInTree() || _reticle.Modulate.A <= 0f) return;
            Transform2D transform = _reticle.GetGlobalTransformWithCanvas();
            if (Mathf.IsZeroApprox(transform.Determinant())) return;
            Rect2 limits = transform.AffineInverse() * inset;
            // The right corners are mirrored, so each corner's origin is its outside edge.
            foreach (var (corner, left) in _corners)
            {
                float x = _reticle.Size.X * corner.AnchorLeft + left;
                float target = Math.Clamp(x, limits.Position.X, limits.End.X);
                if (!Mathf.IsEqualApprox(corner.Position.X, target)) corner.Position = new Vector2(target, corner.Position.Y);
            }
        }

        /// <summary>Where the game stood the creature across the stage (its container's units; the stage's middle is 0).</summary>
        public float DesktopX => _position.X;

        /// <summary>Where the game placed the creature's orb manager in creature-local coordinates.</summary>
        public Vector2 OrbDesktopPosition => _orbPosition;

        /// <summary>Where a point of the creature (its own units) was in its container when the game laid it out.</summary>
        public Vector2 DesktopPoint(Vector2 local) => _position + _pivotOffset + _scale * (local - _pivotOffset);

        /// <summary>
        /// The hidden control that stands in for the creature's hit box when the health display is laid out again: the
        /// game reads its left edge on the canvas and its width. A child of the creature, so it goes when the creature
        /// does; null while the creature cannot take a child yet.
        /// </summary>
        public Control? EnsureBoundsStandIn(Control creature)
        {
            if (_boundsStandIn is { } known && GodotObject.IsInstanceValid(known) && known.IsInsideTree())
                return known;
            if (!creature.IsInsideTree() || !creature.IsNodeReady())
                return null;

            var standIn = new Control
            {
                Name = BoundsStandInName,
                Visible = false,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                FocusMode = Control.FocusModeEnum.None,
            };
            creature.AddChild(standIn);
            if (!standIn.IsInsideTree())
            {
                standIn.Free();
                return null;
            }
            _boundsStandIn = standIn;
            return standIn;
        }

        public void GiveUpStateDisplay(Control creature, CombatReflection refl)
        {
            StateDisplayLayoutFailed = true;
            RestoreStateDisplay();
            try
            {
                refl.InvokeUpdateBounds(creature);
            }
            catch (Exception)
            {
                // The game's own layout fails for this creature too: nothing more to put back.
            }
        }

        public void SyncOrderBadge(int orderNumber, float localX, float localY, float localWidth, float localHeight)
        {
            if (orderNumber <= 0)
            {
                RemoveOrderBadge();
                return;
            }
            if (Display == null || !GodotObject.IsInstanceValid(Display) || !Display.IsInsideTree() || !Display.IsNodeReady())
                return;

            if (_orderBadge == null || !GodotObject.IsInstanceValid(_orderBadge) || _orderBadgeLabel == null || !GodotObject.IsInstanceValid(_orderBadgeLabel))
            {
                var panel = new PanelContainer
                {
                    Name = OrderBadgeName,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    FocusMode = Control.FocusModeEnum.None,
                };
                var style = new StyleBoxFlat
                {
                    BgColor = new Color(0.11f, 0.11f, 0.11f, 0.90f),
                    BorderColor = new Color(0.58f, 0.58f, 0.58f, 0.85f),
                    ContentMarginLeft = 3f,
                    ContentMarginRight = 3f,
                    ContentMarginTop = 0f,
                    ContentMarginBottom = 0f,
                };
                style.SetBorderWidthAll(1);
                style.SetCornerRadiusAll(6);
                panel.AddThemeStyleboxOverride("panel", style);

                var label = new Label
                {
                    Name = "Numeral",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    FocusMode = Control.FocusModeEnum.None,
                };
                label.AddThemeColorOverride("font_color", new Color(0.92f, 0.92f, 0.92f, 1f));
                label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.78f));
                label.AddThemeConstantOverride("outline_size", 2);
                label.AddThemeFontSizeOverride("font_size", 18);
                if (FindDescendantFont(Display) is { } font)
                    label.AddThemeFontOverride("font", font);

                panel.AddChild(label);
                Display.AddChild(panel);
                if (!panel.IsInsideTree())
                {
                    panel.Free();
                    return;
                }
                _orderBadge = panel;
                _orderBadgeLabel = label;
                _orderBadgeNumber = 0;
            }

            if (_orderBadgeNumber != orderNumber)
            {
                _orderBadgeLabel.Text = orderNumber.ToString();
                _orderBadgeNumber = orderNumber;
            }

            var targetSize = new Vector2(localWidth, localHeight);
            var targetPos = new Vector2(localX, localY);
            if ((_orderBadge.CustomMinimumSize - targetSize).LengthSquared() > 0.25f)
                _orderBadge.CustomMinimumSize = targetSize;
            if ((_orderBadge.Size - targetSize).LengthSquared() > 0.25f)
                _orderBadge.Size = targetSize;
            if ((_orderBadge.Position - targetPos).LengthSquared() > 0.25f)
                _orderBadge.Position = targetPos;
            if (!_orderBadge.Visible)
                _orderBadge.Visible = true;
        }

        public void RemoveOrderBadge()
        {
            if (_orderBadge != null && GodotObject.IsInstanceValid(_orderBadge))
                _orderBadge.QueueFree();
            _orderBadge = null;
            _orderBadgeLabel = null;
            _orderBadgeNumber = 0;
        }

        private static Font? FindDescendantFont(Node? root)
        {
            if (root == null) return null;
            if (root is Label label)
                return label.GetThemeFont("font");
            foreach (Node child in root.GetChildren())
            {
                if (FindDescendantFont(child) is { } font)
                    return font;
            }
            return null;
        }

        private void RestoreStateDisplay()
        {
            RemoveOrderBadge();
            if (Display != null && GodotObject.IsInstanceValid(Display))
            {
                Display.Scale = _displayScale;
                Display.PivotOffset = _displayPivot;
                Display.ZAsRelative = _displayZAsRelative;
                Display.ZIndex = _displayZIndex;
            }
            if (HpBarHitbox != null && GodotObject.IsInstanceValid(HpBarHitbox))
            {
                HpBarHitbox.OffsetLeft = _barHitboxLeft;
                HpBarHitbox.OffsetRight = _barHitboxRight;
            }
            if (_boundsStandIn != null && GodotObject.IsInstanceValid(_boundsStandIn))
                _boundsStandIn.QueueFree();
            _boundsStandIn = null;
            LastLaidOutBarWidth = -1f;
            LastLaidOutBarLeft = float.NaN;
            LastLaidOutPowerCount = -1;
        }

        public void Restore(Control creature, CombatReflection refl)
        {
            foreach (var (corner, left) in _corners)
                if (GodotObject.IsInstanceValid(corner))
                    corner.Position += new Vector2(left - corner.OffsetLeft, 0f);
            // The larger health display and intents first: the game lays the display out again from the hit box below.
            RestoreStateDisplay();
            if (Intents != null && GodotObject.IsInstanceValid(Intents))
            {
                Intents.Scale = _intentScale;
                Intents.PivotOffset = _intentPivot;
                Intents.ZAsRelative = _intentZAsRelative;
                Intents.ZIndex = _intentZIndex;
            }

            creature.PivotOffset = _pivotOffset;
            creature.Scale = _scale;
            creature.Position = _position;
            creature.ZIndex = _zIndex;
            if (refl.CreatureOrbManagerProp?.GetValue(creature) is Control orbMgr)
            {
                orbMgr.Scale = _orbScale;
                orbMgr.Position = _orbPosition;
            }
            refl.InvokeUpdateBounds(creature);
        }
    }

    private sealed class CombatRoomState
    {
        public float? RearFeetY;
        public bool EndTurnInitialized;
        public Vector2? ProceedTarget;
        public readonly List<ulong> EnemySlotOrder = new();
        // Keep the middle enemy in place when one in front dies.
        public readonly float[] MiddleFrontHeight = new float[2];

        private readonly Vector2 _sceneScale, _scenePivot, _scenePos;
        private readonly Vector2 _bgScale;
        private readonly float _bgOffLeft, _bgOffTop, _bgOffRight, _bgOffBottom;
        private readonly Vector2 _layer00Scale, _layer00Pos;
        private readonly Vector2 _fgPos;
        private readonly float _energyAnchorTop, _energyAnchorBottom, _energyOffLeft, _energyOffTop, _energyOffRight, _energyOffBottom;
        private readonly Vector2 _energyScale;
        private readonly Vector2 _starScale, _starPos;
        private readonly Vector2 _foolScale, _foolPos;
        private readonly Vector2 _drawShow, _drawHide, _drawScale;
        private readonly Vector2 _discardShow, _discardHide, _discardScale;
        private readonly Vector2 _exhaustShow, _exhaustHide, _exhaustScale;

        private CombatRoomState(
            Vector2 sceneScale,
            Vector2 scenePivot,
            Vector2 scenePos,
            Vector2 bgScale,
            float bgOffLeft,
            float bgOffTop,
            float bgOffRight,
            float bgOffBottom,
            Vector2 layer00Scale,
            Vector2 layer00Pos,
            Vector2 fgPos,
            float energyAnchorTop,
            float energyAnchorBottom,
            float energyOffLeft,
            float energyOffTop,
            float energyOffRight,
            float energyOffBottom,
            Vector2 energyScale,
            Vector2 starScale,
            Vector2 starPos,
            Vector2 foolScale,
            Vector2 foolPos,
            Vector2 drawShow,
            Vector2 drawHide,
            Vector2 drawScale,
            Vector2 discardShow,
            Vector2 discardHide,
            Vector2 discardScale,
            Vector2 exhaustShow,
            Vector2 exhaustHide,
            Vector2 exhaustScale)
        {
            _sceneScale = sceneScale;
            _scenePivot = scenePivot;
            _scenePos = scenePos;
            _bgScale = bgScale;
            _bgOffLeft = bgOffLeft;
            _bgOffTop = bgOffTop;
            _bgOffRight = bgOffRight;
            _bgOffBottom = bgOffBottom;
            _layer00Scale = layer00Scale;
            _layer00Pos = layer00Pos;
            _fgPos = fgPos;
            _energyAnchorTop = energyAnchorTop;
            _energyAnchorBottom = energyAnchorBottom;
            _energyOffLeft = energyOffLeft;
            _energyOffTop = energyOffTop;
            _energyOffRight = energyOffRight;
            _energyOffBottom = energyOffBottom;
            _energyScale = energyScale;
            _starScale = starScale;
            _starPos = starPos;
            _foolScale = foolScale;
            _foolPos = foolPos;
            _drawShow = drawShow;
            _drawHide = drawHide;
            _drawScale = drawScale;
            _discardShow = discardShow;
            _discardHide = discardHide;
            _discardScale = discardScale;
            _exhaustShow = exhaustShow;
            _exhaustHide = exhaustHide;
            _exhaustScale = exhaustScale;
        }

        public static CombatRoomState Capture(Control room, CombatReflection refl)
        {
            Control? scene = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
            Control? bg = scene?.GetNodeOrNull<Control>("%BgContainer") ?? scene?.GetNodeOrNull<Control>("BgContainer");
            Control? bgRoot = null;
            if (bg != null)
            {
                foreach (Node child in bg.GetChildren())
                {
                    if (child is Control c) { bgRoot = c; break; }
                }
            }
            Control? layer00 = bgRoot?.GetNodeOrNull<Control>("Layer_00");
            Control? fg = bgRoot?.GetNodeOrNull<Control>("Foreground");

            Control? ui = room.GetNodeOrNull<Control>("%CombatUi") ?? room.GetNodeOrNull<Control>("CombatUi");
            Control? energyCont = ui?.GetNodeOrNull<Control>("%EnergyCounterContainer") ?? ui?.GetNodeOrNull<Control>("EnergyCounterContainer");
            Control? energy = (ui != null ? refl.EnergyCounterField?.GetValue(ui) as Control : null);
            Control? star = (ui != null ? refl.StarCounterField?.GetValue(ui) as Control : null);
            Control? fool = (ui != null ? refl.FoolCombatUiField?.GetValue(ui) as Control : null);
            Control? piles = ui?.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui?.GetNodeOrNull<Control>("CombatPileContainer");
            Control? draw = piles?.GetNodeOrNull<Control>("%DrawPile") ?? piles?.GetNodeOrNull<Control>("DrawPile");
            Control? discard = piles?.GetNodeOrNull<Control>("%DiscardPile") ?? piles?.GetNodeOrNull<Control>("DiscardPile");
            Control? exhaust = piles?.GetNodeOrNull<Control>("%ExhaustPile") ?? piles?.GetNodeOrNull<Control>("ExhaustPile");

            return new CombatRoomState(
                scene?.Scale ?? Vector2.One,
                scene?.PivotOffset ?? new Vector2(960f, 540f),
                scene?.Position ?? Vector2.Zero,
                bg?.Scale ?? Vector2.One,
                bg?.OffsetLeft ?? 23f,
                bg?.OffsetTop ?? 0f,
                bg?.OffsetRight ?? 23f,
                bg?.OffsetBottom ?? 0f,
                layer00?.Scale ?? Vector2.One,
                layer00?.Position ?? Vector2.Zero,
                fg?.Position ?? Vector2.Zero,
                energyCont?.AnchorTop ?? 1f,
                energyCont?.AnchorBottom ?? 1f,
                energyCont?.OffsetLeft ?? 100f,
                energyCont?.OffsetTop ?? -252f,
                energyCont?.OffsetRight ?? 100f,
                energyCont?.OffsetBottom ?? -252f,
                energy?.Scale ?? Vector2.One,
                star?.Scale ?? new Vector2(0.8f, 0.8f),
                star?.Position ?? Vector2.Zero,
                fool?.Scale ?? Vector2.One,
                fool?.Position ?? Vector2.Zero,
                ReadVec(refl.PileShowPosField, draw, new Vector2(15f, 985f)),
                ReadVec(refl.PileHidePosField, draw, new Vector2(-135f, 1085f)),
                draw?.Scale ?? Vector2.One,
                ReadVec(refl.PileShowPosField, discard, new Vector2(1586f, 985f)),
                ReadVec(refl.PileHidePosField, discard, new Vector2(1736f, 1085f)),
                discard?.Scale ?? Vector2.One,
                ReadVec(refl.PileShowPosField, exhaust, new Vector2(1590f, 790f)),
                ReadVec(refl.PileHidePosField, exhaust, new Vector2(1740f, 790f)),
                exhaust?.Scale ?? Vector2.One);
        }

        public void SyncEnemySlotOrder(
            List<Control> currentEnemies,
            Dictionary<ulong, CreatureDesktopState> creatures)
        {
            var entries = new EnemyDesktopEntry[currentEnemies.Count];
            for (int i = 0; i < currentEnemies.Count; i++)
            {
                ulong id = currentEnemies[i].GetInstanceId();
                float desktopX = creatures.TryGetValue(id, out CreatureDesktopState? cState)
                    ? cState.DesktopX
                    : currentEnemies[i].Position.X;
                entries[i] = new EnemyDesktopEntry(id, desktopX);
            }

            ulong[] updated = PortraitCombatMath.SyncEnemySlots(EnemySlotOrder, entries);
            EnemySlotOrder.Clear();
            EnemySlotOrder.AddRange(updated);
        }

        public void Restore(Control room, CombatReflection refl)
        {
            Control? scene = room.GetNodeOrNull<Control>("%CombatSceneContainer") ?? room.GetNodeOrNull<Control>("CombatSceneContainer");
            if (scene != null)
            {
                scene.PivotOffset = _scenePivot;
                scene.Scale = _sceneScale;
                scene.Position = _scenePos;

                if ((scene.GetNodeOrNull<Control>("%BgContainer") ?? scene.GetNodeOrNull<Control>("BgContainer")) is { } bg)
                {
                    bg.Scale = _bgScale;
                    bg.OffsetLeft = _bgOffLeft;
                    bg.OffsetTop = _bgOffTop;
                    bg.OffsetRight = _bgOffRight;
                    bg.OffsetBottom = _bgOffBottom;
                    foreach (Node child in bg.GetChildren())
                    {
                        if (child is not Control bgRoot) continue;
                        if (bgRoot.GetNodeOrNull<Control>("Layer_00") is { } l0)
                        {
                            l0.Scale = _layer00Scale;
                            l0.Position = _layer00Pos;
                        }
                        if (bgRoot.GetNodeOrNull<Control>("Foreground") is { } fg)
                            fg.Position = _fgPos;
                        break;
                    }
                    scene.Call("OnWindowChange");
                }

                if ((scene.GetNodeOrNull<Control>("%AllyContainer") ?? scene.GetNodeOrNull<Control>("AllyContainer")) is { } ally)
                    ally.Position = scene.Size * 0.5f;
                if ((scene.GetNodeOrNull<Control>("%EnemyContainer") ?? scene.GetNodeOrNull<Control>("EnemyContainer")) is { } enemy)
                    enemy.Position = scene.Size * 0.5f;
            }

            refl.RoomAdjustScaleMethod?.Invoke(room, null);

            if (refl.RoomCreatureNodesField?.GetValue(room) is IEnumerable creatures)
            {
                foreach (object? item in creatures)
                {
                    if (item is Control c && GodotObject.IsInstanceValid(c))
                        refl.InvokeUpdateBounds(c);
                }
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
                if (refl.EnergyCounterField?.GetValue(ui) is Control energy)
                    energy.Scale = _energyScale;
                if (refl.StarCounterField?.GetValue(ui) is Control star)
                {
                    star.Scale = _starScale;
                    star.Position = _starPos;
                }
                if (refl.FoolCombatUiField?.GetValue(ui) is Control fool)
                {
                    fool.Scale = _foolScale;
                    fool.Position = _foolPos;
                }

                if ((ui.GetNodeOrNull<Control>("%EndTurnButton") ?? ui.GetNodeOrNull<Control>("EndTurnButton")) is { } endTurn)
                {
                    endTurn.Scale = Vector2.One;
                    int btnState = Convert.ToInt32(refl.EndTurnStateField?.GetValue(endTurn) ?? 2);
                    PropertyInfo? posProp = btnState == 2 ? refl.EndTurnHidePosProp : refl.EndTurnShowPosProp;
                    if (posProp?.GetValue(endTurn) is Vector2 landscapePos)
                        endTurn.Position = landscapePos;
                }

                if ((ui.GetNodeOrNull<Control>("%PingButton") ?? ui.GetNodeOrNull<Control>("PingButton")) is { } pingBtn)
                {
                    PhoneHitArea.Remove(pingBtn);
                    pingBtn.Scale = Vector2.One;
                    int pState = Convert.ToInt32(refl.PingStateField?.GetValue(pingBtn) ?? 2);
                    PropertyInfo? pPos = pState == 2 ? refl.PingHidePosProp : refl.PingShowPosProp;
                    if (pPos?.GetValue(pingBtn) is Vector2 lp)
                        pingBtn.Position = lp;
                }

                if ((ui.GetNodeOrNull<Control>("%CombatPileContainer") ?? ui.GetNodeOrNull<Control>("CombatPileContainer")) is { } piles)
                {
                    Vector2 vpSize = room.GetViewportRect().Size;
                    if ((piles.GetNodeOrNull<Control>("%DrawPile") ?? piles.GetNodeOrNull<Control>("DrawPile")) is { } draw)
                    {
                        draw.Scale = _drawScale;
                        Vector2 show = new(15f, vpSize.Y - 95f);
                        Vector2 hide = show + new Vector2(-150f, 100f);
                        refl.PileShowPosField?.SetValue(draw, show);
                        refl.PileHidePosField?.SetValue(draw, hide);
                        if (draw.Visible) draw.Position = show;
                    }
                    if ((piles.GetNodeOrNull<Control>("%DiscardPile") ?? piles.GetNodeOrNull<Control>("DiscardPile")) is { } discard)
                    {
                        discard.Scale = _discardScale;
                        Vector2 show = new(vpSize.X - 94f, vpSize.Y - 95f);
                        Vector2 hide = show + new Vector2(150f, 100f);
                        refl.PileShowPosField?.SetValue(discard, show);
                        refl.PileHidePosField?.SetValue(discard, hide);
                        if (discard.Visible) discard.Position = show;
                    }
                    if ((piles.GetNodeOrNull<Control>("%ExhaustPile") ?? piles.GetNodeOrNull<Control>("ExhaustPile")) is { } exhaust)
                    {
                        exhaust.Scale = _exhaustScale;
                        refl.ExhaustSetAnimPositionsMethod?.Invoke(exhaust, null);
                        if (exhaust.Visible && refl.PileShowPosField?.GetValue(exhaust) is Vector2 show)
                            exhaust.Position = show;
                    }
                }

                if ((ui.GetNodeOrNull<Control>("%Hand") ?? ui.GetNodeOrNull<Control>("Hand")) is { } hand)
                {
                    refl.HandForceRefreshMethod?.Invoke(hand, null);
                }
            }

            if ((room.GetNodeOrNull<Control>("%ProceedButton") ?? room.GetNodeOrNull<Control>("ProceedButton")) is { } proceedBtn)
            {
                bool enabled = (bool)(refl.ButtonIsEnabledProp?.GetValue(proceedBtn) ?? false);
                PropertyInfo? prop = enabled ? refl.ProceedShowPosProp : refl.ProceedHidePosProp;
                if (prop?.GetValue(proceedBtn) is Vector2 p)
                    proceedBtn.Position = p;
            }
        }

        private static Vector2 ReadVec(FieldInfo? field, object? target, Vector2 fallback) =>
            target != null && field?.GetValue(target) is Vector2 v ? v : fallback;
    }
}
