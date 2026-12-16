using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Simulator proof covering landscape phone layouts across Main Menu, Settings, Character Select,
/// Combat (tucked 5- and 8-card hands, a raised card, the Ascension badge beside the portrait), Map (collapsed and
/// expanded Legend + enlarged nodes), Rewards, Deck (five columns), Shop, Event, Rest Site, tutorial popups, Pause and
/// Game Over in both Safe Area and Full Screen.
/// </summary>
internal static partial class PortraitProof
{
    private static async Task RunLandscapeUxAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        var results = new List<string>();
        var failures = new List<string>();

        async Task Check(string step, bool passed, string detail)
        {
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
        }

        object menu = game.MainMenu!;
        object stack = Prop(menu, "SubmenuStack")!;
        await Check("land-main-menu", true, $"fit={SafeAreaCanvas.ScreenFit}");

        await OpenGraphicsSettingsAsync(tree, game);
        await WaitFramesAsync(tree, 30);
        await Check("land-settings", FindScreen(tree, "NSettingsScreen") != null, $"fit={SafeAreaCanvas.ScreenFit}");
        PopAll(stack);
        await WaitFramesAsync(tree, 20);

        Call(menu, "OpenSingleplayerSubmenu");
        await WaitFramesAsync(tree, 35);
        Control? spScreen = FindScreen(tree, "NSingleplayerSubmenu");
        Control? spRow = spScreen?.GetNodeOrNull<Control>("ButtonContainer");
        Control? spBack = spScreen?.GetNodeOrNull<Control>("BackButton");
        LandscapeSafeBounds spSafe = LandscapeSafeArea.Measure(tree.Root);
        List<Control> spCards = spRow?.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToList() ?? [];
        bool spClearBack = spBack == null || spCards.All(c => CanvasRectOf(c).Position.X >= CanvasRectOf(spBack).End.X - 4f);
        bool spInside = spCards.Count > 0 && spCards.All(c =>
        {
            Rect2 r = CanvasRectOf(c);
            return r.Position.X >= spSafe.Left && r.End.X <= spSafe.Right + 2f &&
                   r.Position.Y >= spSafe.Top && r.End.Y <= spSafe.Bottom + 2f;
        });
        float spScale = spRow?.Scale.X ?? 0f;
        float spMinScale = spCards.Count <= 4 ? 1.15f : 0.95f;
        await Check("land-singleplayer", spScreen != null && spScale >= spMinScale && spClearBack && spInside,
            $"cards={spCards.Count} scale={spScale:F2} clearBack={spClearBack} inside={spInside} fit={SafeAreaCanvas.ScreenFit}");
        PopAll(stack);
        await WaitFramesAsync(tree, 20);

