using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// <c>jump-audit</c>: for each between-fight screen, the drawn rectangle of every visible button and text over the frames
/// after the screen first shows. A control that stands still and then moves again ("moved after settling") is logged; a
/// Proceed or Skip button that does so fails the proof, any other control is only reported.
/// </summary>
internal static partial class PortraitProof
{
    private const int JumpAuditFrames = 90;
    private const int JumpSettledFrames = 3;
    private const float JumpStillMove = 0.5f;
    private const float JumpMinMove = 2f;

    private sealed class JumpTrack(string path, bool proceed, Rect2 rect)
    {
        public readonly string Path = path;
        public readonly bool Proceed = proceed;
        public Rect2 Last = rect;
        public int Still;
        public Rect2? SettledAt;
        public int JumpFrame;
    }

    private static async Task RunJumpAuditAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        object map = StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        Call(map, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        var failures = new List<string>();

        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        if (Prop(Prop(player, "RunState")!, "CurrentRoom") is { } room && room.GetType().Name == "CombatRoom")
            Call(room, "AddExtraReward", player, NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.GoldReward"), 11, player));
        await AuditJumpsAsync(tree, "rewards-open", () => FindScreen(tree, "NRewardsScreen") != null,
            () => RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []), failures);

        Control rewards = FindScreen(tree, "NRewardsScreen") ?? throw new InvalidOperationException("The loot list did not open.");
        await WaitForOpenRowsAsync(tree, rewards);
        Control gold = RewardButtons(rewards).First(row => RewardKind(row) == "GoldReward");
        await AuditJumpsAsync(tree, "rewards-take", () => true, () => TapAsync(tree, CentreOf(gold)), failures);

        await WaitForOpenRowsAsync(tree, rewards);
        await TapAsync(tree, CentreOf(RewardButtons(rewards).First(row => RewardKind(row) == "CardReward")));
        await WaitFramesAsync(tree, 60);
        Control offer = FindScreen(tree, "NCardRewardSelectionScreen") ?? throw new InvalidOperationException("The card offer did not open.");
        Control skip = offer.GetNode<Control>("UI/RewardAlternatives").GetChildren().OfType<Control>()
            .First(c => c.Name != PhoneChooseButton.Name && c.IsVisibleInTree());
        await AuditJumpsAsync(tree, "rewards-after-offer", () => FindScreen(tree, "NCardRewardSelectionScreen") == null,
            () => TapAsync(tree, CentreOf(skip)), failures);
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 30);

        Type merchantType = GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom");
        await AuditJumpsAsync(tree, "merchant", () => StaticProp(merchantType, "Instance") is Control { } shop && shop.IsVisibleInTree(),
            () => RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]), failures);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        await AuditJumpsAsync(tree, "merchant-inventory", () => true,
            () => { Call(StaticProp(merchantType, "Instance")!, "OpenInventory"); return Task.CompletedTask; }, failures);
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 30);

        await AuditJumpsAsync(tree, "event", () => FindScreen(tree, "NEventLayout") != null,
            () => RunConsoleCmdAsync(Sts2, "EventConsoleCmd", player, ["SUNKEN_STATUE"]), failures);
        await AuditJumpsAsync(tree, "rest", () => FindScreen(tree, "NRestSiteRoom") != null,
            () => RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["RestSite"]), failures);
        DismissFtues(tree, Sts2);
        await AuditJumpsAsync(tree, "treasure", () => FindScreen(tree, "NTreasureRoom") != null,
            () => RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Treasure"]), failures);
        DismissFtues(tree, Sts2);
        await AuditJumpsAsync(tree, "map", () => ((Control)map).IsVisibleInTree(),
            () => { Call(map, "Open", false); return Task.CompletedTask; }, failures);

        if (failures.Count > 0)
            throw new InvalidOperationException("jump-audit failed: " + string.Join("; ", failures));
        GD.Print("jump-audit passed: no Proceed or Skip button moved after settling");
    }

    /// <summary>
    /// Runs <paramref name="open"/> and, from the first drawn frame where <paramref name="shown"/> holds, follows every
    /// visible button and text for <see cref="JumpAuditFrames"/> frames.
    /// </summary>
    private static async Task AuditJumpsAsync(SceneTree tree, string screen, Func<bool> shown, Func<Task> open, List<string> failures)
    {
        Rect2 canvas = tree.Root.GetVisibleRect();
        var tracks = new Dictionary<ulong, JumpTrack>();
        int frames = 0;
        void Sample()
        {
            if (frames >= JumpAuditFrames || (frames == 0 && !shown())) return;
            frames++;
            foreach (Control control in Descendants(tree.Root).OfType<Control>())
            {
                if (!IsJumpAudited(control) || !control.IsVisibleInTree()) continue;
                Rect2 rect = CanvasRectOf(control);
                if (!tracks.TryGetValue(control.GetInstanceId(), out JumpTrack? track))
                {
                    tracks[control.GetInstanceId()] = new JumpTrack(control.GetPath(), InProceedButton(control), rect);
                    continue;
                }
                float moved = Math.Max(rect.Position.DistanceTo(track.Last.Position), rect.End.DistanceTo(track.Last.End));
                // Sliding in from off the canvas is an entrance; a stop on the canvas followed by more movement is a jump.
                if (moved >= JumpMinMove && track.Still >= JumpSettledFrames && track.SettledAt == null && track.Last.Intersects(canvas))
                {
                    track.SettledAt = track.Last;
                    track.JumpFrame = frames;
                }
                track.Still = moved < JumpStillMove ? track.Still + 1 : 0;
                track.Last = rect;
            }
        }

        RenderingServer.FramePostDraw += Sample;
        try
        {
            await open();
            for (int i = 0; i < 900 && frames < JumpAuditFrames; i++) await WaitFramesAsync(tree, 1);
        }
        finally { RenderingServer.FramePostDraw -= Sample; }

        List<JumpTrack> jumps = tracks.Values.Where(t => t.SettledAt != null).ToList();
        foreach (JumpTrack jump in jumps)
        {
            Vector2 delta = jump.Last.Position - jump.SettledAt!.Value.Position;
            GD.Print($"jump-audit {screen} {jump.Path} moved {delta.X:F0},{delta.Y:F0} after settling (frame {jump.JumpFrame}){(jump.Proceed ? " proceed" : "")}");
        }
        int proceedJumps = jumps.Count(j => j.Proceed);
        GD.Print($"jump-audit {screen} summary frames={frames} controls={tracks.Count} jumps={jumps.Count} proceed-jumps={proceedJumps}");
        if (frames < JumpAuditFrames) failures.Add($"{screen}: shown for {frames} frames only");
        if (proceedJumps > 0) failures.Add($"{screen}: {proceedJumps} Proceed/Skip controls moved after settling");
        await BetweenStepAsync(tree, "jump-" + screen);
    }

    private static bool IsJumpAudited(Control control)
    {
        if (control is Label or RichTextLabel or BaseButton) return true;
        for (Type? type = control.GetType(); type != null && type != typeof(Control); type = type.BaseType)
            if (type.Name is "NClickableControl" or "NButton") return true;
        return false;
    }

    private static bool InProceedButton(Control control)
    {
        for (Node? node = control; node != null; node = node.GetParent())
            if (node.GetType().FullName == PortraitBetweenLayout.ProceedButtonTypeName) return true;
        return false;
    }
}
