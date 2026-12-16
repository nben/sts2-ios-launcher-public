using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task CheckPauseHudAsync(SceneTree tree, List<string> results)
    {
        await WaitFramesAsync(tree, 30);
        var gear = Descendants(tree.Root).OfType<Control>().First(c => c.Name == "PauseButton" && c.IsVisibleInTree());
        var relic = Descendants(tree.Root).OfType<Control>().First(c => c.GetType().Name == "NRelicInventoryHolder" && c.IsVisibleInTree());
        Vector2 gearHome = CentreOf(gear), relicHome = CentreOf(relic);
        int frames = 0;
        float drift = 0f;
        void Measure()
        {
            frames++;
            drift = Math.Max(drift, Math.Max(gearHome.DistanceTo(CentreOf(gear)), relicHome.DistanceTo(CentreOf(relic))));
        }

        RenderingServer.FramePostDraw += Measure;
        try
        {
            await TapAsync(tree, gearHome);
            await WaitFramesAsync(tree, 35);
        }
        finally { RenderingServer.FramePostDraw -= Measure; }
        if (FindScreen(tree, "NPauseMenu") == null || frames < 2 || drift > 1f)
            throw new InvalidOperationException($"Opening Pause moved the run HUD or failed to open: frames={frames} drift={drift:F1}.");
        await TouchStepAsync(tree, "touch-pause-hud", $"frames={frames} max-movement={drift:F1}", results);
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 30);
    }

    /// <summary>
    /// One tap takes a settled gold row. A release without a press, where the next gold row has slid up under the finger,
    /// takes nothing; a fresh tap there takes it.
    /// </summary>
    private static async Task CheckSingleTapPickupAsync(SceneTree tree, Control rewards, List<string> results)
    {
        await WaitForOpenRowsAsync(tree, rewards);
        Control first = RewardButtons(rewards).First();
        if (RewardKind(first) != "GoldReward")
            throw new InvalidOperationException($"The loot list starts with {RewardKind(first)}, not gold.");
        Vector2 spot = CentreOf(first);
        int before = RewardButtons(rewards).Count;
        await TapAsync(tree, spot);
        int taken = await RowCountBelowAsync(tree, rewards, before);
        if (taken != before - 1 || RewardButtons(rewards).Contains(first))
            throw new InvalidOperationException($"One tap on a settled gold row did not take it: rows={before}->{taken}.");

        SendTouch(tree, spot, pressed: false);
        await WaitFramesAsync(tree, 20);
        int released = RewardButtons(rewards).Count;
        if (released != taken)
            throw new InvalidOperationException($"A release without a press took a row: rows={taken}->{released}.");

        await WaitForOpenRowsAsync(tree, rewards);
        Control? slid = RewardButtons(rewards).FirstOrDefault(row => CanvasRectOf(row).HasPoint(spot));
        if (slid == null || RewardKind(slid) != "GoldReward")
            throw new InvalidOperationException($"Expected the next gold row under the finger, found {(slid == null ? "none" : RewardKind(slid))}.");
        await TapAsync(tree, spot);
        int second = await RowCountBelowAsync(tree, rewards, released);
        if (second != released - 1 || RewardButtons(rewards).Contains(slid))
            throw new InvalidOperationException($"A fresh tap on the row that slid up did not take it: rows={released}->{second}.");
        await TouchStepAsync(tree, "touch-rewards-single-tap", $"rows={before}->{taken} release-only={released} fresh-tap={second} {DescribeRewardScreens(tree)}", results);
    }

    private static async Task WaitForOpenRowsAsync(SceneTree tree, Control rewards)
    {
        for (int frame = 0; frame < 60 && !PhoneRewardTapGuard.IsOpen(rewards); frame++) await WaitFramesAsync(tree, 1);
        if (!PhoneRewardTapGuard.IsOpen(rewards))
            throw new InvalidOperationException("The loot rows never settled to take a touch.");
    }

    private static async Task<int> RowCountBelowAsync(SceneTree tree, Control rewards, int count)
    {
        for (int frame = 0; frame < 30 && RewardButtons(rewards).Count >= count; frame++) await WaitFramesAsync(tree, 1);
        return RewardButtons(rewards).Count;
    }

    /// <summary>
    /// A canvas point over none of <paramref name="avoid"/>, the buttons inside <paramref name="scope"/> or the tips shown, below
    /// the top bar: where a tap lands on bare screen.
    /// </summary>
    private static Vector2 BareSpot(SceneTree tree, NGame game, Control scope, IEnumerable<Control> avoid)
    {
        Type clickable = GameType("MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl");
        IEnumerable<Control> buttons = Descendants(scope).OfType<Control>().Where(c => c.IsVisibleInTree() &&
            c.MouseFilter != Control.MouseFilterEnum.Ignore && (c is BaseButton || clickable.IsInstanceOfType(c)));
        IEnumerable<Control> tips = game.GetType().GetProperty("HoverTipsContainer", AnyInstance)?.GetValue(game) is Node container
            ? container.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree())
            : [];
        List<Rect2> blocked = avoid.Select(c => c.GetNodeOrNull<Control>("%Hitbox") ?? c).Concat(buttons).Concat(tips)
            .Select(c => CanvasRectOf(c).Grow(24f)).ToList();
        Vector2 canvas = tree.Root.GetVisibleRect().Size;
        foreach (float fx in new[] { 0.5f, 0.2f, 0.8f })
            for (float y = canvas.Y * 0.15f; y < canvas.Y * 0.9f; y += 16f)
            {
                var spot = new Vector2(canvas.X * fx, y);
                if (!blocked.Any(r => r.HasPoint(spot))) return spot;
            }
        throw new InvalidOperationException($"No bare spot on {scope.GetType().Name} to tap.");
    }

    private static async Task OpenOfferAfterPickupAsync(SceneTree tree, object player, string kind, List<string> results)
    {
        Control rewards = FindScreen(tree, "NRewardsScreen") ?? throw new InvalidOperationException("Missing loot list.");
        Control pickup = RewardButtons(rewards).First(row => RewardKind(row) == kind);
        int deckCount = DeckCards(player).Count;
        await TapAsync(tree, CentreOf(pickup));
        await WaitFramesAsync(tree, 3);
        if (RewardButtons(rewards).Contains(pickup) || FindScreen(tree, "NCardRewardSelectionScreen") != null)
            throw new InvalidOperationException($"{kind} did not leave the card offer on the loot list.");
        Control offer = RewardButtons(rewards).First(row => RewardKind(row) == "CardReward");
        SendTouch(tree, CentreOf(offer), pressed: false);
        await WaitFramesAsync(tree, 1);
        if (FindScreen(tree, "NCardRewardSelectionScreen") != null)
            throw new InvalidOperationException("A release without a new press opened the offer.");

        int openings = 0, frames = 0;
        float drift = 0f;
        Control? footer = null;
        var firstPositions = new Dictionary<ulong, Vector2>();
        void Added(Node node)
        {
            if (node.GetType().Name != "NCardRewardSelectionScreen") return;
            openings++;
            footer = node.GetNode<Control>("UI/RewardAlternatives");
        }
        void Measure()
        {
            if (footer == null || !footer.IsVisibleInTree()) return;
            frames++;
            foreach (Control button in footer.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()))
            {
                Vector2 center = CentreOf(button);
                if (!firstPositions.TryAdd(button.GetInstanceId(), center))
                    drift = Math.Max(drift, center.DistanceTo(firstPositions[button.GetInstanceId()]));
            }
        }
        tree.NodeAdded += Added;
        RenderingServer.FramePostDraw += Measure;
        try
        {
            await TapAsync(tree, CentreOf(offer));
            await WaitFramesAsync(tree, 70);
        }
        finally
        {
            RenderingServer.FramePostDraw -= Measure;
            tree.NodeAdded -= Added;
        }
        float canvasHeight = tree.Root.GetVisibleRect().Size.Y;
        bool atBottom = footer != null && CanvasRectOf(footer).Position.Y > canvasHeight * 0.8f &&
            CanvasRectOf(footer).End.Y <= PortraitBetweenLayout.SafeCanvasBottom(footer, canvasHeight) + 1f;
        if (openings != 1 || frames < 2 || firstPositions.Count < 2 || drift > 1f || !atBottom ||
            DeckCards(player).Count != deckCount)
            throw new InvalidOperationException($"Offer after {kind}: opened={openings} frames={frames} buttons={firstPositions.Count} drift={drift:F1} at-bottom={atBottom}.");
        results.Add($"offer after {kind}: opened={openings} frames={frames} footer-movement={drift:F1}");
    }
}