        object charSelect = Call(stack, "GetSubmenuType", GameType(ScreensNs + "CharacterSelect.NCharacterSelectScreen"))!;
        Call(charSelect, "InitializeSingleplayer");
        Call(stack, "Push", charSelect);
        await WaitFramesAsync(tree, 45);
        Node? firstCharBtn = Descendants(tree.Root).FirstOrDefault(n =>
            n.GetType().Name == "NCharacterSelectButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
        firstCharBtn?.Call("ForceClick");
        await WaitFramesAsync(tree, 45);
        Control? charScreen = FindScreen(tree, "NCharacterSelectScreen");
        if (charScreen?.GetNodeOrNull<Control>("%AscensionPanel") is { } ascPanel)
        {
            ascPanel.GetType().GetMethod("SetMaxAscension")?.Invoke(ascPanel, [10]);
            ascPanel.GetType().GetMethod("SetAscensionLevel")?.Invoke(ascPanel, [10]);
            await WaitFramesAsync(tree, 25);
        }
        Control? unreadyBtn = charScreen?.GetNodeOrNull<Control>("UnreadyButton");
        Control? charBackBtn = charScreen?.GetNodeOrNull<Control>("BackButton");
        Control? infoPanel = charScreen?.GetNodeOrNull<Control>("InfoPanel");
        Control? ascCheck = charScreen?.GetNodeOrNull<Control>("%AscensionPanel");
        Control? charButtonsHolder = charScreen?.GetNodeOrNull<Control>("CharSelectButtons");
        Control? charRow = charButtonsHolder?.GetNodeOrNull<Control>("ButtonContainer");
        Control? charConfirmBtn = charScreen?.GetNodeOrNull<Control>("ConfirmButton");
        bool unreadyHidden = unreadyBtn == null ||
            unreadyBtn.GetType().GetProperty("IsEnabled")?.GetValue(unreadyBtn) is not true && CanvasRectOf(unreadyBtn).End.X <= 4f;
        bool ascClear = true;
        if (ascCheck != null && ascCheck.IsVisibleInTree() && charRow != null)
        {
            Rect2 ascRect = CanvasRectOf(ascCheck);
            if (ascCheck.GetNodeOrNull<Control>("Background") is { } ascBg && CanvasRectOf(ascBg) is { } bgRect && bgRect.HasArea())
                ascRect = ascRect.HasArea() ? ascRect.Merge(bgRect) : bgRect;
            Rect2 rowRect = CanvasRectOf(charRow);
            ascClear = ascRect.End.Y <= rowRect.Position.Y + 2f;
            if (infoPanel != null && infoPanel.IsVisibleInTree())
                ascClear = ascClear && CanvasRectOf(infoPanel).End.Y <= ascRect.Position.Y + 2f;
        }
        float charScale = charButtonsHolder?.Scale.X ?? 0f;
        List<Control> charBtns = charRow?.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToList() ?? [];
        float minCharBtnW = charBtns.Count > 0 ? charBtns.Min(c => CanvasRectOf(c).Size.X) : 0f;
        bool charClearCorners = charRow == null || (
            (charBackBtn == null || CanvasRectOf(charRow).Position.X >= CanvasRectOf(charBackBtn).End.X - 4f) &&
            (charConfirmBtn == null || !charConfirmBtn.IsVisibleInTree() || CanvasRectOf(charRow).End.X <= CanvasRectOf(charConfirmBtn).Position.X + 4f));
        bool charScreenOk = charScreen != null && unreadyHidden && ascClear && charClearCorners &&
            charScale >= 1.45f && minCharBtnW >= LandscapeLayoutMath.MinTarget - 2f &&
            charBackBtn != null && charBackBtn.IsVisibleInTree();
        await Check("land-char-select", charScreenOk,
            $"unreadyOffscreen={unreadyHidden} ascClear={ascClear} clearCorners={charClearCorners} scale={charScale:F2} minBtnW={minCharBtnW:F0} back={charBackBtn != null} fit={SafeAreaCanvas.ScreenFit}");
        if (charBackBtn != null)
        {
            await TapAsync(tree, CentreOf(charBackBtn));
            await WaitFramesAsync(tree, 35);
        }
        bool charBackWorked = FindScreen(tree, "NCharacterSelectScreen") == null;
        await Check("land-char-select-back", charBackWorked, $"closed={charBackWorked}");
        PopAll(stack);
        await WaitFramesAsync(tree, 20);

        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Control map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        Call(map, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        await RunConsoleCmdAsync(Sts2, "AncientConsoleCmd", player, ["NEOW"]);
        Control? ancientLayout = null;
        for (int f = 0; f < 180 && ancientLayout == null; f++)
        {
            await WaitFramesAsync(tree, 1);
            ancientLayout = FindScreen(tree, "NAncientEventLayout");
        }
        DismissFtues(tree, Sts2);
        for (int i = 0; i < 6 && ancientLayout != null &&
            ancientLayout.GetType().GetProperty("IsDialogueOnLastLine", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(ancientLayout) is not true; i++)
        {
            await TapAsync(tree, new Vector2(1040f, 540f));
            await WaitFramesAsync(tree, 20);
        }
        // Check while the 1-second slide-in is still in progress: all three options must already enter ContentContainer
        // together instead of the third option popping in after the tween finishes.
        await WaitFramesAsync(tree, 30);
        List<Control> neowOptionsEarly = OptionButtons(tree);
        Control? ancientBox = ancientLayout?.GetNodeOrNull<Control>("%ContentContainer");
        Rect2 boxRectEarly = ancientBox != null ? CanvasRectOf(ancientBox) : default;
        int visibleEarly = neowOptionsEarly.Count(o => boxRectEarly.HasArea() && CanvasRectOf(o).Position.Y < boxRectEarly.End.Y - 20f);
        float lastBottomEarly = neowOptionsEarly.Count > 0 ? CanvasRectOf(neowOptionsEarly[^1]).End.Y : 0f;

        await WaitFramesAsync(tree, 60);
        List<Control> neowOptions = OptionButtons(tree);
        LandscapeSafeBounds neowSafe = LandscapeSafeArea.Measure(tree.Root);
        Rect2 boxRectSettled = ancientBox != null ? CanvasRectOf(ancientBox) : default;
        float lastBottomSettled = neowOptions.Count > 0 ? CanvasRectOf(neowOptions[^1]).End.Y : 0f;
        bool allInBoxSettled = neowOptions.Count >= 3 && boxRectSettled.HasArea() &&
            neowOptions.All(o => CanvasRectOf(o).End.Y <= boxRectSettled.End.Y + 2f && CanvasRectOf(o).End.Y <= neowSafe.Bottom + 2f);
        bool allVisibleEarly = neowOptionsEarly.Count >= 3 && visibleEarly == neowOptionsEarly.Count;
        await Check("land-ancient-neow", allVisibleEarly && allInBoxSettled,
            $"options={neowOptions.Count} earlyVisible={visibleEarly}/{neowOptionsEarly.Count} lastBottom={lastBottomEarly:F0}->{lastBottomSettled:F0} boxBottom={boxRectSettled.End.Y:F0} safeBottom={neowSafe.Bottom:F0} fit={SafeAreaCanvas.ScreenFit}");

        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 3m);
        await WaitFramesAsync(tree, 60);

        // The hand is tucked: every card stays inside the sides, runs past the bottom edge, and shows its top (cost, title,
        // art) above the Home indicator and below the creatures' HP bars.
        bool HandTucked(out string detail)
        {
            LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
            List<Control> holders = HandHolders(tree);
            int outside = 0, untucked = 0, low = 0;
            float maxTop = 0f;
            float minTop = float.MaxValue;
            foreach (Control h in holders)
            {
                Rect2 r = CanvasRectOf(h.GetNodeOrNull<Control>("%Hitbox") ?? h.GetNodeOrNull<Control>("Hitbox") ?? h);
                minTop = Math.Min(minTop, r.Position.Y);
                maxTop = Math.Max(maxTop, r.Position.Y);
                if (r.Position.X < safe.Left - 12f || r.End.X > safe.Right + 12f) outside++;
                if (r.End.Y <= safe.CanvasHeight) untucked++;
                if (r.Position.Y > safe.Bottom - LandscapeLayoutMath.MinTarget) low++;
            }
            float maxHpBottom = 0f;
            foreach (Node n in Descendants(tree.Root))
            {
                if (n is Control c && c.IsVisibleInTree() && c.GetType().Name == "NHealthBar")
                    maxHpBottom = Math.Max(maxHpBottom, CanvasRectOf(c.GetNodeOrNull<Control>("%HpBarContainer") ?? c).End.Y);
            }
            bool hpClear = maxHpBottom <= 1f || minTop >= maxHpBottom - 4f;
            int indexShown = Descendants(tree.Root).OfType<Label>().Count(l => l.Name == "HandIndex" && l.IsVisibleInTree());
            detail = $"cards={holders.Count} outside={outside} untucked={untucked} low={low} indexShown={indexShown} top={minTop:F0}..{maxTop:F0} hpBottom={maxHpBottom:F0} safeBottom={safe.Bottom:F0} fit={SafeAreaCanvas.ScreenFit}";
            return holders.Count > 0 && outside == 0 && untucked == 0 && low == 0 && indexShown == 0 && hpClear;
        }

        // A tap raises the card whole above the Home indicator; a tap on the stage lowers it again.
        async Task<(bool Ok, string Detail)> RaiseMiddleCardAsync()
        {
            LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
            List<Control> holders = HandHolders(tree);
            Control middle = holders[holders.Count / 2];
            Control hitbox = middle.GetNodeOrNull<Control>("%Hitbox") ?? middle.GetNodeOrNull<Control>("Hitbox") ?? middle;
            Rect2 resting = CanvasRectOf(hitbox);
            await TapAsync(tree, PointOnCard(middle, 0.3f, 0.2f));
            await WaitFramesAsync(tree, 30);
            bool raised = PhoneTouchCards.RaisedHolder == middle;
            Rect2 r = CanvasRectOf(hitbox);
            bool whole = r.Position.Y >= LandscapeLayoutMath.TopBarBgBottom && r.End.Y <= safe.Bottom + 4f &&
                r.Position.X >= safe.Left && r.End.X <= safe.Right && r.Size.Y > resting.Size.Y;
            await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.88f, 0.22f));
            await WaitFramesAsync(tree, 30);
            bool lowered = PhoneTouchCards.RaisedHolder == null;
            return (raised && whole && lowered,
                $"raised={raised} whole={whole} lowered={lowered} rect=[{r.Position.X:F0},{r.Position.Y:F0} {r.Size.X:F0}x{r.Size.Y:F0}] resting=[{resting.Position.Y:F0} {resting.Size.Y:F0}h]");
        }

