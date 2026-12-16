using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// The game's combat members that the portrait and landscape combat layouts read and call, found once by name, as the host
/// compiles against a stub that names only what it must.
/// </summary>
internal sealed class CombatReflection
{
    private readonly PropertyInfo? _combatRoomInstanceProp;
    private readonly PropertyInfo? _combatMgrInstanceProp;
    private readonly PropertyInfo? _combatMgrInProgressProp;

    public readonly FieldInfo? RoomCreatureNodesField;
    public readonly MethodInfo? RoomAdjustScaleMethod;

    public readonly FieldInfo? EnergyCounterField;
    public readonly FieldInfo? StarCounterField;
    public readonly FieldInfo? FoolCombatUiField;

    public readonly PropertyInfo? HandInCardPlayProp;
    public readonly FieldInfo? HandCurrentCardPlayField;
    public readonly PropertyInfo? CardPlayHolderProp;
    public readonly FieldInfo? HandIsDisabledField;
    public readonly FieldInfo? HandDraggedIndexField;
    public readonly PropertyInfo? HandFocusedHolderProp;
    public readonly PropertyInfo? HandCurrentModeProp;
    public readonly MethodInfo? HandForceRefreshMethod;

    public readonly PropertyInfo? CardHolderCardNodeProp;
    public readonly FieldInfo? HolderTargetPosField;
    public readonly FieldInfo? HolderTargetScaleField;
    public readonly FieldInfo? HolderTargetAngleField;
    public readonly MethodInfo? HolderSetTargetPosMethod;
    public readonly MethodInfo? HolderSetTargetScaleMethod;
    public readonly MethodInfo? HolderSetTargetAngleMethod;
    public readonly MethodInfo? HolderSetScaleInstantlyMethod;
    public readonly MethodInfo? HolderSetAngleInstantlyMethod;
    public readonly PropertyInfo? HolderGlowGoldProp;
    public readonly PropertyInfo? HolderGlowRedProp;

    public readonly PropertyInfo? CardBodyProp;
    public readonly PropertyInfo? CardHighlightProp;
    public readonly PropertyInfo? CardModelProp;
    public readonly PropertyInfo? CardDisplayingPileProp;
    public readonly FieldInfo? CardEnergyLabelField;
    public readonly FieldInfo? CardUnplayableEnergyIconField;
    public readonly MethodInfo? CardUpdateEnergyCostMethod;
    public readonly MethodInfo? CardModelCanPlayMethod;
    public readonly FieldInfo? HighlightTweenField;

    public readonly FieldInfo? EndTurnStateField;
    public readonly FieldInfo? EndTurnPosTweenField;
    public readonly PropertyInfo? EndTurnShowPosProp;
    public readonly PropertyInfo? EndTurnHidePosProp;

    public readonly FieldInfo? PingStateField;
    public readonly FieldInfo? PingPosTweenField;
    public readonly PropertyInfo? PingShowPosProp;
    public readonly PropertyInfo? PingHidePosProp;

    public readonly PropertyInfo? ButtonIsEnabledProp;
    public readonly FieldInfo? ProceedAnimTweenField;
    public readonly PropertyInfo? ProceedShowPosProp;
    public readonly PropertyInfo? ProceedHidePosProp;

    public readonly FieldInfo? PileShowPosField;
    public readonly FieldInfo? PileHidePosField;
    public readonly FieldInfo? PilePosTweenField;
    public readonly MethodInfo? ExhaustSetAnimPositionsMethod;

    public readonly PropertyInfo? CreatureEntityProp;
    public readonly PropertyInfo? CreatureVisualsProp;
    public readonly PropertyInfo? CreatureOrbManagerProp;
    public readonly PropertyInfo? OrbManagerIsLocalProp;
    private readonly MethodInfo? _creatureUpdateBoundsMethod;
    private readonly MethodInfo? _stateDisplaySetBoundsMethod;
    private readonly MethodInfo? _powerContainerSetBoundsMethod;
    private bool _stateDisplayFailureLogged;
    public readonly PropertyInfo? EntityIsPlayerProp;
    private readonly PropertyInfo? _entitySideProp;
    private readonly PropertyInfo? _entityPlayerProp;
    private readonly PropertyInfo? _entityMonsterProp;
    private readonly PropertyInfo? _monsterBarReductionProp;
    private readonly PropertyInfo? _playerCombatStateProp;
    private readonly PropertyInfo? _orbQueueProp;
    private readonly PropertyInfo? _orbCapacityProp;
    private readonly PropertyInfo? _visualsBoundsProp;

