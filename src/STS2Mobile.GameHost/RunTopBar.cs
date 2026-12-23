using System;
using Godot;

namespace STS2Mobile.GameHost;

internal static class RunTopBar
{
    public const string Tray = "PotionMarginifier";

    public static bool IsBlitz(Control bar) =>
        bar.GetNodeOrNull<Control>("%BlitzMapPoints")?.GetChildCount() > 0;

    public static int RelicSpacing(int count, float available, float art, float gap, float target)
    {
        float pitch = MathF.Floor(available / Math.Max(1, count));
        return (int)Math.Max(gap, Math.Min(target, pitch) - art);
    }

    public static void FitModifiers(Control modifiers, float width, float height, int rows, Action<Control> capture)
    {
        int columns = (modifiers.GetChildCount() + rows - 1) / rows;
        float slot = Math.Min(PortraitBands.MinTarget, MathF.Floor(width / columns));
        modifiers.CustomMinimumSize = new Vector2(columns * slot, rows * height);
        foreach (Control item in modifiers.GetChildren())
        {
            capture(item);
            item.CustomMinimumSize = new Vector2(slot / rows, height);
            if (item.GetNodeOrNull<Control>("Icon") is not { } icon) continue;
            capture(icon);
            icon.PivotOffset = icon.Size * 0.5f;
            icon.Scale = Vector2.One * (Math.Min(Math.Min(height, slot) - 8f, 76f) / 48f);
        }
        modifiers.ResetSize();
    }

    // The game navigates the direct children of its HBox. Wrap them after it sorts without changing their parent.
    public static void WrapModifiers(Container modifiers)
    {
        int count = modifiers.GetChildCount();
        if (count == 0 || modifiers.GetChild(0) is not Control first) return;
        float height = first.CustomMinimumSize.Y;
        if (height <= 0f || modifiers.CustomMinimumSize.Y < 2f * height) return;
        int columns = (count + 1) / 2;
        float width = modifiers.CustomMinimumSize.X / columns;
        for (int i = 0; i < count; i++)
        {
            Control button = modifiers.GetChild<Control>(i);
            button.Size = new Vector2(width, height);
            button.Position = new Vector2(i % columns * width, i / columns * height);
        }
    }

    public static int FitBoss(Control boss, int size, Action<Control> capture)
    {
        if (boss.GetNodeOrNull<Control>("Icon") is not { } first) return 0;
        capture(first);
        first.CustomMinimumSize = new Vector2(size, size);
        foreach (Node child in first.GetChildren())
        {
            if (child is not TextureRect { Visible: true } second || second.Name == "Outline" || second.IsQueuedForDeletion()) continue;
            capture(second);
            // The game overlaps the two 44-unit icons by 14 units.
            second.Position = new Vector2(size - 14f, second.Position.Y);
            return (int)MathF.Ceiling(second.Size.X * second.Scale.X - 14f);
        }
        return 0;
    }

    public static void RestoreTray(Control bar)
    {
        if (bar.GetNodeOrNull<Control>(Tray) is not { } tray || bar.GetNodeOrNull<Control>("LeftAlignedStuff") is not { } left) return;
        tray.Reparent(left, keepGlobalTransform: false);
        if (left.GetNodeOrNull<Control>("TopBarGold") is { } gold)
            left.MoveChild(tray, gold.GetIndex() + 1);
    }

    public static void RestoreSave(Control bar)
    {
        if (bar.GetNodeOrNull<Control>("SaveIndicator") is not { } save || bar.GetNodeOrNull<Control>("RightAlignedStuff") is not { } right) return;
        save.Reparent(right, keepGlobalTransform: false);
        right.MoveChild(save, 0);
    }

    public static void Restore(Control bar)
    {
        RestoreTray(bar);
        RestoreSave(bar);
        if (bar.GetNodeOrNull<Control>("Modifiers") is { } modifiers && bar.GetNodeOrNull<Control>("LeftAlignedStuff") is { } leftMods)
            modifiers.Reparent(leftMods, keepGlobalTransform: false);
        if (bar.GetNodeOrNull<Control>("RoomIcons") is { } rooms && bar.GetNodeOrNull<Control>("LeftAlignedStuff") is { } leftRooms)
        {
            rooms.Reparent(leftRooms, keepGlobalTransform: false);
            if (leftRooms.GetNodeOrNull<Control>("Modifiers") is { } modsNode)
                leftRooms.MoveChild(rooms, modsNode.GetIndex());
        }
        if (bar.GetNodeOrNull<Control>("TimerContainer") is { } timer && bar.GetNodeOrNull<Control>("RightAlignedStuff") is { } rightTimer)
        {
            timer.Reparent(rightTimer, keepGlobalTransform: false);
            if (rightTimer.GetNodeOrNull<Control>("Map") is { } map)
                rightTimer.MoveChild(timer, map.GetIndex());
        }
    }
}
