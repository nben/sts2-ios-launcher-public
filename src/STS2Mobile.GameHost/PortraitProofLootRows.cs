using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    /// <summary>
    /// Landscape loot rows for a finger: a long list (the first fight's loot and eight potions) and a two-item list
    /// (a second fight's gold and card offer), each row a full touch target tall with text of 11 points or more. The long
    /// list scrolls to its last row inside the panel; taking the gold and leaving the card offer return to the rest.
    /// </summary>
    private static async Task RunLootRowsAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, closeRelicHover: true);
        var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        object run = Prop(player, "RunState")!;
        object room = await EnterFirstRewardFightAsync(tree, map, run);
        for (int i = 0; i < 8; i++)
            Call(room, "AddExtraReward", player, NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.PotionReward"), player));
        Control rewards = await WinForLootAsync(tree, player, checkTapGuard: true);

        var results = new List<string>();
        var failures = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
            if (!passed) failures.Add(step);
        }
        async Task Tap(Control control)
        {
            await TapAsync(tree, CentreOf(control));
            await WaitFramesAsync(tree, 45);
        }
        object?[] Rows(Control screen) => RewardButtons(screen).Select(c => Prop(c, "Reward")).ToArray();

        Control scrollbar = rewards.GetNode<Control>("%Scrollbar");
        Vector2 OnTrack(float fraction) => scrollbar.GetGlobalTransformWithCanvas() * (scrollbar.Size * new Vector2(0.5f, fraction));
        string full = DescribeLootRows(rewards, out bool fullFit);
        int rewardsHand = VisibleHandCount(tree);
        await Check("loot-full-list", fullFit && scrollbar.IsVisibleInTree() && RewardButtons(rewards).Count >= 10 &&
            PhoneRewardTapGuard.TrackedForProof() >= 1 && rewardsHand == 0,
            $"guarded={PhoneRewardTapGuard.TrackedForProof()} visible-hand={rewardsHand} {full}");

        await DragAsync(tree, OnTrack(0.04f), OnTrack(0.99f), 14);
        await WaitFramesAsync(tree, 60);
        Rect2 mask = CanvasRectOf(rewards.GetNode<Control>("%RewardContainerMask"));
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        Rect2 last = CanvasRectOf(RewardButtons(rewards)[^1]);
        bool lastShown = mask.Encloses(last) && mask.End.Y <= safe.Bottom;
        await Check("loot-full-list-end", lastShown, $"last={last} mask={mask} safeBottom={safe.Bottom:F0}");

        await DragAsync(tree, OnTrack(0.99f), OnTrack(0.01f), 14);
        await WaitFramesAsync(tree, 60);
        object?[] before = Rows(rewards);
        Control gold = RewardButtons(rewards).First(c => RewardKind(c) == "GoldReward");
        object? goldReward = Prop(gold, "Reward");
        int goldBefore = Convert.ToInt32(Prop(player, "Gold"));
        await Tap(gold);
        object?[] remaining = before.Where(r => !Equals(r, goldReward)).ToArray();
        int goldAfter = Convert.ToInt32(Prop(player, "Gold"));
        await Check("loot-take-gold", goldAfter > goldBefore && Rows(rewards).SequenceEqual(remaining),
            $"gold={goldBefore}->{goldAfter} rows={before.Length}->{Rows(rewards).Length}");

        Control cardRow = RewardButtons(rewards).First(c => RewardKind(c) == "CardReward");
        if (!mask.Encloses(CanvasRectOf(cardRow)))
        {
            await DragAsync(tree, OnTrack(0.01f), OnTrack(0.99f), 14);
            await WaitFramesAsync(tree, 60);
        }
        await Tap(cardRow);
        Control offer = FindScreen(tree, "NCardRewardSelectionScreen") ?? throw new InvalidOperationException("The card offer did not open.");
        int offerHand = VisibleHandCount(tree);
        int offerHovered = HoveredRewardCardCount(offer);
        await Check("loot-card-offer", offerHand == 0 && offerHovered == 0,
            $"cards={RewardCards(offer).Count} visible-hand={offerHand} hovered={offerHovered}");
        Control skip = Descendants(offer).OfType<Control>()
            .First(c => c.GetType().Name == "NCardRewardAlternativeButton" && c.Name != PhoneChooseButton.Name && c.IsVisibleInTree());
        await Tap(skip);
        bool back = FindScreen(tree, "NCardRewardSelectionScreen") == null && FindScreen(tree, "NRewardsScreen") == rewards;
        await Check("loot-card-return", back && Rows(rewards).SequenceEqual(remaining),
            $"back={back} rows={Rows(rewards).Length}/{remaining.Length}");

        await Tap(rewards.GetNode<Control>("ProceedButton"));
        if (FindScreen(tree, "NCombatRewardFtue") is { } reminder)
        {
            await Tap(reminder.GetNode<Control>("FtuePopup/FtueConfirmButton"));
            await Tap(rewards.GetNode<Control>("ProceedButton"));
        }
        await WaitFramesAsync(tree, 60);
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        Control shortList = await WinForLootAsync(tree, player);
        if (RewardButtons(shortList).FirstOrDefault(c => RewardKind(c) == "PotionReward") is { } potion)
            await Tap(potion);
        string two = DescribeLootRows(shortList, out bool twoFit);
        string[] kinds = RewardButtons(shortList).Select(RewardKind).ToArray();
        await Check("loot-two-items", twoFit && kinds.Length == 2 && !shortList.GetNode<Control>("%Scrollbar").IsVisibleInTree(),
            $"rows={string.Join(",", kinds)} {two}");

        GD.Print("Loot row results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Loot rows failed: " + string.Join(", ", failures));
    }

    private static async Task<Control> WinForLootAsync(SceneTree tree, object player, bool checkTapGuard = false)
    {
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        Control rewards = await WaitForRewardsAsync(tree) ?? throw new InvalidOperationException("The loot screen did not open.");
        if (checkTapGuard && RewardButtons(rewards).FirstOrDefault() is { } firstRow)
        {
            int rowsBefore = RewardButtons(rewards).Count;
            await WaitFramesAsync(tree, 4);
            Vector2 spot = CentreOf(firstRow);
            await TapAsync(tree, spot);
            await WaitFramesAsync(tree, 8);
            await TapAsync(tree, spot);
            await WaitFramesAsync(tree, 4);
            if (RewardButtons(rewards).Count != rowsBefore || FindScreen(tree, "NCardRewardSelectionScreen") != null)
                throw new InvalidOperationException($"Landscape reward tap guard let an early tap take a reward (rows {rowsBefore}->{RewardButtons(rewards).Count}).");
        }
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);
        return rewards;
    }

    /// <summary>
    /// The shown loot rows' height and text size in points: every row a full touch target tall (44 points) with its
    /// label at 11 points or more, and the panel wider than the game's.
    /// </summary>
    private static string DescribeLootRows(Control rewards, out bool fit)
    {
        Rect2 mask = CanvasRectOf(rewards.GetNode<Control>("%RewardContainerMask"));
        var rows = RewardButtons(rewards).Where(r => r.IsVisibleInTree() && mask.Encloses(CanvasRectOf(r))).ToList();
        float Points(float units) => units / LandscapeLayoutMath.UnitsPerPoint;
        float[] heights = rows.Select(r => Points(CanvasRectOf(r).Size.Y)).ToArray();
        float[] text = rows.Select(r => r.GetNode<RichTextLabel>("%Label"))
            .Select(l => Points(l.GetThemeFontSize("normal_font_size") * l.GetGlobalTransformWithCanvas().Scale.Y)).ToArray();
        Control window = rewards.GetNode<Control>("Rewards");
        float gameWidth = 526f * window.GetGlobalTransformWithCanvas().Scale.X;
        float width = CanvasRectOf(window).Size.X;
        fit = rows.Count > 0 && heights.All(h => h >= 44f - 0.01f) && text.All(t => t >= 11f) && width > gameWidth + 1f;
        return $"shown={rows.Count} height={heights.DefaultIfEmpty().Min():F1}pt text={text.DefaultIfEmpty().Min():F1}pt panel={width:F0}/{gameWidth:F0}";
    }
}