    public CombatReflection(Assembly sts2)
    {
        const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        Type? combatRoomType = sts2.GetType(PortraitCombatLayout.CombatRoomTypeName);
        _combatRoomInstanceProp = combatRoomType?.GetProperty("Instance", StaticAll);
        RoomCreatureNodesField = FindField(combatRoomType, "_creatureNodes");
        RoomAdjustScaleMethod = combatRoomType?.GetMethod("AdjustCreatureScaleForAspectRatio", InstAll);

        Type? combatMgrType = sts2.GetType("MegaCrit.Sts2.Core.Combat.CombatManager");
        _combatMgrInstanceProp = combatMgrType?.GetProperty("Instance", StaticAll);
        _combatMgrInProgressProp = combatMgrType?.GetProperty("IsInProgress", InstAll);

        Type? combatUiType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCombatUi");
        EnergyCounterField = FindField(combatUiType, "_energyCounter");
        StarCounterField = FindField(combatUiType, "_starCounter");
        FoolCombatUiField = FindField(combatUiType, "_foolCombatUi");

        Type? handType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand");
        HandInCardPlayProp = handType?.GetProperty("InCardPlay", InstAll);
        HandCurrentCardPlayField = FindField(handType, "_currentCardPlay");
        CardPlayHolderProp = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay")?.GetProperty("Holder", InstAll);
        HandIsDisabledField = FindField(handType, "_isDisabled");
        HandDraggedIndexField = FindField(handType, "_draggedHolderIndex");
        HandFocusedHolderProp = handType?.GetProperty("FocusedHolder", InstAll);
        HandCurrentModeProp = handType?.GetProperty("CurrentMode", InstAll);
        HandForceRefreshMethod = handType?.GetMethod("ForceRefreshCardIndices", InstAll);

        Type? handHolderType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder");
        CardHolderCardNodeProp = FindProperty(handHolderType, "CardNode");
        HolderTargetPosField = FindField(handHolderType, "_targetPosition");
        HolderTargetScaleField = FindField(handHolderType, "_targetScale");
        HolderTargetAngleField = FindField(handHolderType, "_targetAngle");
        HolderSetTargetPosMethod = handHolderType?.GetMethod("SetTargetPosition", InstAll);
        HolderSetTargetScaleMethod = handHolderType?.GetMethod("SetTargetScale", InstAll);
        HolderSetTargetAngleMethod = handHolderType?.GetMethod("SetTargetAngle", InstAll);
        HolderSetScaleInstantlyMethod = handHolderType?.GetMethod("SetScaleInstantly", InstAll);
        HolderSetAngleInstantlyMethod = handHolderType?.GetMethod("SetAngleInstantly", InstAll);
        HolderGlowGoldProp = FindProperty(handHolderType, "ShouldGlowGold");
        HolderGlowRedProp = FindProperty(handHolderType, "ShouldGlowRed");

        Type? cardType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.NCard");
        CardBodyProp = FindProperty(cardType, "Body");
        CardHighlightProp = FindProperty(cardType, "CardHighlight");
        CardModelProp = FindProperty(cardType, "Model");
        CardDisplayingPileProp = FindProperty(cardType, "DisplayingPile");
        CardEnergyLabelField = FindField(cardType, "_energyLabel");
        CardUnplayableEnergyIconField = FindField(cardType, "_unplayableEnergyIcon");
        CardUpdateEnergyCostMethod = cardType?.GetMethod("UpdateEnergyCostColor", InstAll);

        Type? cardModelType = sts2.GetType("MegaCrit.Sts2.Core.Models.CardModel");
        CardModelCanPlayMethod = cardModelType?.GetMethod("CanPlay", InstAll, null, Type.EmptyTypes, null);

        Type? highlightType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Cards.NCardHighlight");
        HighlightTweenField = FindField(highlightType, "_curTween");

        Type? endTurnType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton");
        EndTurnStateField = FindField(endTurnType, "_state");
        EndTurnPosTweenField = FindField(endTurnType, "_positionTween");
        EndTurnShowPosProp = FindProperty(endTurnType, "ShowPos");
        EndTurnHidePosProp = FindProperty(endTurnType, "HidePos");

        Type? pingType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NPingButton");
        PingStateField = FindField(pingType, "_state");
        PingPosTweenField = FindField(pingType, "_positionTween");
        PingShowPosProp = FindProperty(pingType, "ShowPos");
        PingHidePosProp = FindProperty(pingType, "HidePos");

        Type? proceedType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NProceedButton");
        ButtonIsEnabledProp = FindProperty(proceedType, "IsEnabled");
        ProceedAnimTweenField = FindField(proceedType, "_animTween");
        ProceedShowPosProp = FindProperty(proceedType, "ShowPos");
        ProceedHidePosProp = FindProperty(proceedType, "HidePos");

        Type? pileBaseType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCombatCardPile");
        PileShowPosField = FindField(pileBaseType, "_showPosition");
        PileHidePosField = FindField(pileBaseType, "_hidePosition");
        PilePosTweenField = FindField(pileBaseType, "_positionTween");

        Type? exhaustType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NExhaustPileButton");
        ExhaustSetAnimPositionsMethod = exhaustType?.GetMethod("SetAnimInOutPositions", InstAll);

        Type? creatureNodeType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCreature");
        CreatureEntityProp = FindProperty(creatureNodeType, "Entity");
        CreatureVisualsProp = FindProperty(creatureNodeType, "Visuals");
        CreatureOrbManagerProp = FindProperty(creatureNodeType, "OrbManager");
        OrbManagerIsLocalProp = FindProperty(sts2.GetType("MegaCrit.Sts2.Core.Nodes.Orbs.NOrbManager"), "IsLocal");
        _creatureUpdateBoundsMethod = creatureNodeType?.GetMethod("UpdateBounds", InstAll, null, [typeof(Node)], null);

        Type? stateDisplayType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCreatureStateDisplay");
        _stateDisplaySetBoundsMethod = stateDisplayType?.GetMethod("SetCreatureBounds", InstAll, null, [typeof(Control)], null);
        Type? powerContainerType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer");
        _powerContainerSetBoundsMethod = powerContainerType?.GetMethod("SetCreatureBounds", InstAll, null, [typeof(Control)], null);

        Type? entityType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Creatures.Creature");
        EntityIsPlayerProp = FindProperty(entityType, "IsPlayer");
        _entitySideProp = FindProperty(entityType, "Side");
        _entityPlayerProp = FindProperty(entityType, "Player");
        _entityMonsterProp = FindProperty(entityType, "Monster");
        _monsterBarReductionProp = FindProperty(sts2.GetType("MegaCrit.Sts2.Core.Models.MonsterModel"), "HpBarSizeReduction");

        Type? playerType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Players.Player");
        _playerCombatStateProp = FindProperty(playerType, "PlayerCombatState");

        Type? pcsType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState");
        _orbQueueProp = FindProperty(pcsType, "OrbQueue");

        Type? orbQueueType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Orbs.OrbQueue");
        _orbCapacityProp = FindProperty(orbQueueType, "Capacity");

        Type? visualsType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NCreatureVisuals");
        _visualsBoundsProp = FindProperty(visualsType, "Bounds");
    }