        // The Ascension badge sits beside the character portrait, not over the face.
        string PortraitBadge(out bool clear)
        {
            Control bar = FindScreen(tree, "NTopBar")!;
            Control face = bar.GetNode<Control>("%TopBarPortrait");
            Control badge = bar.GetNode<Control>("%AscensionIcon");
            Rect2 faceRect = CanvasRectOf(face);
            Rect2 badgeRect = CanvasRectOf(badge);
            clear = !badge.IsVisibleInTree() || !faceRect.Intersects(badgeRect);
            return $"badge={badge.IsVisibleInTree()} clear={clear} face=[{faceRect.Position.X:F0},{faceRect.Position.Y:F0} {faceRect.Size.X:F0}x{faceRect.Size.Y:F0}] badgeRect=[{badgeRect.Position.X:F0},{badgeRect.Position.Y:F0} {badgeRect.Size.X:F0}x{badgeRect.Size.Y:F0}]";
        }

        bool hand5Ok = HandTucked(out string hand5Detail);
        string badgeDetail = PortraitBadge(out bool badgeClear);
        await Check("land-combat-5", hand5Ok && badgeClear, $"{hand5Detail} {badgeDetail}");
        (bool raiseOk, string raiseDetail) = await RaiseMiddleCardAsync();
        await Check("land-combat-raise", raiseOk, raiseDetail);

        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD",
            "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD"]);
        await WaitFramesAsync(tree, 60);
        bool hand8Ok = HandTucked(out string hand8Detail);
        await Check("land-combat-8", hand8Ok, hand8Detail);

        Control topBar = FindScreen(tree, "NTopBar")!;
        await TapAsync(tree, CentreOf(topBar.GetNode<Control>("%Map")));
        await WaitFramesAsync(tree, 45);
        Control legend = map.GetNode<Control>("%MapLegend");
        Button? pill = map.GetNodeOrNull<Button>("LandscapeLegendPill");
        Control[] points = map.GetNode<Control>("TheMap/Points").GetChildren().OfType<Control>()
            .Where(p => p.GetType().Name == "NNormalMapPoint").ToArray();
        bool mapCollapsedOk = map.IsVisibleInTree() && !legend.IsVisibleInTree() && pill != null && pill.IsVisibleInTree() &&
            points.Length > 0 && points.All(p => p.Scale.X >= 1.2f);
        await Check("land-map-collapsed", mapCollapsedOk, $"collapsed={!legend.IsVisibleInTree()} pill={pill != null} nodes={points.Length}");

        if (pill != null)
        {
            await TapAsync(tree, CentreOf(pill));
            await WaitFramesAsync(tree, 30);
        }
        bool mapLegendOk = legend.IsVisibleInTree() && tree.Root.GetVisibleRect().Encloses(CanvasRectOf(legend));
        await Check("land-map-legend", mapLegendOk, $"legendVisible={legend.IsVisibleInTree()} rect={CanvasRectOf(legend)}");
        Call(map, "Close", false);
        await WaitFramesAsync(tree, 30);

        // A claimed potion must not make the rewards list jump.
        player.GetType().GetMethod("AddToMaxPotionCount")?.Invoke(player, [1]);
        object? combatRoom = Prop(Prop(player, "RunState")!, "CurrentRoom");
        if (combatRoom != null && combatRoom.GetType().Name == "CombatRoom")
            Call(combatRoom, "AddExtraReward", player, NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.PotionReward"), player));
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        Control? rewards = await WaitForRewardsAsync(tree);
        await WaitFramesAsync(tree, 60);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        Control? rewardsWin = rewards?.GetNodeOrNull<Control>("Rewards");
        Rect2 beforePotionRect = rewardsWin != null ? CanvasRectOf(rewardsWin) : default;
        Control? potionRewardBtn = rewards != null ? RewardButtons(rewards).FirstOrDefault(b => RewardKind(b) == "PotionReward") : null;
        int rowsBeforePotion = rewards != null ? RewardButtons(rewards).Count : 0;
        if (potionRewardBtn != null)
        {
            await TapAsync(tree, CentreOf(potionRewardBtn));
            await WaitFramesAsync(tree, 35);
        }
        Rect2 afterPotionRect = rewardsWin != null ? CanvasRectOf(rewardsWin) : default;
        int rowsAfterPotion = rewards != null ? RewardButtons(rewards).Count : 0;
        float rewardShiftY = MathF.Abs(afterPotionRect.Position.Y - beforePotionRect.Position.Y);
        Control? rewardsBanner = rewardsWin?.GetNodeOrNull<Control>("Background/Banner");
        float bannerTop = rewardsBanner != null ? CanvasRectOf(rewardsBanner).Position.Y : afterPotionRect.Position.Y;
        LandscapeSafeBounds rewSafe = LandscapeSafeArea.Measure(tree.Root);
        bool rewardsOk = rewards != null && rewards.IsVisibleInTree() &&
            potionRewardBtn != null && rowsAfterPotion < rowsBeforePotion &&
            rewardShiftY <= 1.5f &&
            bannerTop >= LandscapeLayoutMath.RelicBandBottom - 2f &&
            afterPotionRect.End.Y <= rewSafe.Bottom + 2f;
        await Check("land-rewards", rewardsOk,
            $"rows={rowsBeforePotion}->{rowsAfterPotion} shiftY={rewardShiftY:F1} y={beforePotionRect.Position.Y:F0}->{afterPotionRect.Position.Y:F0} bannerTop={bannerTop:F0} bottom={afterPotionRect.End.Y:F0} safeBottom={rewSafe.Bottom:F0}");

        Control? cardRewardBtn = rewards != null ? RewardButtons(rewards).FirstOrDefault(b => RewardKind(b) == "CardReward") : null;
        if (cardRewardBtn != null)
        {
            await TapAsync(tree, CentreOf(cardRewardBtn));
            await WaitFramesAsync(tree, 15);
            Control? cardScreen = FindScreen(tree, "NCardRewardSelectionScreen");
            Control? cardRow = cardScreen?.GetNodeOrNull<Control>("UI/CardRow");
            float cardRowYEarly = cardRow?.GlobalPosition.Y ?? 0f;
            await WaitFramesAsync(tree, 45);
            float cardRowYSettled = cardRow?.GlobalPosition.Y ?? 0f;
            float cardShiftY = MathF.Abs(cardRowYSettled - cardRowYEarly);
            Control? skip = cardScreen == null ? null : Descendants(cardScreen).OfType<Control>()
                .FirstOrDefault(c => c.GetType().Name == "NCardRewardAlternativeButton" && c.Name != PhoneChooseButton.Name);
            if (skip != null)
            {
                await TapAsync(tree, CentreOf(skip));
                await WaitFramesAsync(tree, 45);
            }
            float returnY = rewardsWin != null ? CanvasRectOf(rewardsWin).Position.Y : 0f;
            float returnShiftY = MathF.Abs(returnY - beforePotionRect.Position.Y);
            await Check("land-rewards-card-return",
                cardScreen != null && cardShiftY <= 1.5f && returnShiftY <= 1.5f,
                $"cardShiftY={cardShiftY:F1} returnShiftY={returnShiftY:F1} y={beforePotionRect.Position.Y:F0}->{returnY:F0}");
        }

        await TapAsync(tree, CentreOf(topBar.GetNode<Control>("%Deck")));
        await WaitFramesAsync(tree, 45);
        Control? deckScreen = FindScreen(tree, "NDeckViewScreen");
        Control? deckGrid = deckScreen == null ? null : Descendants(deckScreen).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NCardGrid");
        int deckColumns = deckGrid?.GetType().GetProperty("Columns", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(deckGrid) is int cols ? cols : -1;
        await Check("land-deck", deckScreen != null && deckScreen.IsVisibleInTree() && deckColumns == LandscapeLayoutMath.CardGridColumns,
            $"deck={deckScreen != null} columns={deckColumns} scale={deckGrid?.Scale.X:F2}");
        if (deckScreen != null)
        {
            Control back = Descendants(deckScreen).OfType<Control>().First(c => c.GetType().Name == "NBackButton" && c.IsVisibleInTree());
            await TapAsync(tree, CentreOf(back));
            await WaitFramesAsync(tree, 30);
        }
        Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
        await WaitFramesAsync(tree, 20);

        player.GetType().GetProperty("Gold")!.SetValue(player, 999);
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        object merchant = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom"), "Instance")!;
        Call(merchant, "OpenInventory");
        await WaitFramesAsync(tree, 80);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 25);
        await Check("land-shop", ShopSlots(tree).Count > 0, $"slots={ShopSlots(tree).Count} fit={SafeAreaCanvas.ScreenFit}");
        Control shopInv = (Control)Prop(merchant, "Inventory")!;
        await TapAsync(tree, CentreOf(shopInv.GetNode<Control>("%BackButton")));
        await WaitFramesAsync(tree, 45);

        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Event"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);
        await Check("land-event", FindScreen(tree, "NEventLayout") != null || FindScreen(tree, "NAncientEventLayout") != null, $"fit={SafeAreaCanvas.ScreenFit}");

        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["RestSite"]);
        await WaitFramesAsync(tree, 120);
        if (FindScreen(tree, "NRestSiteRoom") is { } restRoom)
            ShowFtue("NRestSiteFtue", Field(restRoom, "_choicesContainer"));
        await WaitFramesAsync(tree, 40);
        (bool restFtueOk, string restFtueDetail) = FtueFit(tree);
        await Check("land-ftue", restFtueOk, restFtueDetail);
        await TapFtueConfirmAsync(tree);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);
        await Check("land-rest", FindScreen(tree, "NRestSiteRoom") != null, $"fit={SafeAreaCanvas.ScreenFit}");

        object runState = Prop(player, "RunState")!;
        object submenus = Prop(Prop(StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.NRun"), "Instance")!, "GlobalUi")!, "SubmenuStack")!;
        Type capstoneType = GameType(ScreensNs + "CapstoneSubmenuType");
        object pause = Call(submenus, "ShowScreen", Enum.Parse(capstoneType, "PauseMenu"))!;
        Call(pause, "Initialize", runState);
        await WaitFramesAsync(tree, 35);
        await Check("land-pause", FindScreen(tree, "NPauseMenu") != null, $"fit={SafeAreaCanvas.ScreenFit}");
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 25);

        await OpenInRunGraphicsAsync(tree);
        await StepPaginatorAsync(tree, "PhoneScreenFit", 1, expectPortrait: null);
        await WaitFramesAsync(tree, 35);
        await Check("land-fs-settings", SafeAreaCanvas.ScreenFit == ScreenFit.FullScreen, $"fit={SafeAreaCanvas.ScreenFit}");
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 25);

        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await WaitFramesAsync(tree, 60);
        bool fsHandOk = HandTucked(out string fsHandDetail);
        string fsBadgeDetail = PortraitBadge(out bool fsBadgeClear);
        await Check("land-fs-combat", SafeAreaCanvas.ScreenFit == ScreenFit.FullScreen && fsHandOk && fsBadgeClear, $"{fsHandDetail} {fsBadgeDetail}");

        await TapAsync(tree, CentreOf(topBar.GetNode<Control>("%Map")));
        await WaitFramesAsync(tree, 45);
        Button? fsPill = map.GetNodeOrNull<Button>("LandscapeLegendPill");
        await Check("land-fs-map", map.IsVisibleInTree() && fsPill != null && fsPill.IsVisibleInTree(), $"fit={SafeAreaCanvas.ScreenFit}");
        Call(map, "Close", false);
        await WaitFramesAsync(tree, 25);

        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        merchant = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom"), "Instance")!;
        ShowFtue("NMerchantFtue", merchant);
        await WaitFramesAsync(tree, 40);
        (bool shopFtueOk, string shopFtueDetail) = FtueFit(tree);
        await Check("land-fs-ftue", shopFtueOk, shopFtueDetail);
        await TapFtueConfirmAsync(tree);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        Call(merchant, "OpenInventory");
        await WaitFramesAsync(tree, 80);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 25);
        await Check("land-fs-shop", SafeAreaCanvas.ScreenFit == ScreenFit.FullScreen && ShopSlots(tree).Count > 0, $"fit={SafeAreaCanvas.ScreenFit}");
        Control fsShopInv = (Control)Prop(merchant, "Inventory")!;
        await TapAsync(tree, CentreOf(fsShopInv.GetNode<Control>("%BackButton")));
        await WaitFramesAsync(tree, 45);

        // Full Screen in-run popups: NVerticalPopup and NInspectCardScreen View Upgrades tickbox.
        LandscapeSafeBounds fsBounds = LandscapeSafeArea.Measure(tree.Root);
        object modalContainer = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer"), "Instance")!;
        object abandonPopup = CallWith(null, GameType("MegaCrit.Sts2.Core.Nodes.CommonUi.NAbandonRunConfirmPopup"), "Create", [null])!;
        Call(modalContainer, "Add", abandonPopup);
        await WaitFramesAsync(tree, 30);
        Control? vPopup = FindScreen(tree, "NVerticalPopup");
        Rect2 vRect = vPopup != null ? CanvasRectOf(vPopup) : default;
        bool vInside = vRect.HasArea() && vRect.Position.X >= fsBounds.Left && vRect.End.X <= fsBounds.Right &&
            vRect.Position.Y >= fsBounds.Top && vRect.End.Y <= fsBounds.Bottom;
        Control? yesBtn = vPopup?.GetNodeOrNull<Control>("%YesButton");
        Rect2 yesRect = yesBtn != null ? CanvasRectOf(yesBtn) : default;
        if (yesBtn != null && PhoneHitArea.Of(yesBtn) is { } yesPad) yesRect = yesRect.Merge(CanvasRectOf(yesPad));
        bool vBtnOk = yesRect.Size.Y >= 126f;
        await Check("land-fs-popup", vPopup != null && vInside && vBtnOk,
            $"inside={vInside} yesH={yesRect.Size.Y:F0} rect={vRect}");
        Call(modalContainer, "Clear");
        await WaitFramesAsync(tree, 20);

        object inspectScreen = Call(game, "GetInspectCardScreen")!;
        var deckList = (System.Collections.IList)Activator.CreateInstance(
            typeof(List<>).MakeGenericType(GameType("MegaCrit.Sts2.Core.Models.CardModel")))!;
        foreach (object card in (System.Collections.IEnumerable)Prop(Prop(player, "Deck")!, "Cards")!)
            deckList.Add(card);
        Call(inspectScreen, "Open", deckList, 0, false);
        await WaitFramesAsync(tree, 30);
        Control? inspectCtrl = inspectScreen as Control;
        Control? tickbox = inspectCtrl?.GetNodeOrNull<Control>("%Upgrade");
        Rect2 tickRect = tickbox != null ? CanvasRectOf(tickbox) : default;
        if (tickbox != null && PhoneHitArea.Of(tickbox) is { } tickPad) tickRect = tickRect.Merge(CanvasRectOf(tickPad));
        bool tickOk = tickRect.HasArea() && tickRect.Size.Y >= 126f &&
            tickRect.Position.X >= fsBounds.Left && tickRect.End.X <= fsBounds.Right && tickRect.End.Y <= fsBounds.Bottom;
        await Check("land-fs-inspect", tickbox != null && tickOk, $"tickH={tickRect.Size.Y:F0} rect={tickRect}");
        TryCall(inspectScreen, "Close");
        await WaitFramesAsync(tree, 20);

        // Full Screen Game Over: the death quote and Continue, then the run summary and Main Menu.
        await RunConsoleCmdAsync(Sts2, "DieConsoleCmd", player, []);
        await WaitFramesAsync(tree, 240);
        (bool deathOk, string deathDetail) = GameOverFit(tree, summary: false);
        await Check("land-fs-game-over", deathOk, deathDetail);
        await ClickGameOverContinueAsync(tree);
        await WaitFramesAsync(tree, 240);
        ShowGameOverButtons(tree);
        await WaitFramesAsync(tree, 60);
        (bool summaryOk, string summaryDetail) = GameOverFit(tree, summary: true);
        await Check("land-fs-game-over-summary", summaryOk, summaryDetail);

        // Set Screen Fit back to Safe Area, so later proofs start from the default.
        await (Task)typeof(NGame).GetMethod("ReturnToMainMenu")!.Invoke(game, null)!;
        await WaitFramesAsync(tree, 60);
        await OpenGraphicsSettingsAsync(tree, game);
        await StepPaginatorAsync(tree, "PhoneScreenFit", 0, expectPortrait: null);
        PopAll(Prop(game.MainMenu!, "SubmenuStack")!);
        await WaitFramesAsync(tree, 20);

        GD.Print("Landscape UX results: " + string.Join("; ", results));
        if (failures.Count > 0)
            throw new InvalidOperationException("Landscape UX proof failed: " + string.Join(", ", failures));
    }

    private static bool IsProofFtueRoot(Type type)
    {
        for (Type? t = type; t != null; t = t.BaseType)
            if (t.Name == "NFtue") return true;
        return false;
    }

    private static bool InsideSafe(Rect2 r, LandscapeSafeBounds safe) =>
        r.HasArea() && r.Position.X >= safe.Left - 2f && r.End.X <= safe.Right + 2f && r.Position.Y >= safe.Top - 2f && r.End.Y <= safe.Bottom + 2f;

    private static Rect2 TouchRectOf(Control c) =>
        PhoneHitArea.Of(c) is { } pad ? CanvasRectOf(c).Merge(CanvasRectOf(pad)) : CanvasRectOf(c);

    /// <summary>The smallest visible text under a control, in canvas units as drawn.</summary>
    private static float MinTextUnits(Control root) =>
        Descendants(root).OfType<Control>()
            .Where(c => c is Label or RichTextLabel && c.IsVisibleInTree() && TextOf(c).Trim().Length > 0)
            .Select(c => (c is Label ? c.GetThemeFontSize("font_size") : c.GetThemeFontSize("normal_font_size")) *
                         Math.Abs(c.GetGlobalTransformWithCanvas().Scale.Y))
            .DefaultIfEmpty(0f).Min();

    private static string TextOf(Control c) => c switch { Label l => l.Text, RichTextLabel r => r.GetParsedText(), _ => "" };

    /// <summary>Opens a tutorial popup as its room does the first time, whether or not this profile has seen it.</summary>
    private static void ShowFtue(string typeName, object? anchor)
    {
        object? ftue = CallWith(null, GameType("MegaCrit.Sts2.Core.Nodes.Ftue." + typeName), "Create", [anchor]);
        if (ftue != null)
            Call(StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer"), "Instance")!, "Add", ftue);
    }

    /// <summary>Closes the tutorial on screen with a tap on its "Got it!" button, as a player does.</summary>
    private static async Task TapFtueConfirmAsync(SceneTree tree)
    {
        Control? confirm = Descendants(tree.Root).OfType<Control>()
            .FirstOrDefault(c => c.GetType().Name == "NFtueConfirmButton" && c.IsVisibleInTree());
        if (confirm == null) return;
        await TapAsync(tree, CentreOf(confirm));
        await WaitFramesAsync(tree, 30);
    }

    /// <summary>
    /// Every tutorial popup on screen lies inside the safe bounds, with its buttons 44 pt to a finger and its text 11 pt.
    /// A popup covering the whole screen is the dimmer behind the others.
    /// </summary>
    private static (bool Passed, string Detail) FtueFit(SceneTree tree)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        var parts = new List<string>();
        bool passed = true;
        foreach (Control ftue in Descendants(tree.Root).OfType<Control>()
                     .Where(c => c.GetType().Namespace == "MegaCrit.Sts2.Core.Nodes.Ftue" && IsProofFtueRoot(c.GetType()) && c.IsVisibleInTree()).ToList())
        {
            foreach (Control popup in ftue.GetChildren().OfType<Control>().Where(p => p.IsVisibleInTree() && p.Name != "Arrow"))
            {
                Rect2 r = CanvasRectOf(popup);
                if (r.Size.X >= safe.CanvasWidth * 0.95f && r.Size.Y >= safe.CanvasHeight * 0.95f) continue;
                if (MinTextUnits(popup) <= 0f) continue;
                List<Rect2> buttons = Descendants(popup).OfType<Control>()
                    .Where(c => c.IsVisibleInTree() && c.MouseFilter != Control.MouseFilterEnum.Ignore && c.GetType().Name.EndsWith("Button"))
                    .Select(TouchRectOf).ToList();
                float minButton = buttons.Count == 0 ? 0f : buttons.Min(b => Math.Min(b.Size.X, b.Size.Y));
                float minText = MinTextUnits(popup);
                bool ok = InsideSafe(r, safe) && (buttons.Count == 0 || minButton >= LandscapeLayoutMath.MinTarget - 1f) &&
                          minText >= LandscapeLayoutMath.MinReadableFontUnits - 0.5f;
                passed &= ok;
                parts.Add($"{ftue.GetType().Name}/{popup.Name} ok={ok} rect=({r.Position.X:F0},{r.Position.Y:F0} {r.Size.X:F0}x{r.Size.Y:F0}) button={minButton:F0} text={minText:F1}");
            }
        }
        if (parts.Count == 0) return (false, "no tutorial popup");
        return (passed, $"safe=({safe.Left:F0},{safe.Top:F0})-({safe.Right:F0},{safe.Bottom:F0}) " + string.Join(" ", parts));
    }

    /// <summary>
    /// The game over screen inside the safe bounds: first the death quote and Continue, then the run summary grown above a
    /// Main Menu button 44 pt to a finger.
    /// </summary>
    private static (bool Passed, string Detail) GameOverFit(SceneTree tree, bool summary)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        if (FindScreen(tree, "NGameOverScreen") is not { } screen) return (false, "no game over screen");
        string bounds = $"safe=({safe.Left:F0},{safe.Top:F0})-({safe.Right:F0},{safe.Bottom:F0})";
        if (!summary)
        {
            Control? quote = screen.FindChild("DeathQuoteLabel", recursive: true, owned: false) as Control;
            Rect2 quoteRect = quote is RichTextLabel rich && rich.IsVisibleInTree()
                ? new Rect2(CanvasRectOf(rich).Position, new Vector2(CanvasRectOf(rich).Size.X, rich.GetContentHeight() * Math.Abs(rich.GetGlobalTransformWithCanvas().Scale.Y)))
                : default;
            float quoteText = quote != null ? MinTextUnits((Control)quote.GetParent()) : 0f;
            Control? next = Descendants(screen).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NGameOverContinueButton" && c.IsVisibleInTree());
            Rect2 nextRect = next != null ? TouchRectOf(next) : default;
            bool ok = InsideSafe(quoteRect, safe) && quoteText >= LandscapeLayoutMath.MinReadableFontUnits - 0.5f &&
                      InsideSafe(nextRect, safe) && Math.Min(nextRect.Size.X, nextRect.Size.Y) >= LandscapeLayoutMath.MinTarget - 1f;
            return (ok, $"{bounds} quote=({quoteRect.Position.X:F0},{quoteRect.Position.Y:F0} {quoteRect.Size.X:F0}x{quoteRect.Size.Y:F0}) quoteText={quoteText:F1} continue=({nextRect.Position.X:F0},{nextRect.Position.Y:F0} {nextRect.Size.X:F0}x{nextRect.Size.Y:F0})");
        }
        Control? content = screen.GetNodeOrNull<Control>("%RunSummaryContainer")?.GetNodeOrNull<Control>("Container");
        Rect2 contentRect = content != null ? CanvasRectOf(content) : default;
        float summaryText = content != null ? MinTextUnits(content) : 0f;
        Control? mainMenu = screen.GetNodeOrNull<Control>("%MainMenuButton");
        Rect2 menuRect = mainMenu != null && mainMenu.IsVisibleInTree() ? TouchRectOf(mainMenu) : default;
        // The summary reads at 11 pt, or fills the band down to the buttons when that band is too short for it.
        float menuTop = mainMenu != null ? CanvasRectOf(mainMenu).Position.Y : 0f;
        bool grown = summaryText >= LandscapeLayoutMath.MinReadableFontUnits - 0.5f || contentRect.End.Y >= menuTop - 20f;
        bool fits = InsideSafe(contentRect, safe) && InsideSafe(menuRect, safe) && contentRect.End.Y <= menuTop + 2f &&
                    Math.Min(menuRect.Size.X, menuRect.Size.Y) >= LandscapeLayoutMath.MinTarget - 1f && grown;
        return (fits, $"{bounds} summary=({contentRect.Position.X:F0},{contentRect.Position.Y:F0} {contentRect.Size.X:F0}x{contentRect.Size.Y:F0}) summaryText={summaryText:F1} mainMenu=({menuRect.Position.X:F0},{menuRect.Position.Y:F0} {menuRect.Size.X:F0}x{menuRect.Size.Y:F0})");
    }
}
