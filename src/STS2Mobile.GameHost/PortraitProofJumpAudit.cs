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

    private sealed class LandscapeJumpTrack(string path, string cornerKind, bool isPile, Rect2 rect, bool onCanvas)
    {
        public readonly string Path = path;
        public readonly string CornerKind = cornerKind;
        public readonly bool IsPile = isPile;
        public Rect2? FirstOnCanvas = onCanvas ? rect : null;
        public Rect2 Last = rect;
        public float MinY = onCanvas ? rect.Position.Y : float.MaxValue;
        public float MaxY = onCanvas ? rect.Position.Y : float.MinValue;
        public float MaxStepY;
        public int MaxStepYFrame;
        public int Still;
        public Rect2? SettledAt;
        public int JumpFrame;
        public float PrevDx;
        public bool HasPrevDx;
        public float ReversalX;
        public int ReversalFrame;
        public float SnapX;
        public int SnapXFrame;
        public int Restarts;
        public readonly List<(int Frame, ulong Tick, ulong TweenId, double Elapsed, float X)>? Slide = cornerKind.Length > 0 ? [] : null;

        public bool SlowingDown(int frame)
        {
            if (Slide is not { Count: >= 3 }) return false;
            var a = Slide[^3];
            var b = Slide[^2];
            var c = Slide[^1];
            if (a.Frame != frame - 2 || b.Frame != frame - 1 || c.Frame != frame ||
                a.TweenId != b.TweenId || b.TweenId != c.TweenId ||
                a.Elapsed >= b.Elapsed || b.Elapsed >= c.Elapsed) return false;

            // A longer tween step can travel farther even as the button slows down.
            double previous = (b.X - a.X) / (b.Elapsed - a.Elapsed);
            double current = (c.X - b.X) / (c.Elapsed - b.Elapsed);
            return previous * current > 0 && Math.Abs(current) <= Math.Abs(previous);
        }
    }

    private static async Task RunLandscapeJumpAuditAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        await EnsureSafeAreaAsync(tree, game);

        object menu = game.MainMenu!;
        object stack = Prop(menu, "SubmenuStack")!;
        var failures = new List<string>();
        var tipIssues = new List<string>();

        async Task Audit(string label, Func<bool> shown, Func<Task> open, bool checkTips = false)
        {
            await AuditLandscapeJumpsAsync(tree, label, shown, open, failures, checkTips ? tipIssues : null);
        }

        await Audit("safe-singleplayer", () => FindScreen(tree, "NSingleplayerSubmenu") is { } s && s.IsVisibleInTree(),
            () => { Call(menu, "OpenSingleplayerSubmenu"); return Task.CompletedTask; },
            checkTips: true);

        Control? spScreen = FindScreen(tree, "NSingleplayerSubmenu");
        Control? stdBtn = spScreen?.FindChild("StandardButton", recursive: true, owned: false) as Control;
        await Audit("safe-standard-char-select", () => FindScreen(tree, "NCharacterSelectScreen") != null,
            () =>
            {
                if (stdBtn != null && stdBtn.IsVisibleInTree()) return TapAsync(tree, CentreOf(stdBtn));
                object cs = Call(stack, "GetSubmenuType", GameType(ScreensNs + "CharacterSelect.NCharacterSelectScreen"))!;
                Call(cs, "InitializeSingleplayer");
                Call(stack, "Push", cs);
                return Task.CompletedTask;
            },
            checkTips: true);

        if (FindScreen(tree, "NCharacterSelectScreen") is { } csScreen)
        {
            Control? charBtn = Descendants(csScreen).OfType<Control>()
                .FirstOrDefault(c => c.GetType().Name == "NCharacterSelectButton" && c.IsVisibleInTree());
            if (charBtn != null)
            {
                await Audit("safe-char-pick", () => true, () => TapAsync(tree, CentreOf(charBtn)));
                DismissFtues(tree, Sts2);
                await WaitFramesAsync(tree, 15);
            }
            if (csScreen.GetNodeOrNull<Control>("BackButton") is { } csBack && csBack.IsVisibleInTree())
            {
                await Audit("safe-back-to-singleplayer", () => FindScreen(tree, "NSingleplayerSubmenu") is { } sp && sp.IsVisibleInTree(),
                    () => TapAsync(tree, CentreOf(csBack)), checkTips: true);
            }
        }

        if (Sts2.GetType(ScreensNs + "Dread.NDreadScreen") is { } dreadType)
        {
            await Audit("safe-dread", () => FindScreen(tree, "NDreadScreen") is { } d && d.IsVisibleInTree(),
                () =>
                {
                    object dread = Call(stack, "GetSubmenuType", dreadType)!;
                    Call(dread, "InitializeSingleplayer");
                    Call(stack, "Push", dread);
                    return Task.CompletedTask;
                },
                checkTips: true);
            DismissFtues(tree, Sts2);
            if (FindScreen(tree, "NDreadInfoDisclaimer") is { } dreadInfo &&
                dreadInfo.GetNodeOrNull<Control>("Image/ConfirmButton") is { } dreadConfirm)
            {
                await TapAsync(tree, CentreOf(dreadConfirm));
                await WaitFramesAsync(tree, 30);
            }
            if (FindScreen(tree, "NDreadScreen") is { } dreadScreen &&
                dreadScreen.GetNodeOrNull<Control>("BackButton") is { } dreadBack && dreadBack.IsVisibleInTree())
            {
                await Audit("safe-dread-back", () => FindScreen(tree, "NSingleplayerSubmenu") is { } sp && sp.IsVisibleInTree(),
                    () => TapAsync(tree, CentreOf(dreadBack)));
            }
        }

        if (Sts2.GetType(ScreensNs + "Blitz.NBlitzScreen") is { } blitzType)
        {
            await Audit("safe-blitz", () => FindScreen(tree, "NBlitzScreen") is { } b && b.IsVisibleInTree(),
                () =>
                {
                    object blitz = Call(stack, "GetSubmenuType", blitzType)!;
                    Call(blitz, "InitializeSingleplayer");
                    Call(stack, "Push", blitz);
                    return Task.CompletedTask;
                },
                checkTips: true);
            if (FindScreen(tree, "NBlitzInfoDisclaimer") is { } blitzInfo &&
                blitzInfo.GetNodeOrNull<Control>("Image/ConfirmButton") is { } blitzConfirm)
            {
                await TapAsync(tree, CentreOf(blitzConfirm));
                await WaitFramesAsync(tree, 30);
            }
            PopAll(stack);
            await WaitFramesAsync(tree, 25);
        }

        if (Sts2.GetType(ScreensNs + "DailyRun.NDailyRunScreen") is { } dailyType)
        {
            await Audit("safe-daily", () => FindScreen(tree, "NDailyRunScreen") is { } d && d.IsVisibleInTree(),
                () =>
                {
                    object daily = Call(stack, "GetSubmenuType", dailyType)!;
                    Call(daily, "InitializeSingleplayer");
                    Call(stack, "Push", daily);
                    return Task.CompletedTask;
                });
            PopAll(stack);
            await WaitFramesAsync(tree, 20);
        }
        if (Sts2.GetType(ScreensNs + "CustomRun.NCustomRunScreen") is { } customType)
        {
            await Audit("safe-custom", () => FindScreen(tree, "NCustomRunScreen") is { } c && c.IsVisibleInTree(),
                () =>
                {
                    object custom = Call(stack, "GetSubmenuType", customType)!;
                    Call(custom, "InitializeSingleplayer");
                    Call(stack, "Push", custom);
                    return Task.CompletedTask;
                });
            PopAll(stack);
            await WaitFramesAsync(tree, 20);
        }

        await Audit("safe-menu-settings", () => FindScreen(tree, "NSettingsScreen") is { } s && s.IsVisibleInTree(),
            () => OpenGraphicsSettingsAsync(tree, game));
        PopAll(stack);
        await WaitFramesAsync(tree, 20);

        await Audit("safe-compendium", () => FindScreen(tree, "NCompendiumSubmenu") is { } c && c.IsVisibleInTree(),
            () => { PushType(stack, "MainMenu.NCompendiumSubmenu"); return Task.CompletedTask; });
        await Audit("safe-card-library", () => FindScreen(tree, "NCardLibrary") is { } c && c.IsVisibleInTree(),
            () => { PushType(stack, "CardLibrary.NCardLibrary"); return Task.CompletedTask; });
        PopAll(stack);
        await WaitFramesAsync(tree, 20);

        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Control map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        Call(map, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        Rect2 canvas = tree.Root.GetVisibleRect();
        await TapAsync(tree, new Vector2(canvas.Size.X * 0.65f, canvas.Size.Y * 0.56f));
        await WaitFramesAsync(tree, 5);
        await Audit("safe-combat-start-right-tap", () => FindScreen(tree, "NCombatRoom") != null && GetLivingEnemyNodes(tree).Count > 0,
            () => EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL),
            checkTips: true);

        List<Control> enemiesNow = GetLivingEnemyNodes(tree);
        Vector2 exactEnemySpot = enemiesNow.Count > 0 ? EnemyCentre(enemiesNow[0]) : new Vector2(canvas.Size.X * 0.68f, canvas.Size.Y * 0.54f);
        await TapAsync(tree, exactEnemySpot);
        await WaitFramesAsync(tree, 20);
        int intentionalEnemyTips = CountVisibleTips(tree);
        GD.Print($"jump-audit-landscape intentional-enemy-tap tips={intentionalEnemyTips}");
        if (intentionalEnemyTips == 0)
            failures.Add("intentional-enemy-tap: tapping an enemy in combat showed no tooltip");

        // Repeating the encounter and seed puts the enemy under the previous tap.
        await Audit("safe-combat-start-exact-enemy-spot", () => FindScreen(tree, "NCombatRoom") != null && GetLivingEnemyNodes(tree).Count > 0,
            () => EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL),
            checkTips: true);

        Control topBar = FindScreen(tree, "NTopBar")!;
        Control pauseBtn = topBar.GetNode<Control>("%PauseButton");
        await Audit("safe-inrun-pause", () => FindScreen(tree, "NPauseMenu") is { } p && p.IsVisibleInTree(),
            () => TapAsync(tree, CentreOf(pauseBtn)), checkTips: true);

        if (FindScreen(tree, "NPauseMenu") is { } pauseScreen)
        {
            Control? settingsBtn = pauseScreen.GetNodeOrNull<Control>("%SettingsButton") ??
                pauseScreen.FindChild("Settings", recursive: true, owned: false) as Control;
            if (settingsBtn != null)
            {
                await Audit("safe-inrun-settings", () => FindScreen(tree, "NSettingsScreen") is { } s && s.IsVisibleInTree(),
                    () => TapAsync(tree, CentreOf(settingsBtn)));
                if (FindScreen(tree, "NSettingsScreen") is { } sScreen &&
                    sScreen.GetNodeOrNull<Control>("BackButton") is { } sBack && sBack.IsVisibleInTree())
                {
                    await Audit("safe-inrun-settings-back", () => FindScreen(tree, "NPauseMenu") is { } p && p.IsVisibleInTree(),
                        () => TapAsync(tree, CentreOf(sBack)));
                }
            }
            if (pauseScreen.GetNodeOrNull<Control>("BackButton") is { } pBack && pBack.IsVisibleInTree())
            {
                await Audit("safe-inrun-pause-back", () => FindScreen(tree, "NPauseMenu") is not { } p || !p.IsVisibleInTree(),
                    () => TapAsync(tree, CentreOf(pBack)), checkTips: true);
            }
            else
            {
                CloseCapstone(Sts2);
                await WaitFramesAsync(tree, 25);
            }
        }

        await Audit("safe-inrun-deck", () => FindScreen(tree, "NDeckViewScreen") is { } d && d.IsVisibleInTree(),
            () => TapAsync(tree, CentreOf(topBar.GetNode<Control>("%Deck"))));
        if (FindScreen(tree, "NDeckViewScreen") is { } deckScreen &&
            Descendants(deckScreen).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NBackButton" && c.IsVisibleInTree()) is { } deckBack)
        {
            await Audit("safe-inrun-deck-back", () => FindScreen(tree, "NDeckViewScreen") is not { } d || !d.IsVisibleInTree(),
                () => TapAsync(tree, CentreOf(deckBack)), checkTips: true);
        }

        await Audit("safe-inrun-map", () => map.IsVisibleInTree(),
            () => TapAsync(tree, CentreOf(topBar.GetNode<Control>("%Map"))));
        if (map.GetNodeOrNull<Control>("Back") is { } mapBack)
        {
            bool backEnabled = mapBack.GetType().GetProperty("IsEnabled")?.GetValue(mapBack) is true;
            if (!backEnabled)
            {
                // Before the first room, the map keeps Back disabled offscreen.
                Rect2 hiddenRect = CanvasRectOf(mapBack);
                GD.Print($"jump-audit-landscape safe-inrun-map-disabled-back rect=({hiddenRect.Position.X:F0},{hiddenRect.Position.Y:F0} {hiddenRect.Size.X:F0}x{hiddenRect.Size.Y:F0})");
                if (hiddenRect.End.X > 4f)
                    failures.Add($"safe-inrun-map: disabled Back button pulled onto canvas (endX={hiddenRect.End.X:F0})");
            }
            if (map.GetNodeOrNull<Control>("%DrawingTools") is { } drawTools &&
                Descendants(drawTools).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NMapDrawButton" && c.IsVisibleInTree()) is { } drawToolBtn)
            {
                await TapAsync(tree, CentreOf(drawToolBtn));
                await WaitFramesAsync(tree, 15);
                int drawToolTips = CountVisibleTips(tree);
                GD.Print($"jump-audit-landscape map-draw-tool tips={drawToolTips}");
                if (drawToolTips > 0)
                    tipIssues.Add($"map-draw-tool: {drawToolTips} touch hover tip(s): {DescribeVisibleTips(tree)}");
                await TapAsync(tree, CentreOf(drawToolBtn));
                await WaitFramesAsync(tree, 10);
            }
            if (backEnabled && mapBack.IsVisibleInTree())
            {
                await Audit("safe-inrun-map-back", () => !map.IsVisibleInTree(),
                    () => TapAsync(tree, CentreOf(mapBack)), checkTips: true);
            }
            else
            {
                Call(map, "Close", false);
                await WaitFramesAsync(tree, 25);
            }
        }
        else { Call(map, "Close", false); await WaitFramesAsync(tree, 25); }

        if (Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NDrawPileButton" && c.IsVisibleInTree()) is { } drawBtn)
        {
            await Audit("safe-inrun-draw-pile", () => FindScreen(tree, "NCardPileScreen") is { } p && p.IsVisibleInTree(),
                () => TapAsync(tree, CentreOf(drawBtn)));
            if (FindScreen(tree, "NCardPileScreen") is { } pileScreen &&
                pileScreen.GetNodeOrNull<Control>("BackButton") is { } pileBack && pileBack.IsVisibleInTree())
            {
                await Audit("safe-inrun-draw-pile-back", () => FindScreen(tree, "NCardPileScreen") is not { } p || !p.IsVisibleInTree(),
                    () => TapAsync(tree, CentreOf(pileBack)), checkTips: true);
            }
        }

        object? combatRoom = Prop(Prop(player, "RunState")!, "CurrentRoom");
        if (combatRoom != null && combatRoom.GetType().Name == "CombatRoom")
            Call(combatRoom, "AddExtraReward", player, NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.GoldReward"), 15, player));
        await Audit("safe-rewards-open", () => FindScreen(tree, "NRewardsScreen") != null,
            () => RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []));
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        if (FindScreen(tree, "NRewardsScreen") is { } rewardsScreen)
        {
            await WaitForOpenRowsAsync(tree, rewardsScreen);
            if (RewardButtons(rewardsScreen).FirstOrDefault(b => RewardKind(b) == "CardReward") is { } cardRew)
            {
                await Audit("safe-card-reward", () => FindScreen(tree, "NCardRewardSelectionScreen") != null,
                    () => TapAsync(tree, CentreOf(cardRew)));
                DismissFtues(tree, Sts2);
                await WaitFramesAsync(tree, 15);
                if (FindScreen(tree, "NCardRewardSelectionScreen") is { } offer &&
                    offer.GetNodeOrNull<Control>("UI/RewardAlternatives") is { } alts &&
                    alts.GetChildren().OfType<Control>().FirstOrDefault(c => c.Name != PhoneChooseButton.Name && c.IsVisibleInTree()) is { } skip)
                {
                    await Audit("safe-card-reward-skip", () => FindScreen(tree, "NCardRewardSelectionScreen") == null,
                        () => TapAsync(tree, CentreOf(skip)));
                }
            }
        }
        Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
        await WaitFramesAsync(tree, 25);

        player.GetType().GetProperty("Gold")!.SetValue(player, 999);
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        object merchant = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom"), "Instance")!;
        await Audit("safe-shop-inventory", () => Prop(merchant, "Inventory") is Control inv && inv.IsVisibleInTree(),
            () => { Call(merchant, "OpenInventory"); return Task.CompletedTask; });
        DismissFtues(tree, Sts2);
        if (Prop(merchant, "Inventory") is Control shopInv && shopInv.GetNodeOrNull<Control>("%BackButton") is { } shopBack)
        {
            await TapAsync(tree, CentreOf(shopBack));
            await WaitFramesAsync(tree, 40);
        }

        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["RestSite"]);
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        if (FindScreen(tree, "NRestSiteRoom") is { } restRoom &&
            Descendants(restRoom).OfType<Control>().FirstOrDefault(c => c.Name.ToString().Contains("Smith", StringComparison.OrdinalIgnoreCase) && c.IsVisibleInTree()) is { } smithBtn)
        {
            await Audit("safe-rest-smith", () => FindScreen(tree, "NDeckUpgradeSelectScreen") is { } u && u.IsVisibleInTree(),
                () => TapAsync(tree, CentreOf(smithBtn)));
            Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
            await WaitFramesAsync(tree, 25);
        }

        await OpenInRunGraphicsAsync(tree);
        await StepPaginatorAsync(tree, "PhoneScreenFit", 1, expectPortrait: null);
        await WaitFramesAsync(tree, 30);
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 25);

        await Audit("fs-inrun-pause", () => FindScreen(tree, "NPauseMenu") is { } p && p.IsVisibleInTree(),
            () => TapAsync(tree, CentreOf(pauseBtn)), checkTips: true);
        if (FindScreen(tree, "NPauseMenu") is { } fsPause && fsPause.GetNodeOrNull<Control>("BackButton") is { } fsPBack)
        {
            await TapAsync(tree, CentreOf(fsPBack));
            await WaitFramesAsync(tree, 35);
        }

        await TapAsync(tree, exactEnemySpot);
        await WaitFramesAsync(tree, 5);
        await Audit("fs-combat-start-enemy-spot", () => FindScreen(tree, "NCombatRoom") != null && GetLivingEnemyNodes(tree).Count > 0,
            () => EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL),
            checkTips: true);

        await (Task)typeof(NGame).GetMethod("ReturnToMainMenu")!.Invoke(game, null)!;
        await WaitFramesAsync(tree, 60);
        if (FindScreen(tree, "NEarlyAccessDisclaimer") is { } ea &&
            ea.FindChild("ProceedButton", recursive: true, owned: false) is Control eaProceed && eaProceed.IsVisibleInTree())
        {
            await TapAsync(tree, CentreOf(eaProceed));
            await WaitFramesAsync(tree, 25);
        }
        await Audit("fs-singleplayer", () => FindScreen(tree, "NSingleplayerSubmenu") is { } sp && sp.IsVisibleInTree(),
            () => { Call(game.MainMenu!, "OpenSingleplayerSubmenu"); return Task.CompletedTask; });
        if (Sts2.GetType(ScreensNs + "Dread.NDreadScreen") is { } fsDreadType)
        {
            await Audit("fs-dread", () => FindScreen(tree, "NDreadScreen") is { } d && d.IsVisibleInTree(),
                () =>
                {
                    object dread = Call(Prop(game.MainMenu!, "SubmenuStack")!, "GetSubmenuType", fsDreadType)!;
                    Call(dread, "InitializeSingleplayer");
                    Call(Prop(game.MainMenu!, "SubmenuStack")!, "Push", dread);
                    return Task.CompletedTask;
                });
        }
        PopAll(Prop(game.MainMenu!, "SubmenuStack")!);
        await WaitFramesAsync(tree, 20);
        await SetScreenFitFromMenuAsync(tree, game, 0);

        GD.Print($"jump-audit-landscape summary: failures={failures.Count} tipIssues={tipIssues.Count}");
        foreach (string f in failures) GD.Print("jump-audit-landscape FAILURE: " + f);
        foreach (string t in tipIssues) GD.Print("jump-audit-landscape TIP-ISSUE: " + t);
        if (failures.Count > 0 || tipIssues.Count > 0)
            throw new InvalidOperationException("jump-audit-landscape failed: " + string.Join("; ", failures.Concat(tipIssues)));
        GD.Print("jump-audit-landscape passed: no corner button jumps and no stale hover tips");
    }

    private static int CountVisibleTips(SceneTree tree) =>
        Descendants(tree.Root).OfType<Control>().Count(c => c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree());

    private static string DescribeVisibleTips(SceneTree tree)
    {
        var list = new List<string>();
        foreach (Control set in Descendants(tree.Root).OfType<Control>().Where(c => c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree()))
        {
            Control? owner = Field(set, "_owner") as Control;
            string ownerName = owner == null ? "null" : $"{owner.GetType().Name}:{owner.Name}(parent={owner.GetParent()?.GetType().Name})";
            string text = Descendants(set).OfType<RichTextLabel>()
                .Where(l => l.IsVisibleInTree())
                .Select(l => l.GetParsedText().Replace('\n', ' ').Trim())
                .FirstOrDefault(s => s.Length > 0) ?? "";
            if (text.Length > 40) text = text[..40];
            list.Add($"{ownerName} '{text}'");
        }
        return string.Join(", ", list);
    }

    private static string CornerKindOf(Control control)
    {
        for (Node? node = control; node != null; node = node.GetParent())
        {
            string name = node.GetType().Name;
            if (name is "NBackButton" or "NConfirmButton" or "NProceedButton") return name;
        }
        return "";
    }

    private static async Task AuditLandscapeJumpsAsync(
        SceneTree tree,
        string screen,
        Func<bool> shown,
        Func<Task> open,
        List<string> failures,
        List<string>? tipIssues)
    {
        Rect2 canvas = tree.Root.GetVisibleRect();
        var tracks = new Dictionary<ulong, LandscapeJumpTrack>();
        int frames = 0;

        void Sample()
        {
            if (frames >= JumpAuditFrames || (frames == 0 && !shown())) return;
            frames++;
            ulong tick = Time.GetTicksMsec();
            foreach (Control control in Descendants(tree.Root).OfType<Control>())
            {
                if (!IsJumpAudited(control) || !control.IsVisibleInTree()) continue;
                string corner = CornerKindOf(control);
                bool isPile = control.GetType().Name is "NDrawPileButton" or "NDiscardPileButton" or "NExhaustPileButton";
                if (corner.Length > 0 && control.GetType().Name != corner) continue;
                Rect2 rect = CanvasRectOf(control);
                bool onCanvas = rect.HasArea() && rect.Intersects(canvas);
                ulong id = control.GetInstanceId();
                bool first = !tracks.TryGetValue(id, out LandscapeJumpTrack? track);
                track ??= tracks[id] = new LandscapeJumpTrack(control.GetPath(), corner, isPile, rect, onCanvas);
                if (onCanvas && track.Slide is { } slide && Field(control, "_moveTween") is Tween tween && tween.IsValid() && tween.IsRunning())
                {
                    ulong tweenId = tween.GetInstanceId();
                    if (slide.Count > 0 && slide[^1].Frame == frames - 1 && slide[^1].TweenId != tweenId &&
                        MathF.Abs(slide[^1].X - rect.Position.X) > JumpStillMove)
                        track.Restarts++;
                    slide.Add((frames, tick, tweenId, tween.GetTotalElapsedTime(), rect.Position.X));
                }
                if (first) continue;
                if (onCanvas)
                {
                    if (track.FirstOnCanvas == null)
                    {
                        track.FirstOnCanvas = rect;
                        track.MinY = rect.Position.Y;
                        track.MaxY = rect.Position.Y;
                    }
                    else
                    {
                        float stepY = MathF.Abs(rect.Position.Y - track.Last.Position.Y);
                        if (stepY > track.MaxStepY)
                        {
                            track.MaxStepY = stepY;
                            track.MaxStepYFrame = frames;
                        }
                        track.MinY = Math.Min(track.MinY, rect.Position.Y);
                        track.MaxY = Math.Max(track.MaxY, rect.Position.Y);
                        float dx = rect.Position.X - track.Last.Position.X;
                        if (corner.Length > 0 && track.HasPrevDx)
                        {
                            if (track.PrevDx * dx < 0f && MathF.Abs(dx) >= 8f && MathF.Abs(track.PrevDx) >= 8f)
                            {
                                track.ReversalX = Math.Max(track.ReversalX, MathF.Abs(dx));
                                track.ReversalFrame = frames;
                            }
                            if (MathF.Abs(track.PrevDx) <= 3f && MathF.Abs(dx) >= 10f && !track.SlowingDown(frames))
                            {
                                track.SnapX = Math.Max(track.SnapX, MathF.Abs(dx));
                                track.SnapXFrame = frames;
                            }
                        }
                        track.PrevDx = dx;
                        track.HasPrevDx = true;
                    }
                }
                float moved = Math.Max(rect.Position.DistanceTo(track.Last.Position), rect.End.DistanceTo(track.Last.End));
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

        int cornerIssues = 0;
        int pileIssues = 0;
        int otherJumps = 0;
        foreach (LandscapeJumpTrack t in tracks.Values)
        {
            if (t.CornerKind.Length > 0 && t.FirstOnCanvas != null)
            {
                if (t.Slide is { Count: > 1 } slide)
                {
                    var positions = slide.Select(p => $"{p.Frame}/{p.Tick - slide[0].Tick}/{p.Elapsed * 1000:F1}/{p.X:F1}");
                    GD.Print($"jump-audit-landscape {screen} slide {t.CornerKind} restarts={t.Restarts} frame/ms/tweenMs/x={string.Join(" ", positions)}");
                }
                float ySpan = t.MaxY - t.MinY;
                bool postSettle = t.SettledAt != null;
                bool yJump = ySpan >= 2f;
                bool fight = t.ReversalX >= 8f;
                bool xSnap = t.SnapX >= 10f;
                if (postSettle || yJump || fight || xSnap || t.Restarts > 1)
                {
                    cornerIssues++;
                    Vector2 f = t.FirstOnCanvas.Value.Position;
                    Vector2 l = t.Last.Position;
                    GD.Print($"jump-audit-landscape {screen} CORNER {t.CornerKind} {t.Path} first=({f.X:F0},{f.Y:F0}) last=({l.X:F0},{l.Y:F0}) ySpan={ySpan:F1} maxStepY={t.MaxStepY:F1}@f{t.MaxStepYFrame} revX={t.ReversalX:F1}@f{t.ReversalFrame} snapX={t.SnapX:F1}@f{t.SnapXFrame} postSettle={(postSettle ? $"f{t.JumpFrame}" : "no")}");
                }
            }
            else if (t.IsPile && t.FirstOnCanvas != null && t.SettledAt != null)
            {
                pileIssues++;
                Vector2 delta = t.Last.Position - t.SettledAt.Value.Position;
                GD.Print($"jump-audit-landscape {screen} PILE {t.Path} moved ({delta.X:F0},{delta.Y:F0}) after settling @f{t.JumpFrame}");
            }
            else if (t.SettledAt != null && !t.Path.Contains("/Intent", StringComparison.Ordinal))
            {
                otherJumps++;
                Vector2 delta = t.Last.Position - t.SettledAt.Value.Position;
                GD.Print($"jump-audit-landscape {screen} OTHER {t.Path} moved ({delta.X:F0},{delta.Y:F0}) after settling @f{t.JumpFrame}");
            }
        }

        string tipsDesc = "";
        int tipsCount = 0;
        if (tipIssues != null)
        {
            tipsCount = CountVisibleTips(tree);
            if (tipsCount > 0)
            {
                tipsDesc = DescribeVisibleTips(tree);
                tipIssues.Add($"{screen}: {tipsCount} automatic hover tip(s): {tipsDesc}");
                GD.Print($"jump-audit-landscape {screen} STALE-TIPS count={tipsCount} {tipsDesc}");
            }
        }

        GD.Print($"jump-audit-landscape {screen} summary frames={frames} controls={tracks.Count} cornerIssues={cornerIssues} pileIssues={pileIssues} otherJumps={otherJumps} tips={tipsCount}");
        if (frames < JumpAuditFrames) failures.Add($"{screen}: shown for {frames} frames only");
        if (cornerIssues > 0) failures.Add($"{screen}: {cornerIssues} corner button jump(s)");
        if (pileIssues > 0) failures.Add($"{screen}: {pileIssues} combat pile snap(s)");
        await BetweenStepAsync(tree, "ljump-" + screen);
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
