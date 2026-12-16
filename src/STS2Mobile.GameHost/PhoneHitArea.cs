using System.Collections.Generic;
using Godot;

namespace STS2Mobile.GameHost;

/// <summary>
/// A larger touch area than a control's picture: an invisible child that reaches past the control's box and
/// passes what it gets to the control. The game's buttons follow the pointer entering and leaving and take presses
/// through gui input, both of which reach a parent through a child that passes them on, so the control behaves as if
/// it were that large. Use it directly on a plain control; on a container, attach the pad to an existing non-container
/// descendant so the container does not lay the pad out as one of its own children.
/// Whether a control is a container is asked of the engine (IsContainer): many of the game's buttons are container
/// nodes whose script class derives from a plain control, so a C# type test says no for them.
/// </summary>
internal static class PhoneHitArea
{
    public const string NodeName = "PhoneHitArea";

    /// <summary>The child a container's touch area hangs from when hosted under an intermediate holder.</summary>
    public const string HolderName = "PortraitHitPadHolder";

    /// <summary>The touch area node hosted inside an existing non-container descendant of a Godot Container.</summary>
    public const string ContainerPadName = "PhoneContainerHitArea";

    private static readonly Dictionary<ulong, ulong> ContainerPads = new();

    /// <summary>The control's larger touch area, when it has one that is shown.</summary>
    public static Control? Of(Control target)
    {
        if ((target.GetNodeOrNull<Control>(NodeName) ?? target.GetNodeOrNull<Control>(HolderName + "/" + NodeName)) is { } area
            && area.IsVisibleInTree())
            return area;
        if (GetContainerPad(target) is { } containerPad && containerPad.IsVisibleInTree())
            return containerPad;
        return null;
    }

    public static Control? GetContainerPad(Control target)
    {
        ulong targetId = target.GetInstanceId();
        if (!ContainerPads.TryGetValue(targetId, out ulong padId)) return null;
        if (GodotObject.InstanceFromId(padId) is Control pad && GodotObject.IsInstanceValid(pad) && !pad.IsQueuedForDeletion())
            return pad;
        ContainerPads.Remove(targetId);
        return null;
    }

    public static void RegisterContainerPad(Control target, Control pad) =>
        ContainerPads[target.GetInstanceId()] = pad.GetInstanceId();

    /// <summary>Whether the engine lays this control's children out itself, whatever its script class derives from.</summary>
    public static bool IsContainer(Control control) => control.IsClass("Container");

    public static bool IsPadNode(Node node)
    {
        string name = node.Name;
        return name == NodeName || name == ContainerPadName || name == HolderName;
    }

    /// <summary>Makes the touch area reach this far past each side of the control's box, in the control's own units.</summary>
    public static void Grow(Control target, float left, float top, float right, float bottom)
    {
        if (IsContainer(target)) return;
        Control? area = target.GetNodeOrNull<Control>(NodeName);
        if (area == null)
        {
            area = new Control
            {
                Name = NodeName,
                MouseFilter = Control.MouseFilterEnum.Pass,
                FocusMode = Control.FocusModeEnum.None,
            };
            target.AddChild(area);
        }
        area.Visible = true;
        area.AnchorLeft = 0f;
        area.AnchorTop = 0f;
        area.AnchorRight = 1f;
        area.AnchorBottom = 1f;
        area.OffsetLeft = -left;
        area.OffsetTop = -top;
        area.OffsetRight = right;
        area.OffsetBottom = bottom;
    }

    /// <summary>Takes the larger touch area away again.</summary>
    public static void Remove(Control target)
    {
        if (target.GetNodeOrNull<Control>(NodeName) is { } area)
            area.Visible = false;
        if (ContainerPads.Remove(target.GetInstanceId(), out ulong padId) &&
            GodotObject.InstanceFromId(padId) is Control containerPad &&
            GodotObject.IsInstanceValid(containerPad) &&
            !containerPad.IsQueuedForDeletion())
        {
            containerPad.Visible = false;
            containerPad.GetParent()?.RemoveChild(containerPad);
            containerPad.QueueFree();
        }
    }

    public static void PruneDead()
    {
        var dead = new List<ulong>();
        foreach ((ulong targetId, ulong padId) in ContainerPads)
        {
            if (!GodotObject.IsInstanceIdValid(targetId) || !GodotObject.IsInstanceIdValid(padId))
                dead.Add(targetId);
        }
        foreach (ulong id in dead) ContainerPads.Remove(id);
    }
}