    public Node? GetActiveCombatRoom() => _combatRoomInstanceProp?.GetValue(null) as Node;

    public bool IsCombatInProgress()
    {
        object? inst = _combatMgrInstanceProp?.GetValue(null);
        return inst != null && (bool)(_combatMgrInProgressProp?.GetValue(inst) ?? false);
    }

    public bool CanCardPlay(Control? cardNode)
    {
        if (cardNode == null) return true;
        object? model = CardModelProp?.GetValue(cardNode);
        if (model == null) return true;
        return (bool)(CardModelCanPlayMethod?.Invoke(model, null) ?? true);
    }

    public bool IsPlayerSide(object entity)
    {
        object? side = _entitySideProp?.GetValue(entity);
        return side != null && Convert.ToInt32(side) == 1; // CombatSide.Player is 1.
    }

    public int CreatureOrbCapacity(Control creature)
    {
        object? entity = CreatureEntityProp?.GetValue(creature);
        object? player = entity != null ? _entityPlayerProp?.GetValue(entity) : null;
        object? pcs = player != null ? _playerCombatStateProp?.GetValue(player) : null;
        object? orbQueue = pcs != null ? _orbQueueProp?.GetValue(pcs) : null;
        return orbQueue != null ? Convert.ToInt32(_orbCapacityProp?.GetValue(orbQueue) ?? 0) : 0;
    }

