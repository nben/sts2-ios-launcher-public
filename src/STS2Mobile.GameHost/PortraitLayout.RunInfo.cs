using Godot;

namespace STS2Mobile.GameHost;

internal sealed partial class PortraitLayout
{
    private const float ModifierHeight = 112f;
    private const float WrappedModifierHeight = 100f;
    private const float ModifierInset = 16f;
    private const float ModifierSaveSpace = 252f;
    private float _runInfoHeight;
    internal static float RunInfoHeight => Current?._runInfoHeight ?? 0f;

    private void MeasureRunInfo(bool clearTop)
    {
        _runInfoHeight = 0f;
        if (_runTopBarId == 0 || GodotObject.InstanceFromId(_runTopBarId) is not Control bar || !bar.IsInsideTree()) return;
        bool blitz = RunTopBar.IsBlitz(bar);
        if (blitz) _runInfoHeight += BlitzMapLayout.RowHeight;
        int modifiers = bar.GetNodeOrNull<Control>("%Modifiers")?.GetChildCount() ?? 0;
        int potions = BeltCount(bar);
        if (!blitz && potions >= 6)
        {
            _runInfoHeight = modifiers > 0 ? 2f * WrappedModifierHeight : ModifierHeight;
            return;
        }
        bool besideSave = !blitz && potions is 4 or 5;
        if (modifiers > 0 || (besideSave && !clearTop))
            _runInfoHeight += ModifierRows(modifiers, ModifierWidth(bar, besideSave)) == 2
                ? 2f * WrappedModifierHeight : ModifierHeight;
    }

    private static float ModifierWidth(Control bar, bool besideSave) =>
        bar.Size.X - ModifierInset - (besideSave ? ModifierSaveSpace : ModifierInset);

    private static int ModifierRows(int count, float width) => count * 80f > width ? 2 : 1;

    private static int BeltCount(Control bar) =>
        bar.GetNodeOrNull<Control>("%PotionContainer/MarginContainer/PotionHolders")?.GetChildCount() ?? 0;

    private void LayoutRunInfo(Control bar, float capHeight, Control? belt, Control? rooms, HBoxContainer stats, float rightWidth)
    {
        if (bar.GetNodeOrNull<Control>("../DebugInfo") is { } info)
        {
            var original = Capture(info, captureVisible: false);
            float lift = Mathf.Max(0f, MinCapHeight - capHeight);
            info.OffsetTop = original.InitialOffsetTop - lift;
            info.OffsetBottom = original.InitialOffsetBottom - lift;
        }
        float width = bar.Size.X;
        float row = capHeight + PortraitBands.BaseHeight;
        bool blitz = RunTopBar.IsBlitz(bar);
        int slots = BeltCount(bar);
        bool full = !blitz && slots is 4 or 5;
        _blitzMap.Track(bar, true, row);
        if (blitz) row += BlitzMapLayout.RowHeight;
        float left = (belt?.Position.X ?? 0) + (belt?.Size.X ?? 0) + 10f;
        float right = rooms is { Visible: true } ? width + rooms.OffsetLeft - 24f : width - 16f;
        float centreY = capHeight + PortraitBands.TopBarRowHeight + 68f;
        Control? modifiers = bar.GetNodeOrNull<Control>("%Modifiers");
        int count = modifiers?.GetChildCount() ?? 0;
        bool besideRooms = !blitz && slots >= 6 && count > 0;
        if (modifiers != null && count > 0) MoveToBar(modifiers);
        float statsEnd = width - rightWidth - 18f;
        if (bar.GetNodeOrNull<Control>("%TimerContainer") is { } timer)
        {
            MoveToBar(timer);
            timer.ResetSize();
            timer.Position = new Vector2(statsEnd - timer.Size.X, capHeight + (PortraitBands.TopBarRowHeight - timer.Size.Y) * 0.5f);
            if (timer.Visible) statsEnd = timer.Position.X - 8f;
        }
        // Larger health and gold values can widen the row during a fight.
        stats.PivotOffset = new Vector2(0f, stats.Size.Y * 0.5f);
        float availableStats = statsEnd - stats.Position.X;
        if (blitz && slots >= 7) availableStats -= 210f;
        stats.Scale = Vector2.One * Mathf.Clamp(availableStats / Mathf.Max(1f, stats.GetCombinedMinimumSize().X), 0.1f, 1f);
        if (blitz && slots >= 7)
        {
            left = statsEnd - 200f;
            right = statsEnd;
            centreY = capHeight + PortraitBands.TopBarRowHeight * 0.5f;
        }
        else if (besideRooms)
        {
            left = right;
            right = width - ModifierInset;
            centreY = row + ModifierHeight + (RunInfoHeight - ModifierHeight) * 0.5f;
        }
        else if (!blitz && slots >= 6)
        {
            left = 16f;
            centreY = row + ModifierHeight * 0.5f;
            row += ModifierHeight;
        }
        else if (full)
        {
            left = 12f;
            right = count > 0 ? 244f : width - 12f;
            centreY = RunInfoHeight == 0 ? capHeight * 0.5f : row + ModifierHeight * 0.5f;
        }

        Control? save = bar.GetNodeOrNull<Control>("SaveIndicator") ?? bar.GetNodeOrNull<Control>("RightAlignedStuff/SaveIndicator");
        if (save != null)
        {
            MoveToBar(save);
            save.ResetSize();
            save.Position = new Vector2((left + right - save.Size.X) * 0.5f, centreY - save.Size.Y * 0.5f);
        }
        if (modifiers == null || count == 0) return;
        float available = besideRooms ? left - ModifierInset : ModifierWidth(bar, full);
        int rows = besideRooms ? Mathf.Min(2, count) : ModifierRows(count, available);
        RunTopBar.FitModifiers(modifiers, available, rows == 2 ? WrappedModifierHeight : ModifierHeight, rows, c => Capture(c, captureVisible: false));
        float start = besideRooms ? ModifierInset : width - ModifierInset - available;
        modifiers.Position = new Vector2(start + (available - modifiers.Size.X) * 0.5f, row);

        void MoveToBar(Control control)
        {
            Capture(control, captureVisible: false);
            if (control.GetParent() != bar) control.Reparent(bar, keepGlobalTransform: false);
        }
    }
}
