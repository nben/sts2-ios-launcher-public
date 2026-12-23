using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;

namespace STS2Mobile.GameHost;

/// <summary>
/// <c>STS2_PORTRAIT_PROOF=&lt;state&gt;</c> opens a requested portrait/landscape UI or combat state directly for unattended simulator
/// verification. The run sequence uses the game's save so a subsequent launch can check its checkpoint.
/// </summary>
internal static partial class PortraitProof
{
    private const string NextStepSignalPath = "user://proof-next.txt";
    private const string RunSeed = "PORTRAITPROOF";

    public static async Task RunIfRequestedAsync(SceneTree tree, NGame game)
    {
        string mode = OS.GetEnvironment("STS2_PORTRAIT_PROOF");
        if (mode.Length == 0) return;
        try
        {
            await DismissEarlyAccessIfPresentAsync(tree);
            string language = OS.GetEnvironment("STS2_PROOF_LANGUAGE");
            if (language.Length > 0 || mode is "shop-potions" or "shop-potions-portrait")
            {
                language = language.Length == 0 ? "eng" : language;
                if (language is not ("eng" or "jpn" or "deu")) throw new ArgumentException("Proof language must be eng, jpn or deu.");
                object loc = StaticProp(GameType("MegaCrit.Sts2.Core.Localization.LocManager"), "Instance")!;
                if (!Equals(Prop(loc, "Language"), language)) Call(loc, "SetLanguage", language);
            }
            switch (mode)
            {
                case "settings-off":
                    await OpenGraphicsSettingsAsync(tree, game);
                    break;
                case "settings-live-on":
                    await OpenGraphicsSettingsAsync(tree, game);
                    await StepPaginatorAsync(tree, "PhonePortraitMode", 1, expectPortrait: true);
                    break;
                case "settings-default-on":
                    await OpenGraphicsSettingsAsync(tree, game);
                    await StepPaginatorAsync(tree, "PhonePortraitMode", 1, expectPortrait: true);
                    await StepPaginatorAsync(tree, "PhoneSetPortraitasDefault", 1, expectPortrait: null);
                    break;
                case "relaunch-portrait":
                    await WaitFramesAsync(tree, 45);
                    break;
                case "resume-sequence":
                    await ResumeSequenceAsync(tree);
                    break;
                case "settings-live-off":
                    await OpenGraphicsSettingsAsync(tree, game);
                    await StepPaginatorAsync(tree, "PhonePortraitMode", 0, expectPortrait: false);
                    break;
                case "run-potion-5":
                    await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: true, thirtyRelics: false, pageTwo: false);
                    break;
                case "run-relics-30":
                    await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: true, pageTwo: false);
                    break;
                case "run-relics-30-page2":
                    await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: true, pageTwo: true);
                    break;
                case "combat-suite":
                    await RunCombatProofSuiteAsync(tree, game);
                    break;
                case "between-suite":
                    await RunBetweenFightProofSuiteAsync(tree, game);
                    break;
                case "deck-browse":
                    await RunDeckBrowseAsync(tree, game);
                    break;
                case "portrait-combat-touch":
                    await RunCombatTouchAsync(tree, game);
                    break;
                case "audit-menus":
                    await RunMenuAuditAsync(tree, game);
                    break;
                case "mode-menus-portrait":
                    await RunModeMenusPortraitAsync(tree, game);
                    break;
                case "mode-rotation":
                    await RunModeRotationAsync(tree, game);
                    break;
                case "blitz-shop":
                    await RunBlitzShopAsync(tree, game);
                    break;
                case "hud-blitz":
                case "hud-dread":
                case "hud-daily":
                case "hud-custom":
                case "hud-start":
                case "hud-standard":
                    await RunHudAsync(tree, game, mode);
                    break;
                case "audit-run":
                    await RunInRunAuditAsync(tree, game);
                    break;
                case "audit-landscape":
                    await RunLandscapeRestoreAuditAsync(tree, game);
                    break;
                case "landscape-ux":
                    await RunLandscapeUxAsync(tree, game);
                    break;
                case "events-landscape":
                    await RunEventsLandscapeAsync(tree, game);
                    break;
                case "event-kill-glow":
                case "event-kill-glow-landscape":
                    await RunEventKillGlowAsync(tree, game, mode == "event-kill-glow");
                    break;
                case "audit-victory":
                case "audit-victory-landscape":
                    await RunVictoryAuditAsync(tree, game, mode == "audit-victory");
                    break;
                case "touch-suite":
                    await RunTouchSuiteAsync(tree, game, landscape: false);
                    break;
                case "touch-suite-landscape":
                    await RunTouchSuiteAsync(tree, game, landscape: true);
                    break;
                case "inspect-combat":
                case "inspect-combat-portrait":
                    await RunInspectCombatAsync(tree, game, mode == "inspect-combat-portrait");
                    break;
                case "touch-rewards":
                    await RunTouchRewardsAsync(tree, game);
                    break;
                case "jump-audit":
                    await RunJumpAuditAsync(tree, game);
                    break;
                case "jump-audit-landscape":
                    await RunLandscapeJumpAuditAsync(tree, game);
                    break;
                case "inspect-rewards":
                case "inspect-rewards-landscape":
                    await RunRewardInspectionAsync(tree, game, mode == "inspect-rewards");
                    break;
                case "loot-rows-landscape":
                    await RunLootRowsAsync(tree, game);
                    break;
                case "map-routes":
                case "map-routes-landscape":
                    await RunMapRoutesAsync(tree, game, mode == "map-routes");
                    break;
                case "touch-choices":
                    await RunTouchChoicesAsync(tree, game, landscape: false);
                    break;
                case "touch-choices-landscape":
                    await RunTouchChoicesAsync(tree, game, landscape: true);
                    break;
                case "selection-grid":
                case "selection-grid-portrait":
                    await RunSelectionGridAsync(tree, game, mode == "selection-grid-portrait");
                    break;
                case "read-card-landscape":
                    await RunReadCardAsync(tree, game);
                    break;
                case "landscape-end-turn":
                    await RunLandscapeEndTurnAsync(tree, game);
                    break;
                case "portrait-combat-clarity":
                    await RunPortraitCombatClarityAsync(tree, game);
                    break;
                case "discard-grid-portrait":
                    await RunDiscardGridAsync(tree, game);
                    break;
                case "compendium-portrait":
                    await RunCompendiumPortraitAsync(tree, game);
                    break;
                case "graphics-settings-landscape":
                    await RunGraphicsSettingsLandscapeAsync(tree, game);
                    break;
                case "choice-consequences":
                case "choice-consequences-portrait":
                    await RunChoiceConsequencesAsync(tree, game, mode == "choice-consequences-portrait");
                    break;
                case "shop-potions":
                case "shop-potions-portrait":
                    await RunShopPotionsAsync(tree, game, mode == "shop-potions-portrait");
                    break;
                case "choice-order":
                case "choice-order-portrait":
                    await RunChoiceOrderAsync(tree, game, mode == "choice-order-portrait");
                    break;
                case "run-sequence":
                case "run-sequence-portrait":
                    await RunSequenceAsync(tree, game, mode == "run-sequence-portrait");
                    break;
                case "landscape-hand-choices":
                    await RunLandscapeHandChoicesAsync(tree, game);
                    break;
                case "switch-mid-choice":
                    await RunSwitchMidChoiceAsync(tree, game);
                    break;
                case "inspect-combat-change":
                    await RunCombatChangeDuringInspectAsync(tree, game);
                    break;
                case "map-acts":
                    await RunMapActsAsync(tree, game);
                    break;
                case "hand-bosses-shop":
                    await RunHandBossesShopAsync(tree, game);
                    break;
                case "enemy-size":
                    await RunEnemySizeAsync(tree, game, bosses: false);
                    break;
                case "enemy-size-bosses":
                    await RunEnemySizeAsync(tree, game, bosses: true);
                    break;
                case "steam-lobby":
                    await RunSteamLobbyAsync();
                    break;
                case "screen-fit":
                    await RunScreenFitProofAsync(tree, game);
                    break;
                default:
                    GD.Print($"Portrait proof unknown mode: {mode}");
                    return;
            }
            Vector2I win = DisplayServer.WindowGetSize();
            GD.Print($"Portrait proof ready: {mode} window={win.X}x{win.Y} canvas={tree.Root.ContentScaleSize.X}x{tree.Root.ContentScaleSize.Y}");
        }
        catch (Exception error)
        {
            GD.Print($"Portrait proof failed ({mode}): {error}");
        }
    }

    private static async Task RunCombatProofSuiteAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();

        if (!STS2Mobile.Platform.SafeAreaCanvas.IsPortrait)
        {
            await OpenGraphicsSettingsAsync(tree, game);
            await StepPaginatorAsync(tree, "PhonePortraitMode", 1, expectPortrait: true);
            Node? backBtn = Descendants(tree.Root).FirstOrDefault(n =>
                n.Name == "BackButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
            backBtn?.Call("ForceClick");
            await WaitFramesAsync(tree, 25);
        }

        Assembly sts2 = typeof(NGame).Assembly;

        // 1. Ironclad run with 30 relics and 3 potions in Overgrowth 2-enemy combat.
        object ironcladPlayer = await StartProofRunAsync(
            tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: true, pageTwo: false, addThreePotions: true, closeRelicHover: true);

        await EnterEncounterAsync(sts2, tree, ironcladPlayer, "NIBBITS_NORMAL", 42UL);

        // Exhaust 4 cards through CardCmd.Exhaust so NExhaustPileButton animates into the HUD row next to Energy.
        await ExhaustCardsForProofAsync(sts2, ironcladPlayer, 4);

        // Replace the opening hand with ten cards, five per row, some costing more than the 2 of 3 Energy left so they draw darker.
        await ClearHandAsync(sts2, ironcladPlayer);
        string[] tenCardIds =
        [
            "ANGER", "ARMAMENTS", "BLOODLETTING", "BURNING_PACT", "BODY_SLAM",
            "DEFEND_IRONCLAD", "BASH", "CORRUPTION", "BARRICADE", "BLUDGEON",
        ];
        foreach (string cardId in tenCardIds)
            await RunConsoleCmdAsync(sts2, "CardConsoleCmd", ironcladPlayer, [cardId, "Hand"]);

        await SetPlayerEnergyAsync(sts2, ironcladPlayer, 2m);
        await RunConsoleCmdAsync(sts2, "BlockConsoleCmd", ironcladPlayer, ["8"]);
        await RunConsoleCmdAsync(sts2, "ApplyPowerConsoleCmd", ironcladPlayer, ["STRENGTH_POWER", "2", "0"]);
        await WaitFramesAsync(tree, 55);

        LogCombatSnapshot(tree, "combat-10-cards");
        await WaitForHostStepAckAsync(tree, "combat-10-cards");

        // 2. Play a card so the hand goes from 6 cards (two rows of 3) to 5 (one row).
        await TrimHandToAsync(sts2, ironcladPlayer, [
            "ARMAMENTS", "BODY_SLAM", "STRIKE_IRONCLAD", "BASH", "BARRICADE", "BLUDGEON"
        ]);
        await SetPlayerEnergyAsync(sts2, ironcladPlayer, 2m);
        await WaitFramesAsync(tree, 45);
        LogCombatSnapshot(tree, "combat-6-cards-before-collapse");
        await WaitForHostStepAckAsync(tree, "combat-6-cards-before-collapse");

        await DragCardOntoEnemyAsync(tree, cardIndexInHand: 2, releaseToPlay: true);
        await WaitFramesAsync(tree, 60);
        LogCombatSnapshot(tree, "combat-5-cards");
        await WaitForHostStepAckAsync(tree, "combat-5-cards");

        // 3. Touch-drag BASH onto enemy 0 and hold, so the step captures the targeting arrow and reticle, then release.
        await SetPlayerEnergyAsync(sts2, ironcladPlayer, 2m);
        await WaitFramesAsync(tree, 25);
        int bashIdx = FindHandCardIndexById(tree, "BASH");
        if (bashIdx < 0) bashIdx = 0;

        int hpBefore = GetEnemyHp(sts2, enemyIndex: 0);
        Vector2 releaseWinPos = await DragCardOntoEnemyAsync(tree, bashIdx, releaseToPlay: false);
        await WaitFramesAsync(tree, 25);
        LogCombatSnapshot(tree, "combat-targeting-arrow");
        await WaitForHostStepAckAsync(tree, "combat-targeting-arrow");

        SendMouseButton(releaseWinPos, pressed: false);
        await WaitFramesAsync(tree, 60);
        int hpAfter = GetEnemyHp(sts2, enemyIndex: 0);
        GD.Print($"Portrait proof targeting play result: enemy0HpBefore={hpBefore} enemy0HpAfter={hpAfter}");

        // 4. Crowded 5-enemy + Osty + 5 Defect orbs + 6 powers stress test on Necrobinder.
        await (Task)typeof(NGame).GetMethod("ReturnToMainMenu")!.Invoke(game, null)!;
        await WaitFramesAsync(tree, 25);
        await DismissEarlyAccessIfPresentAsync(tree);

        int necroIndex = FindCharacterIndex(sts2, "Necrobinder");
        object necroPlayer = await StartProofRunAsync(
            tree, game, characterIndex: necroIndex, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);

        await EnterEncounterAsync(sts2, tree, necroPlayer, "TWO_TAILED_RATS_NORMAL", 42UL);
        await SpawnExtraRatsUpToFiveAsync(sts2);
        await SummonOstyAndChannelOrbsAsync(sts2, necroPlayer);
        await RunConsoleCmdAsync(sts2, "BlockConsoleCmd", necroPlayer, ["14"]);
        foreach (string powerId in new[] { "STRENGTH_POWER", "DEXTERITY_POWER", "THORNS_POWER", "ARTIFACT_POWER", "BLUR_POWER", "BARRICADE_POWER" })
            await RunConsoleCmdAsync(sts2, "ApplyPowerConsoleCmd", necroPlayer, [powerId, "3", "0"]);

        // Seven cards in hand, so the hand fans in two rows (4 and 3).
        while (CountHandHolders(tree) < 7)
            await RunConsoleCmdAsync(sts2, "CardConsoleCmd", necroPlayer, ["DEFEND_NECROBINDER", "Hand"]);
        await SetPlayerEnergyAsync(sts2, necroPlayer, 3m);
        await WaitFramesAsync(tree, 60);

        LogCombatSnapshot(tree, "combat-5-enemies");
        await WaitForHostStepAckAsync(tree, "combat-5-enemies");

        // 5. Live toggle Portrait Mode -> Off mid-fight via TopBar Pause -> Settings -> Graphics -> Portrait Mode Off -> Resume.
        await TogglePortraitOffMidRunAsync(tree, sts2);
        await WaitFramesAsync(tree, 50);
        LogCombatSnapshot(tree, "combat-live-landscape");
        await WaitForHostStepAckAsync(tree, "combat-live-landscape");
    }

    /// <summary>
    /// Walks one portrait run through every between-fight screen (start-of-run ancient, map with boss, fight, spoils,
    /// 3- and 4-card rewards, master deck, shop and its inventory, event, rest site, treasure) and then turns Portrait Mode off
    /// live. Each step logs "Portrait proof step: name" and waits for the host's acknowledgement file so it can take a screenshot.
    /// </summary>
    private static async Task RunBetweenFightProofSuiteAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        GD.Print($"Portrait proof between-suite: launched portrait={STS2Mobile.Platform.SafeAreaCanvas.IsPortrait} ack={ProjectSettings.GlobalizePath(NextStepSignalPath)}");
        if (!STS2Mobile.Platform.SafeAreaCanvas.IsPortrait)
        {
            await OpenGraphicsSettingsAsync(tree, game);
            await StepPaginatorAsync(tree, "PhonePortraitMode", 1, expectPortrait: true);
            Node? backBtn = Descendants(tree.Root).FirstOrDefault(n =>
                n.Name == "BackButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
            backBtn?.Call("ForceClick");
            await WaitFramesAsync(tree, 25);
        }

        Assembly sts2 = typeof(NGame).Assembly;
        await BetweenStepAsync(tree, "main-menu");

        object player = await StartProofRunAsync(
            tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Type mapType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen")!;
        object? startMap = mapType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
        mapType.GetMethod("Close")?.Invoke(startMap, [false]);
        DismissFtues(tree, sts2);
        await WaitFramesAsync(tree, 20);
        await RunConsoleCmdAsync(sts2, "AncientConsoleCmd", player, ["NEOW"]);
        await WaitFramesAsync(tree, 150);
        await BetweenStepAsync(tree, "ancient");
        var ancientOptions = OptionButtons(tree);
        if (ancientOptions.Count == 0 || !ancientOptions.All(AncientTextFits) || !Separate(ancientOptions.Select(CanvasRectOf).ToArray()))
            throw new InvalidOperationException("Ancient options overlap or a description leaves its option.");

        // Map at the current row, then scrolled to the top so the boss medallion shows.
        object? map = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen")!
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
        map?.GetType().GetMethod("Open")!.Invoke(map, [false]);
        await WaitFramesAsync(tree, 120);
        await BetweenStepAsync(tree, "map");
        DismissFtues(tree, sts2);
        await WaitFramesAsync(tree, 20);
        if (map is Control mapControl && mapControl.GetNodeOrNull<Control>("TheMap") is { } theMap)
        {
            // A touch drag downwards scrolls the map towards the boss; the portrait range then holds it.
            float before = theMap.Position.Y;
            Transform2D toWin = tree.Root.GetFinalTransform();
            Vector2 from = toWin * new Vector2(540f, 1100f);
            Vector2 to = toWin * new Vector2(540f, 1800f);
            SendMouseMotion(from, Vector2.Zero, leftMask: false);
            SendMouseButton(from, pressed: true);
            await WaitFramesAsync(tree, 2);
            Vector2 previous = from;
            for (int i = 1; i <= 20; i++)
            {
                Vector2 point = from.Lerp(to, i / 20f);
                SendMouseMotion(point, point - previous, leftMask: true);
                previous = point;
                await WaitFramesAsync(tree, 1);
            }
            SendMouseButton(to, pressed: false);
            await WaitFramesAsync(tree, 60);
            GD.Print($"Portrait proof map drag: mapYBefore={before:F0} mapYAfter={theMap.Position.Y:F0} limits={PortraitBetweenLayout.MapScrollLimits(mapControl, tree.Root)}");
            await BetweenStepAsync(tree, "map-dragged");
        }
        if (map != null)
        {
            FieldInfo? target = map.GetType().GetField("_targetDragPos", BindingFlags.Instance | BindingFlags.NonPublic);
            float top = PortraitBetweenLayout.MapScrollLimits((Control)map, tree.Root).Max;
            target?.SetValue(map, new Vector2(0f, top));
            await WaitFramesAsync(tree, 60);
            await BetweenStepAsync(tree, "map-boss");
            map.GetType().GetMethod("Close")?.Invoke(map, [true]);
            await WaitFramesAsync(tree, 30);
        }

        // A fight won at once opens the spoils screen with its card reward.
        await EnterEncounterAsync(sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await RunConsoleCmdAsync(sts2, "WinConsoleCmd", player, []);
        await WaitFramesAsync(tree, 150);
        await BetweenStepAsync(tree, "rewards");

        Node? cardRewardButton = Descendants(tree.Root).FirstOrDefault(n =>
            n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Rewards.NRewardButton" &&
            n.GetType().GetProperty("Reward")?.GetValue(n)?.GetType().Name == "CardReward");
        cardRewardButton?.Call("ForceClick");
        await WaitFramesAsync(tree, 60);
        await TapFtueConfirmAsync(tree);
        await BetweenStepAsync(tree, "card-reward-3");

        Type overlayType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack", throwOnError: true)!;
        object overlays = overlayType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        ShowFourCardReward(sts2, player);
        await WaitFramesAsync(tree, 60);
        await TapFtueConfirmAsync(tree);
        await BetweenStepAsync(tree, "card-reward-4");
        overlayType.GetMethod("Clear")!.Invoke(overlays, null);
        await WaitFramesAsync(tree, 30);

        // A 38-card master deck in the 3-column grid.
        string[] deckFill = ["ANGER", "ARMAMENTS", "BLOODLETTING", "BURNING_PACT", "BODY_SLAM", "CORRUPTION", "BARRICADE", "BLUDGEON", "BASH", "CLOTHESLINE"];
        int deckCount = DeckCount(player);
        for (int i = 0; deckCount < 38; i++, deckCount++)
            await RunConsoleCmdAsync(sts2, "CardConsoleCmd", player, [deckFill[i % deckFill.Length], "Deck"]);
        overlayType.GetMethod("Clear")!.Invoke(overlays, null);
        // The deck opens as a player opens it, by a tap on the top bar's deck button; ShowScreen only if that fails.
        string opened = "none";
        if (Descendants(tree.Root).OfType<Control>().FirstOrDefault(n => n.GetType().Name == "NTopBar") is { } topBar &&
            topBar.GetNodeOrNull<Control>("%Deck") is { } deckButton && deckButton.IsVisibleInTree())
        {
            await TapAsync(tree, deckButton.GetGlobalTransformWithCanvas() * (deckButton.Size * 0.5f));
            await WaitFramesAsync(tree, 60);
            if (FindScreen(tree, "NDeckViewScreen") != null) opened = "top-bar-tap";
        }
        if (opened == "none")
        {
            sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.NDeckViewScreen")!.GetMethod("ShowScreen")!.Invoke(null, [player]);
            await WaitFramesAsync(tree, 60);
            opened = "show-screen";
        }
        GD.Print($"Portrait proof deck: opened by {opened}; first cards {DeckGridFirstCards(tree)}");
        await BetweenStepAsync(tree, "deck");
        Control deckSort = FindScreen(tree, "NDeckViewScreen")!.GetNode<Control>(PortraitDeckSort.NodeName);
        await TapDeckSortAsync(tree, deckSort, "CardTypeSorter");
        GD.Print($"Portrait proof deck: after the Card Type tap, first cards {DeckGridFirstCards(tree)}");
        await BetweenStepAsync(tree, "deck-sorted");
        CloseCapstone(sts2);
        overlayType.GetMethod("Clear")!.Invoke(overlays, null);
        await WaitFramesAsync(tree, 30);

        await RunConsoleCmdAsync(sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, sts2);
        await WaitFramesAsync(tree, 20);
        await BetweenStepAsync(tree, "shop");
        object? merchant = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom")!
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
        merchant?.GetType().GetMethod("OpenInventory")?.Invoke(merchant, null);
        await WaitFramesAsync(tree, 60);
        await BetweenStepAsync(tree, "shop-inventory");
        overlayType.GetMethod("Clear")!.Invoke(overlays, null);
        await WaitFramesAsync(tree, 30);

        foreach ((string id, string step) in new[] { ("SUNKEN_STATUE", "event"), ("AROMA_OF_CHAOS", "event-aroma"),
            ("WELCOME_TO_WONGOS", "event-wongos"), ("DOLL_ROOM", "event-dolls") })
        {
            await RunConsoleCmdAsync(sts2, "EventConsoleCmd", player, [id]);
            await WaitFramesAsync(tree, 120);
            await BetweenStepAsync(tree, step);
            var layout = FindScreen(tree, "NEventLayout") ?? throw new InvalidOperationException($"No layout for {id}.");
            var art = CanvasRectOf(layout.GetNode<Control>("%Portrait"));
            var text = CanvasRectOf(layout.GetNode<Control>("VBoxContainer"));
            var options = OptionButtons(tree).Select(CanvasRectOf).ToList();
            var safe = ScreenBounds(tree).Grow(1f);
            if (art.End.Y > text.Position.Y || !safe.Encloses(text) || options.Count == 0 ||
                !options.All(o => safe.Encloses(o) && o.Size.Y >= PortraitBands.MinTarget - 1f) || !Separate(options.ToArray()))
                throw new InvalidOperationException($"{id} art={art} text={text} options={string.Join(", ", options)} safe={safe}");
        }

        await RunConsoleCmdAsync(sts2, "RoomConsoleCmd", player, ["RestSite"]);
        await WaitFramesAsync(tree, 120);
        await BetweenStepAsync(tree, "rest");
        DismissFtues(tree, sts2);
        await WaitFramesAsync(tree, 20);
        await BetweenStepAsync(tree, "rest-clear");
        Control camp = FindScreen(tree, "NRestSiteRoom")!.GetNode<Control>("BgContainer");
        float floorY = Descendants(camp).OfType<TextureRect>().Where(c => c.Name.ToString().StartsWith("RestSiteBG", StringComparison.Ordinal))
            .Select(c => CanvasRectOf(c).End.Y).DefaultIfEmpty().Max();
        Rect2 view = tree.Root.GetVisibleRect();
        Vector2 seat = camp.GetNode<Control>("Character_1").GetGlobalTransformWithCanvas().Origin;
        if (floorY < view.End.Y - 2f || !view.Grow(-90f).HasPoint(seat))
            throw new InvalidOperationException($"Rest site floor={floorY:F0} seat={seat} view={view}");

        await RunConsoleCmdAsync(sts2, "RoomConsoleCmd", player, ["Treasure"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, sts2);
        await BetweenStepAsync(tree, "treasure");

        // Back to the shop, then Portrait Mode off live from the pause menu.
        await RunConsoleCmdAsync(sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        await TogglePortraitOffMidRunAsync(tree, sts2);
        await WaitFramesAsync(tree, 50);
        await BetweenStepAsync(tree, "landscape-shop");
        sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.NDeckViewScreen")!.GetMethod("ShowScreen")!.Invoke(null, [player]);
        await WaitFramesAsync(tree, 60);
        await BetweenStepAsync(tree, "landscape-deck");
    }

    /// <summary>The first six cards of the deck view's grid, in the order they stand (top row first, then left to right).</summary>
    private static string DeckGridFirstCards(SceneTree tree)
    {
        if (FindScreen(tree, "NDeckViewScreen") is not { } screen) return "(no deck view)";
        IEnumerable<Control> holders = Descendants(screen).OfType<Control>()
            .Where(c => c.GetType().Name == "NGridCardHolder" && c.IsVisibleInTree() && !c.IsQueuedForDeletion())
            .OrderBy(c => MathF.Round(c.GlobalPosition.Y)).ThenBy(c => c.GlobalPosition.X).Take(6);
        return string.Join(",", holders.Select(h => h.GetType().GetProperty("CardModel")?.GetValue(h) is { } model
            ? model.GetType().GetProperty("Id")?.GetValue(model)?.ToString() ?? model.GetType().Name : "?"));
    }

    private static async Task BetweenStepAsync(SceneTree tree, string step)
    {
        Vector2I win = DisplayServer.WindowGetSize();
        Vector2I canvas = tree.Root.ContentScaleSize;
        GD.Print($"Portrait proof step: {step} window={win.X}x{win.Y} canvas={canvas.X}x{canvas.Y} portrait={STS2Mobile.Platform.SafeAreaCanvas.IsPortrait} {PortraitBetweenLayout.DescribeForProof(tree.Root)}");
        GD.Print($"Portrait small: {step} {PortraitAudit.DescribeSmall(tree.Root)}");
        await WaitForHostStepAckAsync(tree, step);
    }

    private static void DismissFtues(SceneTree tree, Assembly sts2)
    {
        foreach (Node ftue in Descendants(tree.Root).Where(n => n.GetType().Namespace == "MegaCrit.Sts2.Core.Nodes.Ftue").ToList())
        {
            ftue.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy)
                .FirstOrDefault(m => m.Name == "CloseFtue" && m.GetParameters().Length == 0)
                ?.Invoke(ftue, null);
        }
        Type? modalType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer");
        object? modalInst = modalType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        modalType?.GetMethod("Clear")?.Invoke(modalInst, null);
    }

    private static int DeckCount(object player)
    {
        object? deck = player.GetType().GetProperty("Deck")?.GetValue(player);
        object? cards = deck?.GetType().GetProperty("Cards")?.GetValue(deck);
        return cards is ICollection collection ? collection.Count : 0;
    }

    private static void CloseCapstone(Assembly sts2)
    {
        Type? capstoneType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Capstones.NCapstoneContainer");
        object? capstoneInst = capstoneType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        capstoneType?.GetMethod("Close")?.Invoke(capstoneInst, null);
    }

    private static void ShowFourCardReward(Assembly sts2, object player)
    {
        Type optionsType = sts2.GetType("MegaCrit.Sts2.Core.Runs.CardCreationOptions", throwOnError: true)!;
        Type roomType = sts2.GetType("MegaCrit.Sts2.Core.Rooms.RoomType", throwOnError: true)!;
        object options = optionsType.GetMethod("ForRoom", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, [player, Enum.Parse(roomType, "Monster")])!;
        object cards = sts2.GetType("MegaCrit.Sts2.Core.Factories.CardFactory", throwOnError: true)!
            .GetMethod("CreateForReward", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, [player, 4, options])!;
        Type resultType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult", throwOnError: true)!;
        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(resultType))!;
        foreach (object card in (IEnumerable)cards) list.Add(card);
        Type altType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Cards.CardRewardAlternative")
            ?? sts2.GetTypes().First(t => t.Name == "CardRewardAlternative");
        IList alts = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(altType))!;
        sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardSelectionScreen", throwOnError: true)!
            .GetMethod("ShowScreen", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [list, alts]);
    }

    private static async Task EnterEncounterAsync(Assembly sts2, SceneTree tree, object player, string encounterId, ulong seed)
    {
        await RunConsoleCmdAsync(sts2, "FightConsoleCmd", player, [encounterId, seed.ToString()]);

        Type combatMgrType = sts2.GetType("MegaCrit.Sts2.Core.Combat.CombatManager", throwOnError: true)!;
        PropertyInfo instProp = combatMgrType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!;
        PropertyInfo inProgProp = combatMgrType.GetProperty("IsInProgress")!;
        PropertyInfo startingProp = combatMgrType.GetProperty("IsStarting")!;
        Type? endTurnType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton");
        FieldInfo? endTurnStateField = endTurnType?.GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        for (int frame = 0; frame < 360; frame++)
        {
            await WaitFramesAsync(tree, 1);
            object? mgr = instProp.GetValue(null);
            bool inProg = mgr != null && (bool)(inProgProp.GetValue(mgr) ?? false);
            bool starting = mgr != null && (bool)(startingProp.GetValue(mgr) ?? false);
            Node? endTurnBtn = Descendants(tree.Root).FirstOrDefault(n => n.Name == "EndTurnButton");
            bool endTurnReady = endTurnBtn != null && endTurnStateField != null && Convert.ToInt32(endTurnStateField.GetValue(endTurnBtn) ?? 2) == 0;
            bool ftueUp = Descendants(tree.Root).Any(n => n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Ftue.NCombatRulesFtue");
            if (inProg && !starting && CountHandHolders(tree) >= 5 && (endTurnReady || ftueUp))
                break;
        }

        await WaitFramesAsync(tree, 35);
        DismissCombatFtueIfPresent(tree, sts2);
        await WaitFramesAsync(tree, 30);
    }

    private static void DismissCombatFtueIfPresent(SceneTree tree, Assembly sts2)
    {
        Node? ftue = Descendants(tree.Root).FirstOrDefault(n =>
            n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Ftue.NCombatRulesFtue");
        if (ftue != null)
        {
            MethodInfo? closeFtue = ftue.GetType().GetMethod(
                "CloseFtue",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy);
            closeFtue?.Invoke(ftue, null);
        }

        Type? modalType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer");
        object? modalInst = modalType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        modalType?.GetMethod("Clear")?.Invoke(modalInst, null);
    }

    private static async Task RunConsoleCmdAsync(Assembly sts2, string cmdClassName, object player, string[] args)
    {
        Type? cmdType = sts2.GetType("MegaCrit.Sts2.Core.DevConsole.ConsoleCommands." + cmdClassName);
        if (cmdType == null) return;
        object cmd = Activator.CreateInstance(cmdType)!;
        object result = cmdType.GetMethod("Process")!.Invoke(cmd, [player, args])!;
        FieldInfo? taskField = result.GetType().GetField("task");
        if (taskField?.GetValue(result) is Task task)
            await task;
    }

    private static async Task SetPlayerEnergyAsync(Assembly sts2, object player, decimal amount)
    {
        Type playerCmdType = sts2.GetType("MegaCrit.Sts2.Core.Commands.PlayerCmd", throwOnError: true)!;
        MethodInfo setEnergy = playerCmdType.GetMethod("SetEnergy", BindingFlags.Public | BindingFlags.Static)!;
        if (setEnergy.Invoke(null, [amount, player]) is Task task)
            await task;
    }

    private static async Task ExhaustCardsForProofAsync(Assembly sts2, object player, int count)
    {
        Type choiceCtxType = sts2.GetType("MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext", throwOnError: true)!;
        object ctx = Activator.CreateInstance(choiceCtxType)!;
        Type cardCmdType = sts2.GetType("MegaCrit.Sts2.Core.Commands.CardCmd", throwOnError: true)!;
        MethodInfo exhaustMethod = cardCmdType.GetMethod("Exhaust", BindingFlags.Public | BindingFlags.Static)!;

        Type pileTypeEnum = sts2.GetType("MegaCrit.Sts2.Core.Entities.Cards.PileType", throwOnError: true)!;
        Type pileExtType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Cards.PileTypeExtensions") ??
                           sts2.GetTypes().First(t => t.GetMethod("GetPile", BindingFlags.Public | BindingFlags.Static) != null);
        object drawEnum = Enum.ToObject(pileTypeEnum, 1); // PileType.Draw
        object drawPile = pileExtType.GetMethod("GetPile", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [drawEnum, player])!;

        for (int i = 0; i < count; i++)
        {
            await RunConsoleCmdAsync(sts2, "CardConsoleCmd", player, ["STRIKE_IRONCLAD", "Draw"]);
            var drawCards = ((IEnumerable)drawPile.GetType().GetProperty("Cards")!.GetValue(drawPile)!).Cast<object>().ToList();
            if (drawCards.Count == 0) continue;
            object card = drawCards[^1];
            if (exhaustMethod.Invoke(null, [ctx, card, false, false]) is Task t)
                await t;
        }
    }

    private static async Task ClearHandAsync(Assembly sts2, object player)
    {
        Type pileTypeEnum = sts2.GetType("MegaCrit.Sts2.Core.Entities.Cards.PileType", throwOnError: true)!;
        Type pileExtType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Cards.PileTypeExtensions") ??
                           sts2.GetTypes().First(t => t.GetMethod("GetPile", BindingFlags.Public | BindingFlags.Static) != null);
        object handEnum = Enum.ToObject(pileTypeEnum, 2); // PileType.Hand
        object handPile = pileExtType.GetMethod("GetPile", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [handEnum, player])!;
        var cards = ((IEnumerable)handPile.GetType().GetProperty("Cards")!.GetValue(handPile)!).Cast<object>().ToList();

        Type cardPileCmd = sts2.GetType("MegaCrit.Sts2.Core.Commands.CardPileCmd", throwOnError: true)!;
        MethodInfo removeSingle = cardPileCmd.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "RemoveFromCombat" && m.GetParameters()[0].ParameterType.Name == "CardModel");
        foreach (object card in cards)
        {
            if (removeSingle.Invoke(null, [card, false]) is Task t)
                await t;
        }
    }

    private static async Task TrimHandToAsync(Assembly sts2, object player, string[] cardIds)
    {
        await ClearHandAsync(sts2, player);
        foreach (string id in cardIds)
            await RunConsoleCmdAsync(sts2, "CardConsoleCmd", player, [id, "Hand"]);
    }

    private static async Task<Vector2> DragCardOntoEnemyAsync(SceneTree tree, int cardIndexInHand, bool releaseToPlay)
    {
        var holders = Descendants(tree.Root)
            .Where(n => n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder" &&
                        n.GetParent()?.Name == "CardHolderContainer" &&
                        (n as CanvasItem)?.IsVisibleInTree() == true)
            .Cast<Control>()
            .ToList();
        Control holder = holders[Math.Clamp(cardIndexInHand, 0, holders.Count - 1)];

        var enemyNodes = GetLivingEnemyNodes(tree);
        Control enemy = enemyNodes[0];
        Control enemyHitbox = (Control)enemy.GetType().GetProperty("Hitbox")!.GetValue(enemy)!;

        Transform2D toWin = tree.Root.GetFinalTransform();
        Vector2 startCanvas = holder.GlobalPosition + new Vector2(0f, -65f);
        Vector2 midCanvas = new(540f, 1180f);
        Vector2 endCanvas = enemyHitbox.GlobalPosition + enemyHitbox.Size * enemy.Scale * 0.5f;

        Vector2 startWin = toWin * startCanvas;
        Vector2 midWin = toWin * midCanvas;
        Vector2 endWin = toWin * endCanvas;

        SendMouseMotion(startWin, Vector2.Zero, leftMask: false);
        await WaitFramesAsync(tree, 3);
        SendMouseButton(startWin, pressed: true);
        await WaitFramesAsync(tree, 4);

        const int steps = 10;
        Vector2 prev = startWin;
        for (int s = 1; s <= steps; s++)
        {
            float t = (float)s / steps;
            Vector2 p = t < 0.5f ? startWin.Lerp(midWin, t * 2f) : midWin.Lerp(endWin, (t - 0.5f) * 2f);
            SendMouseMotion(p, p - prev, leftMask: true);
            prev = p;
            await WaitFramesAsync(tree, 2);
        }

        await WaitFramesAsync(tree, 6);
        if (releaseToPlay)
        {
            SendMouseButton(endWin, pressed: false);
        }
        return endWin;
    }

    private static void SendMouseButton(Vector2 winPos, bool pressed)
    {
        var ev = new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left,
            Pressed = pressed,
            ButtonMask = pressed ? MouseButtonMask.Left : 0,
            Position = winPos,
            GlobalPosition = winPos,
        };
        Input.ParseInputEvent(ev);
    }

    private static void SendMouseMotion(Vector2 winPos, Vector2 relative, bool leftMask)
    {
        var ev = new InputEventMouseMotion
        {
            Position = winPos,
            GlobalPosition = winPos,
            Relative = relative,
            ButtonMask = leftMask ? MouseButtonMask.Left : 0,
        };
        Input.ParseInputEvent(ev);
    }

    private static async Task SpawnExtraRatsUpToFiveAsync(Assembly sts2)
    {
        Type combatMgrType = sts2.GetType("MegaCrit.Sts2.Core.Combat.CombatManager", throwOnError: true)!;
        object mgr = combatMgrType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        object combatState = combatMgrType.GetMethod("DebugOnlyGetState")!.Invoke(mgr, null)!;

        Type ratType = sts2.GetType("MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat", throwOnError: true)!;
        Type creatureCmd = sts2.GetType("MegaCrit.Sts2.Core.Commands.CreatureCmd", throwOnError: true)!;
        MethodInfo addGeneric = creatureCmd.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Add" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
            .MakeGenericMethod(ratType);

        foreach (string slot in new[] { "first", "second" })
        {
            var enemies = (ICollection)combatState.GetType().GetProperty("Enemies")!.GetValue(combatState)!;
            if (enemies.Count >= 5) break;
            if (addGeneric.Invoke(null, [combatState, slot]) is Task t)
                await t;
        }
    }

    private static async Task SummonOstyAndChannelOrbsAsync(Assembly sts2, object player)
    {
        Type choiceCtxType = sts2.GetType("MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext", throwOnError: true)!;
        object ctx = Activator.CreateInstance(choiceCtxType)!;

        Type ostyCmd = sts2.GetType("MegaCrit.Sts2.Core.Commands.OstyCmd", throwOnError: true)!;
        MethodInfo summon = ostyCmd.GetMethod("Summon", BindingFlags.Public | BindingFlags.Static)!;
        if (summon.Invoke(null, [ctx, player, 25m, null]) is Task summonTask)
            await summonTask;

        Type orbCmd = sts2.GetType("MegaCrit.Sts2.Core.Commands.OrbCmd", throwOnError: true)!;
        if (orbCmd.GetMethod("AddSlots", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, [player, 5]) is Task slotsTask)
            await slotsTask;

        await ChannelOrbsAsync(sts2, player, ctx, orbCmd);
    }

    private static async Task ChannelOrbsAsync(Assembly sts2, object player, object ctx, Type orbCmd)
    {
        MethodInfo channelGeneric = orbCmd.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Channel" && m.IsGenericMethodDefinition);
        foreach (string orbClass in new[] { "LightningOrb", "FrostOrb", "DarkOrb", "PlasmaOrb", "GlassOrb" })
        {
            Type? orbType = sts2.GetType("MegaCrit.Sts2.Core.Models.Orbs." + orbClass);
            if (orbType == null) continue;
            if (channelGeneric.MakeGenericMethod(orbType).Invoke(null, [ctx, player]) is Task chTask)
                await chTask;
        }
    }

    private static Task TogglePortraitOffMidRunAsync(SceneTree tree, Assembly sts2) => TogglePortraitMidRunAsync(tree, sts2, portrait: false);

    /// <summary>Portrait Mode switched in a run as a player does: pause, Settings, Graphics, the row, and back to the run.</summary>
    private static async Task TogglePortraitMidRunAsync(SceneTree tree, Assembly sts2, bool portrait)
    {
        Node? pauseBtn = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "PauseButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
        pauseBtn?.Call("ForceClick");
        await WaitFramesAsync(tree, 25);

        Node? settingsBtn = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "Settings" && n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenuButton" &&
            (n as CanvasItem)?.IsVisibleInTree() == true);
        settingsBtn?.Call("ForceClick");
        await WaitFramesAsync(tree, 25);

        Node? graphicsTab = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "Graphics" && n.GetParent()?.Name == "SettingsTabManager" && (n as CanvasItem)?.IsVisibleInTree() == true);
        graphicsTab?.Call("ForceClick");
        await WaitFramesAsync(tree, 25);

        await StepPaginatorAsync(tree, "PhonePortraitMode", portrait ? 1 : 0, expectPortrait: portrait);

        Type? capstoneType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Capstones.NCapstoneContainer");
        object? capstoneInst = capstoneType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        capstoneType?.GetMethod("Close")?.Invoke(capstoneInst, null);
    }

    /// <summary>Verifies landscape Screen Fit (Safe Area vs. Full Screen) live mid-combat via Settings > Graphics.</summary>
    private static async Task RunScreenFitProofAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        await EnsureSafeAreaAsync(tree, game);
        Assembly sts2 = typeof(NGame).Assembly;
        int foolIndex = FindCharacterIndex(sts2, "Fool");
        object player = await StartProofRunAsync(tree, game, characterIndex: foolIndex, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Type mapType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen")!;
        object? startMap = mapType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
        mapType.GetMethod("Close")?.Invoke(startMap, [false]);
        DismissFtues(tree, sts2);
        await WaitFramesAsync(tree, 20);
        await EnterEncounterAsync(sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await WaitFramesAsync(tree, 60);
        DismissFtues(tree, sts2);
        await WaitFramesAsync(tree, 20);

        await ScreenFitStepAsync(tree, "screen-fit-safearea");

        await OpenInRunGraphicsAsync(tree);
        await ScreenFitStepAsync(tree, "screen-fit-settings");
        await StepPaginatorAsync(tree, "PhoneScreenFit", 1, expectPortrait: null);
        CloseCapstone(sts2);
        await WaitFramesAsync(tree, 25);
        await ScreenFitStepAsync(tree, "screen-fit-fullscreen");

        await OpenInRunGraphicsAsync(tree);
        await StepPaginatorAsync(tree, "PhoneScreenFit", 0, expectPortrait: null);
        CloseCapstone(sts2);
        await WaitFramesAsync(tree, 25);
        await ScreenFitStepAsync(tree, "screen-fit-restored");
    }

    private static async Task OpenInRunGraphicsAsync(SceneTree tree)
    {
        Node? pauseBtn = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "PauseButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
        pauseBtn?.Call("ForceClick");
        await WaitFramesAsync(tree, 25);

        Node? settingsBtn = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "Settings" && n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenuButton" &&
            (n as CanvasItem)?.IsVisibleInTree() == true);
        settingsBtn?.Call("ForceClick");
        await WaitFramesAsync(tree, 25);

        Node? graphicsTab = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "Graphics" && n.GetParent()?.Name == "SettingsTabManager" && (n as CanvasItem)?.IsVisibleInTree() == true);
        graphicsTab?.Call("ForceClick");
        await WaitFramesAsync(tree, 25);
    }

    private static async Task ScreenFitStepAsync(SceneTree tree, string step)
    {
        Vector2I win = DisplayServer.WindowGetSize();
        Vector2I canvas = tree.Root.ContentScaleSize;
        Vector2 visible = tree.Root.GetVisibleRect().Size;
        GD.Print($"Portrait proof step: {step} window={win.X}x{win.Y} canvas={canvas.X}x{canvas.Y} visible={visible.X:F0}x{visible.Y:F0} aspect={tree.Root.ContentScaleAspect} fit={STS2Mobile.Platform.SafeAreaCanvas.ScreenFit} sideInset={STS2Mobile.Platform.SafeAreaCanvas.SideInset():0.####}");
        await WaitForHostStepAckAsync(tree, step);
    }

    private static int FindCharacterIndex(Assembly sts2, string className)
    {
        Type modelDbType = sts2.GetType("MegaCrit.Sts2.Core.Models.ModelDb", throwOnError: true)!;
        var characters = ((IEnumerable)modelDbType.GetProperty("AllCharacters")!.GetValue(null)!).Cast<object>().ToList();
        for (int i = 0; i < characters.Count; i++)
        {
            if (characters[i].GetType().Name.Equals(className, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return 0;
    }

    private static int FindHandCardIndexById(SceneTree tree, string entryId)
    {
        var holders = Descendants(tree.Root)
            .Where(n => n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder" &&
                        (n as CanvasItem)?.IsVisibleInTree() == true)
            .ToList();
        for (int i = 0; i < holders.Count; i++)
        {
            object? cardNode = holders[i].GetType().GetProperty("CardNode")?.GetValue(holders[i]);
            object? model = cardNode?.GetType().GetProperty("Model")?.GetValue(cardNode);
            object? modelId = model?.GetType().GetProperty("Id")?.GetValue(model);
            string? entry = modelId?.GetType().GetProperty("Entry")?.GetValue(modelId) as string;
            if (string.Equals(entry, entryId, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static List<Control> GetLivingEnemyNodes(SceneTree tree)
    {
        var list = new List<Control>();
        foreach (Node n in Descendants(tree.Root))
        {
            if (n is not Control c || c.GetType().FullName != "MegaCrit.Sts2.Core.Nodes.Combat.NCreature")
                continue;
            object? entity = c.GetType().GetProperty("Entity")?.GetValue(c);
            if (entity == null) continue;
            int side = Convert.ToInt32(entity.GetType().GetProperty("Side")?.GetValue(entity) ?? 0);
            bool dead = (bool)(entity.GetType().GetProperty("IsDead")?.GetValue(entity) ?? true);
            if (side == 2 && !dead)
                list.Add(c);
        }
        return list;
    }

    private static int GetEnemyHp(Assembly sts2, int enemyIndex)
    {
        Type combatMgrType = sts2.GetType("MegaCrit.Sts2.Core.Combat.CombatManager", throwOnError: true)!;
        object mgr = combatMgrType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        object state = combatMgrType.GetMethod("DebugOnlyGetState")!.Invoke(mgr, null)!;
        var enemies = ((IEnumerable)state.GetType().GetProperty("Enemies")!.GetValue(state)!).Cast<object>().ToList();
        if (enemyIndex < 0 || enemyIndex >= enemies.Count) return -1;
        return Convert.ToInt32(enemies[enemyIndex].GetType().GetProperty("CurrentHp")!.GetValue(enemies[enemyIndex]));
    }

    private static int CountHandHolders(SceneTree tree) =>
        Descendants(tree.Root).Count(n =>
            n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder" &&
            n.GetParent()?.Name == "CardHolderContainer" &&
            (n as CanvasItem)?.IsVisibleInTree() == true);

    private static void LogCombatSnapshot(SceneTree tree, string step)
    {
        Vector2I win = DisplayServer.WindowGetSize();
        Vector2I canvas = tree.Root.ContentScaleSize;
        int handCount = CountHandHolders(tree);
        Control? energy = Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.Name == "EnergyCounterContainer");
        Control? endTurn = Descendants(tree.Root).OfType<Control>().FirstOrDefault(c => c.Name == "EndTurnButton");
        var enemies = Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Combat.NCreature")
            .Select(c => $"{c.Name}@({c.GlobalPosition.X:F0},{c.GlobalPosition.Y:F0})")
            .ToArray();
        GD.Print(
            $"Portrait proof step: {step} window={win.X}x{win.Y} canvas={canvas.X}x{canvas.Y} " +
            $"hand={handCount} energyY={energy?.GlobalPosition.Y:F0} endTurn=({endTurn?.GlobalPosition.X:F0},{endTurn?.GlobalPosition.Y:F0}) " +
            $"creatures=[{string.Join(", ", enemies)}]");
    }

    private static void ClearNextStepFile()
    {
        if (Godot.FileAccess.FileExists(NextStepSignalPath))
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(NextStepSignalPath));
    }

    private static async Task WaitForHostStepAckAsync(SceneTree tree, string step)
    {
        for (int i = 0; i < 1800; i++)
        {
            if (Godot.FileAccess.FileExists(NextStepSignalPath))
            {
                ClearNextStepFile();
                await WaitFramesAsync(tree, 5);
                return;
            }
            await WaitFramesAsync(tree, 2);
        }
        GD.Print($"Portrait proof step ack timeout: {step}");
    }

    internal static async Task DismissEarlyAccessIfPresentAsync(SceneTree tree)
    {
        await WaitFramesAsync(tree, 15);
        Node? disclaimer = Descendants(tree.Root).FirstOrDefault(n =>
            n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NEarlyAccessDisclaimer");
        if (disclaimer == null) return;

        Assembly sts2 = typeof(NGame).Assembly;
        Type? hotkeyMgrType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NHotkeyManager");
        object? hotkeyMgr = hotkeyMgrType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        hotkeyMgrType?.GetMethod("RemoveBlockingScreen")?.Invoke(hotkeyMgr, [disclaimer]);

        Type? modalType = sts2.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer");
        object? modalMgr = modalType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        modalType?.GetMethod("Clear")?.Invoke(modalMgr, null);

        disclaimer.QueueFree();
        await WaitFramesAsync(tree, 10);
    }

    private static async Task OpenGraphicsSettingsAsync(SceneTree tree, NGame game)
    {
        await WaitFramesAsync(tree, 15);
        object menu = game.MainMenu!;
        menu.GetType().GetMethod("OpenSettingsMenu", Type.EmptyTypes)!.Invoke(menu, null);
        await WaitFramesAsync(tree, 30);

        Node? graphicsTab = Descendants(tree.Root).FirstOrDefault(n =>
            n.Name == "Graphics" && n.GetParent()?.Name == "SettingsTabManager" && (n as CanvasItem)?.IsVisibleInTree() == true);
        graphicsTab?.Call("ForceClick");
        await WaitFramesAsync(tree, 30);
    }

    private static async Task StepPaginatorAsync(SceneTree tree, string rowName, int targetIndex, bool? expectPortrait)
    {
        Node? row = Descendants(tree.Root).FirstOrDefault(n => n.Name == rowName);
        PhoneOptionPaginator? paginator = row?.GetChildren().OfType<PhoneOptionPaginator>().FirstOrDefault();
        if (paginator == null) throw new InvalidOperationException($"Missing paginator in {rowName}.");
        paginator.SelectForProof(targetIndex);

        if (expectPortrait is { } portrait)
        {
            for (int frame = 0; frame < 90; frame++)
            {
                await WaitFramesAsync(tree, 1);
                Vector2I size = DisplayServer.WindowGetSize();
                if (portrait ? size.Y >= size.X : size.X >= size.Y) break;
            }
        }
        await WaitFramesAsync(tree, 30);
    }

    private static async Task<object> StartProofRunAsync(
        SceneTree tree,
        NGame game,
        int characterIndex,
        bool fivePotions,
        bool thirtyRelics,
        bool pageTwo,
        bool addThreePotions = false,
        bool closeRelicHover = false,
        bool shouldSave = false,
        string mode = "Standard",
        Array? modifiers = null,
        bool startingLoadout = false)
    {
        Assembly sts2 = typeof(NGame).Assembly;
        Type modelDbType = sts2.GetType("MegaCrit.Sts2.Core.Models.ModelDb", throwOnError: true)!;
        Type playerType = sts2.GetType("MegaCrit.Sts2.Core.Entities.Players.Player", throwOnError: true)!;
        Type actModelType = sts2.GetType("MegaCrit.Sts2.Core.Models.ActModel", throwOnError: true)!;
        Type modifierModelType = sts2.GetType("MegaCrit.Sts2.Core.Models.ModifierModel", throwOnError: true)!;
        Type gameModeType = sts2.GetType("MegaCrit.Sts2.Core.Runs.GameMode", throwOnError: true)!;

        var characters = ((IEnumerable)modelDbType.GetProperty("AllCharacters")!.GetValue(null)!).Cast<object>().ToList();
        object character = characters[Math.Clamp(characterIndex, 0, characters.Count - 1)];

        void Equip(object player, int slotsAscensionTakes, bool silent)
        {
            if (startingLoadout) return;
            playerType.GetProperty("Gold")!.SetValue(player, 1420);
            if (!fivePotions && !addThreePotions) return;

            int currentMax = (int)(playerType.GetProperty("MaxPotionCount")?.GetValue(player) ?? 3);
            int targetMax = (fivePotions ? 4 : 3) + slotsAscensionTakes;
            if (currentMax < targetMax)
                playerType.GetMethod("AddToMaxPotionCount")!.Invoke(player, [targetMax - currentMax]);

            var potions = ((IEnumerable)modelDbType.GetProperty("AllPotions")!.GetValue(null)!).Cast<object>().Take(3).ToList();
            MethodInfo addPotion = playerType.GetMethod("AddPotionInternal")!;
            foreach (object canonical in potions)
            {
                object mutable = canonical.GetType().GetMethod("ToMutable")!.Invoke(canonical, null)!;
                addPotion.Invoke(player, [mutable, -1, silent]);
            }
        }

        object acts = actModelType.GetMethod("GetDefaultList", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        MethodInfo startRun = typeof(NGame).GetMethod("StartNewSingleplayerRun")!;
        bool takesPlayer = startRun.GetParameters()[0].ParameterType == playerType;
        modifiers ??= Array.CreateInstance(modifierModelType, 0);
        object gameMode = Enum.Parse(gameModeType, takesPlayer && mode == "Custom" ? "Standard" : mode);
        int ascension = startingLoadout ? 0 : mode switch { "Blitz" => 5, "Daily" => 0, _ => 10 };
        DateTimeOffset? dailyTime = mode == "Daily" ? DateTimeOffset.UnixEpoch : null;
        object player;
        if (takesPlayer)
        {
            object unlockState = typeof(SaveManager).GetMethod("GenerateUnlockStateFromProgress")!.Invoke(SaveManager.Instance, null)!;
            MethodInfo createPlayer = playerType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m.Name == "CreateForNewRun" && m.GetParameters().Length == 3);
            player = createPlayer.Invoke(null, [character, unlockState, 1UL])!;
            Equip(player, slotsAscensionTakes: 1, silent: true); // Ascension 10 takes a potion slot during InitializeNewRun.
            await (Task)startRun.Invoke(game, [player, shouldSave, acts, modifiers, RunSeed, gameMode, mode == "Custom", ascension, dailyTime])!;
        }
        else
        {
            // Where StartNewSingleplayerRun takes the character, the game makes the run's player, so it is equipped after the start.
            var runTask = (Task)startRun.Invoke(game, [character, shouldSave, acts, modifiers, RunSeed, gameMode, ascension, dailyTime])!;
            await runTask;
            object runState = runTask.GetType().GetProperty("Result")!.GetValue(runTask)!;
            player = ((IEnumerable)runState.GetType().GetProperty("Players")!.GetValue(runState)!).Cast<object>().First();
            Equip(player, slotsAscensionTakes: 0, silent: false);
        }
        await WaitFramesAsync(tree, 60);

        if (fivePotions)
        {
            int afterMax = (int)(playerType.GetProperty("MaxPotionCount")?.GetValue(player) ?? 4);
            if (afterMax < 5)
            {
                playerType.GetMethod("AddToMaxPotionCount")!.Invoke(player, [5 - afterMax]);
                await WaitFramesAsync(tree, 15);
            }
            Node? holder = Descendants(tree.Root).FirstOrDefault(n =>
                n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Potions.NPotionHolder" &&
                (bool)(n.GetType().GetProperty("HasPotion")?.GetValue(n) ?? false));
            holder?.GetType().GetMethod("OpenPotionPopup", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(holder, null);
            await WaitFramesAsync(tree, 25);
        }

        if (thirtyRelics)
        {
            await FillRelicInventoryAsync(tree, player, 30);

            if (pageTwo)
            {
                if (Descendants(tree.Root).FirstOrDefault(n => n.Name == "PortraitRelicPager") is Button pager)
                    pager.EmitSignal(BaseButton.SignalName.Pressed);
                await WaitFramesAsync(tree, 20);
            }

            if (!closeRelicHover)
            {
                Node? visibleHolder = Descendants(tree.Root).FirstOrDefault(n =>
                    n.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Relics.NRelicInventoryHolder" &&
                    (n as CanvasItem)?.IsVisibleInTree() == true);
                visibleHolder?.GetType().GetMethod("OnFocus", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(visibleHolder, null);
                await WaitFramesAsync(tree, 25);
            }
        }

        return player;
    }

    private static async Task FillRelicInventoryAsync(SceneTree tree, object player, int count)
    {
        Type playerType = player.GetType();
        Type modelDbType = GameType("MegaCrit.Sts2.Core.Models.ModelDb");
        var currentRelics = (ICollection)playerType.GetProperty("Relics")!.GetValue(player)!;
        var allRelics = ((IEnumerable)modelDbType.GetProperty("AllRelics")!.GetValue(null)!).Cast<object>();
        MethodInfo addRelic = playerType.GetMethod("AddRelicInternal")!;
        foreach (object canonical in allRelics)
        {
            if (currentRelics.Count >= count) break;
            if (currentRelics.Cast<object>().Any(r => r.GetType() == canonical.GetType())) continue;
            Type rt = canonical.GetType();
            bool pickup = (bool)(rt.GetProperty("HasUponPickupEffect")?.GetValue(canonical) ?? false);
            bool pets = (bool)(rt.GetProperty("SpawnsPets")?.GetValue(canonical) ?? false) ||
                        (bool)(rt.GetProperty("AddsPet")?.GetValue(canonical) ?? false);
            const BindingFlags DeclInst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            bool altersCombat = rt.GetMethods(DeclInst).Any(m =>
                typeof(Task).IsAssignableFrom(m.ReturnType) ||
                m.Name.Contains("HandDraw", StringComparison.Ordinal) ||
                m.Name.Contains("Energy", StringComparison.Ordinal));
            if (pickup || pets || altersCombat || rt.Name.StartsWith("Fake", StringComparison.Ordinal)) continue;
            object mutable = rt.GetMethod("ToMutable")!.Invoke(canonical, null)!;
            addRelic.Invoke(player, [mutable, -1, false]);
        }
        if (currentRelics.Count != count) throw new InvalidOperationException($"Expected {count} relics, got {currentRelics.Count}.");
        await WaitFramesAsync(tree, 35);
        foreach (Node node in Descendants(tree.Root))
        {
            if (node.GetType().Name != "NRelicInventoryHolder") continue;
            foreach (CanvasItem item in Descendants(node).OfType<CanvasItem>())
            {
                if (item.Name == "Icon" && item.Modulate.A < 0.99f)
                    item.Modulate = Colors.White;
            }
        }
        await WaitFramesAsync(tree, 10);
    }

    private static async Task WaitFramesAsync(SceneTree tree, int count)
    {
        for (int i = 0; i < count; i++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            yield return child;
            foreach (Node below in Descendants(child)) yield return below;
        }
    }
}