    public bool CreatureHasOrbs(Control creature) => CreatureOrbCapacity(creature) > 0;

    public Vector2 GetCreatureRawBoundsSize(Control creature)
    {
        if (CreatureVisualsProp?.GetValue(creature) is Node visuals &&
            _visualsBoundsProp?.GetValue(visuals) is Control bounds)
        {
            return bounds.Size;
        }
        return new Vector2(220f, 220f);
    }

    public Vector2 GetCreatureVisualsScale(Control creature) =>
        CreatureVisualsProp?.GetValue(creature) is Node2D visuals ? visuals.Scale : Vector2.One;

    public void InvokeUpdateBounds(Control creature)
    {
        if (CreatureVisualsProp?.GetValue(creature) is Node visuals)
            _creatureUpdateBoundsMethod?.Invoke(creature, [visuals]);
    }

    /// <summary>The width the game adds to a creature's hit box for its health bar: 24 less the monster's reduction, none for a player.</summary>
    public float GetHealthBarExtraWidth(Control creature)
    {
        object? entity = CreatureEntityProp?.GetValue(creature);
        object? monster = entity != null ? _entityMonsterProp?.GetValue(entity) : null;
        if (monster == null)
            return 0f;
        return 24f - (_monsterBarReductionProp?.GetValue(monster) is float reduction ? reduction : 0f);
    }

    /// <summary>
    /// Whether a creature's health display can be laid out for other bounds than its hit box. Without that the display
    /// keeps the game's scale: scaled up with the game's own layout it would be far wider than its creature.
    /// </summary>
    public bool CanLayOutStateDisplay => _stateDisplaySetBoundsMethod != null;

    /// <summary><c>NCreatureStateDisplay.SetCreatureBounds</c>: places the bar, block, name and powers for these bounds.</summary>
    public bool LayOutStateDisplay(Control display, Control bounds)
    {
        if (_stateDisplaySetBoundsMethod == null)
            return false;
        try
        {
            _stateDisplaySetBoundsMethod.Invoke(display, [bounds]);
            return true;
        }
        catch (Exception error)
        {
            if (!_stateDisplayFailureLogged)
                GD.PrintErr("Portrait health display layout failed: ", (error.InnerException ?? error).Message);
            _stateDisplayFailureLogged = true;
            return false;
        }
    }

    /// <summary><c>NPowerContainer.SetCreatureBounds</c>: wraps the power icons to the width of these bounds.</summary>
    public void LayOutPowerContainer(Control powerContainer, Control bounds)
    {
        try
        {
            _powerContainerSetBoundsMethod?.Invoke(powerContainer, [bounds]);
        }
        catch (Exception error)
        {
            GD.PrintErr("Portrait power layout failed: ", (error.InnerException ?? error).Message);
        }
    }

    private static FieldInfo? FindField(Type? type, string name)
    {
        for (Type? t = type; t != null; t = t.BaseType)
        {
            FieldInfo? f = t.GetField(
                name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (f != null) return f;
        }
        return null;
    }

    private static PropertyInfo? FindProperty(Type? type, string name)
    {
        for (Type? t = type; t != null; t = t.BaseType)
        {
            PropertyInfo? p = t.GetProperty(
                name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (p != null) return p;
        }
        return null;
    }
}
