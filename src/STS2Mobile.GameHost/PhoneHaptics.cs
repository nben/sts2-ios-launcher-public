using System;
using System.Collections.Generic;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// In-game iOS Taptic feedback gated by <see cref="PhoneGraphicsSettings.HapticsEnabled"/>.
/// Listens to card play, aiming at a target, End Turn and map travel; nothing fires after Detach.
/// </summary>
internal sealed class PhoneHaptics
{
    private const string EndTurnTypeName = "MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton";
    private const string MapPointTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapPoint";
    private const string TargetManagerTypeName = "MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager";
    private const string CardPlayBaseName = "NCardPlay";

    /// <summary>Controlled by <see cref="PhoneGraphics"/> from <c>phone-graphics.json</c>.</summary>
    public static bool Enabled { get; set; } = true;

    private readonly HashSet<ulong> _wired = new();
    private ulong _lastHoveredTarget;
    private bool _detached;

    public static void Selection()
    {
        if (Enabled && SafeAreaCanvas.IsPortrait) DeviceHaptics.Selection();
    }

    public static void LightTap()
    {
        if (Enabled && SafeAreaCanvas.IsPortrait) DeviceHaptics.LightTap();
    }

    public static void PrimaryTap()
    {
        if (Enabled && SafeAreaCanvas.IsPortrait) DeviceHaptics.PrimaryTap();
    }

    public static void Success()
    {
        if (Enabled && SafeAreaCanvas.IsPortrait) DeviceHaptics.Success();
    }

    public static void Warning()
    {
        if (Enabled && SafeAreaCanvas.IsPortrait) DeviceHaptics.Warning();
    }

    public void OnNodeAdded(Node node)
    {
        if (_detached || !SafeAreaCanvas.IsPortrait || !GodotObject.IsInstanceValid(node)) return;
        Type type = node.GetType();
        string? fullName = type.FullName;
        if (fullName == EndTurnTypeName)
        {
            WireControlRelease(node, PrimaryTap);
            return;
        }
        if (fullName == MapPointTypeName || type.BaseType?.FullName == MapPointTypeName)
        {
            WireControlRelease(node, LightTap);
            return;
        }
        if (fullName == TargetManagerTypeName)
        {
            WireTargetManager(node);
            return;
        }
        if (type.Name == CardPlayBaseName || type.BaseType?.Name == CardPlayBaseName)
        {
            WireCardPlay(node);
        }
    }

    public void Detach()
    {
        _detached = true;
        _wired.Clear();
        _lastHoveredTarget = 0;
    }

    private void WireControlRelease(Node node, Action haptic)
    {
        ulong id = node.GetInstanceId();
        if (!_wired.Add(id)) return;
        try
        {
            if (node.HasSignal("Released"))
                node.Connect("Released", Callable.From((Control _) => { if (!_detached) haptic(); }));
            node.TreeExiting += () => _wired.Remove(id);
        }
        catch (Exception)
        {
            _wired.Remove(id);
        }
    }

    private void WireTargetManager(Node manager)
    {
        ulong id = manager.GetInstanceId();
        if (!_wired.Add(id)) return;
        try
        {
            if (manager.HasSignal("CreatureHovered"))
            {
                manager.Connect("CreatureHovered", Callable.From((Node creature) =>
                {
                    if (_detached || !GodotObject.IsInstanceValid(creature)) return;
                    ulong targetId = creature.GetInstanceId();
                    if (targetId == _lastHoveredTarget) return;
                    _lastHoveredTarget = targetId;
                    LightTap();
                }));
            }
            if (manager.HasSignal("TargetingEnded"))
            {
                manager.Connect("TargetingEnded", Callable.From(() => _lastHoveredTarget = 0));
            }
            manager.TreeExiting += () =>
            {
                _wired.Remove(id);
                _lastHoveredTarget = 0;
            };
        }
        catch (Exception)
        {
            _wired.Remove(id);
        }
    }

    private void WireCardPlay(Node play)
    {
        ulong id = play.GetInstanceId();
        if (!_wired.Add(id)) return;
        try
        {
            if (play.HasSignal("Finished"))
            {
                play.Connect("Finished", Callable.From((bool success) =>
                {
                    if (!_detached && success) PrimaryTap();
                }));
            }
            play.TreeExiting += () => _wired.Remove(id);
        }
        catch (Exception)
        {
            _wired.Remove(id);
        }
    }
}
