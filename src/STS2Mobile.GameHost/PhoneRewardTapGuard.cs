using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Localization;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Keeps a moving loot row from awarding an item under the player's finger: a row takes touches once the list has faded in and
/// the row itself stands still. A release with no press on the row takes nothing (the game awards on its own press and release).
/// Opening a portrait card offer is reversible: Choose confirms the card on the next screen, so card rows open as the list fades in.
/// </summary>
internal sealed class PhoneRewardTapGuard
{
    private const string ScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NRewardsScreen";
    // A row that jumps (the game closes the gap left by a taken reward in one frame) waits this long: shorter than a deliberate
    // tap after seeing the list move, longer than the second tap of a quick double tap.
    private const ulong JumpHoldMs = 150;
    private const float JumpDistance = 8f;

    private readonly Dictionary<ulong, ScreenState> _screens = new();
    private bool _failed;

    private sealed class ScreenState
    {
        public Dictionary<ulong, Vector2> LastPositions = new();
        public readonly Dictionary<ulong, ulong> HeldUntil = new();
        public readonly Dictionary<ulong, Control.MouseFilterEnum> Blocked = new();
    }

    /// <summary>Whether reward rows on this screen take touches (for the proof runs).</summary>
    public static bool IsOpen(Control screen) =>
        Instance?._screens.TryGetValue(screen.GetInstanceId(), out ScreenState? s) == true && s.Blocked.Count == 0;

    /// <summary>Reward lists being guarded (for the proof runs).</summary>
    public static int TrackedForProof() => Instance?._screens.Count ?? 0;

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

    internal static PhoneRewardTapGuard? Instance { get; private set; }

    public PhoneRewardTapGuard() => Instance = this;

    internal static void LabelSkipRewards(Control screen)
    {
        if (!SafeAreaCanvas.IsPortrait) return;
        if (screen.GetNodeOrNull<Control>("ProceedButton") is { } button &&
            button.GetType().GetProperty("IsSkip")?.GetValue(button) is true &&
            button.GetNodeOrNull<MegaLabel>("%Label") is { } label)
        {
            var caption = new LocString("gameplay_ui", "SKIP_REWARDS_BUTTON");
            if (typeof(LocString).GetMethod("GetFormattedText", Type.EmptyTypes)?.Invoke(caption, null) is string text &&
                !string.IsNullOrWhiteSpace(text)) label.SetTextAutoSize(text);
        }
    }

    public void OnNodeAdded(Node node)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || node.GetType().FullName != ScreenTypeName) return;
        ulong id = node.GetInstanceId();
        if (_screens.ContainsKey(id)) return;
        _screens[id] = new ScreenState();
        node.TreeExiting += () => _screens.Remove(id);
    }

    public void OnProcessFrame()
    {
        if (_failed || _screens.Count == 0) return;
        if (!SafeAreaCanvas.IsPortrait)
        {
            foreach (ScreenState state in _screens.Values) Unblock(state);
            return;
        }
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
            GD.PrintErr("Phone reward tap guard: turned off after an error: ", error);
            // Turned off, it would never give back the rows it blocked, and the rewards could not be taken.
            foreach (ScreenState state in _screens.Values) Unblock(state);
        }
    }

    /// <summary>Gives every blocked reward row back to the game.</summary>
    public void Suspend()
    {
        foreach (ScreenState state in _screens.Values)
        {
            Unblock(state);
            state.LastPositions.Clear();
            state.HeldUntil.Clear();
        }
    }

    private static void Unblock(ScreenState state)
    {
        foreach ((ulong rowId, Control.MouseFilterEnum filter) in state.Blocked)
            if (GodotObject.InstanceFromId(rowId) is Control row && GodotObject.IsInstanceValid(row))
                row.MouseFilter = filter;
        state.Blocked.Clear();
    }

    private static void Step(Control screen, ScreenState state)
    {
        if (screen.GetNodeOrNull<Control>("%RewardsContainer") is not { } container) return;
        var rows = new List<Control>();
        CollectRows(container, rows, 0);

        float opacity = screen.GetNodeOrNull<CanvasItem>("Rewards")?.Modulate.A ?? 1f;
        bool visible = screen.IsVisibleInTree();
        bool shown = visible && opacity >= 0.99f;
        bool offerVisible = SafeAreaCanvas.IsPortrait && visible && opacity > 0f;
        var positions = new Dictionary<ulong, Vector2>();
        ulong now = Time.GetTicksMsec();
        foreach (Control row in rows)
        {
            ulong rowId = row.GetInstanceId();
            Vector2 position = row.GlobalPosition;
            positions[rowId] = position;
            bool seen = state.LastPositions.TryGetValue(rowId, out Vector2 last);
            if (seen && last.DistanceSquaredTo(position) >= JumpDistance * JumpDistance) state.HeldUntil[rowId] = now + JumpHoldMs;
            bool still = seen && last.DistanceSquaredTo(position) < 0.25f &&
                (!state.HeldUntil.TryGetValue(rowId, out ulong until) || now >= until);
            bool open = (shown && still) ||
                (offerVisible && row.GetType().GetProperty("Reward")?.GetValue(row)?.GetType().Name == "CardReward");
            if (open)
            {
                if (state.Blocked.Remove(rowId, out Control.MouseFilterEnum filter)) row.MouseFilter = filter;
            }
            else if (state.Blocked.TryAdd(rowId, row.MouseFilter))
            {
                row.MouseFilter = Control.MouseFilterEnum.Ignore;
            }
        }
        state.LastPositions = positions;
        foreach (ulong gone in state.Blocked.Keys.Where(id => !positions.ContainsKey(id)).ToList()) state.Blocked.Remove(gone);
        foreach (ulong gone in state.HeldUntil.Keys.Where(id => !positions.ContainsKey(id)).ToList()) state.HeldUntil.Remove(gone);
    }

    /// <summary>The reward buttons in the list, also those inside a linked set (a choice of one of several rewards).</summary>
    private static void CollectRows(Node node, List<Control> rows, int depth)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is not Control control || control.IsQueuedForDeletion()) continue;
            if (control.GetType().Name == "NRewardButton") rows.Add(control);
            else if (depth < 4) CollectRows(control, rows, depth + 1);
        }
    }
}
