using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// The portrait audit: <c>audit-menus</c> opens every main menu side screen and <c>audit-run</c> every in-run screen
/// that has no proof step elsewhere, one step each. Every step logs <see cref="PortraitAudit.Describe"/> (what reaches past the
/// canvas) and waits for the host's screenshot. A step that cannot open its screen logs why and the suite carries on.
/// </summary>
internal static partial class PortraitProof
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
    private const string ScreensNs = "MegaCrit.Sts2.Core.Nodes.Screens.";

    private static Assembly Sts2 => typeof(NGame).Assembly;

    private static async Task RunMenuAuditAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object menu = game.MainMenu!;
        object stack = Prop(menu, "SubmenuStack")!;

        await AuditStepAsync(tree, "main-menu", null);

        foreach (string tab in new[] { "General", "Graphics", "Sound", "Input" })
        {
            await AuditStepAsync(tree, "settings-" + tab.ToLowerInvariant(), async () =>
            {
                Call(menu, "OpenSettingsMenu");
                await WaitFramesAsync(tree, 20);
                Node? tabNode = Descendants(tree.Root).FirstOrDefault(n =>
                    n.Name == tab && n.GetParent()?.Name == "SettingsTabManager" && (n as CanvasItem)?.IsVisibleInTree() == true);
                tabNode?.Call("ForceClick");
            });
            PopAll(stack);
        }

        await AuditStepAsync(tree, "singleplayer", () => { Call(menu, "OpenSingleplayerSubmenu"); return Task.CompletedTask; });
        PopAll(stack);

        foreach (string screen in new[] { "CharacterSelect.NCharacterSelectScreen", "CustomRun.NCustomRunScreen", "DailyRun.NDailyRunScreen", "Blitz.NBlitzScreen", "Dread.NDreadScreen" })
        {
            if (screen is "Blitz.NBlitzScreen" or "Dread.NDreadScreen" && Sts2.GetType(ScreensNs + screen) == null) continue;
            string step = screen[(screen.IndexOf(".N", StringComparison.Ordinal) + 2)..].Replace("Screen", "").ToLowerInvariant();
            await AuditStepAsync(tree, step, () =>
            {
                object submenu = Call(stack, "GetSubmenuType", GameType(ScreensNs + screen))!;
                Call(submenu, "InitializeSingleplayer");
                Call(stack, "Push", submenu);
                return Task.CompletedTask;
            });
            if (step == "characterselect")
            {
                await AuditStepAsync(tree, "characterselect-picked", async () =>
                {
                    Node? button = Descendants(tree.Root).FirstOrDefault(n =>
                        n.GetType().Name == "NCharacterSelectButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
                    button?.Call("ForceClick");
                    await WaitFramesAsync(tree, 40);
                });
            }
            PopAll(stack);
        }

        await AuditStepAsync(tree, "multiplayer", async () =>
        {
            Call(menu, "OpenMultiplayerSubmenu");
            await WaitFramesAsync(tree, 40);
            var multiplayer = FindScreen(tree, "NMultiplayerSubmenu") ?? throw new InvalidOperationException("No multiplayer menu.");
            var descriptions = Descendants(multiplayer).OfType<RichTextLabel>()
                .Where(label => label.IsVisibleInTree() && label.Name == "Description").ToList();
            if (descriptions.Count < 2 || !descriptions.All(ReadableTextFits))
                throw new InvalidOperationException("Multiplayer descriptions are missing, small or clipped.");
        });
        await AuditStepAsync(tree, "multiplayer-host", () => { PushType(stack, "MainMenu.NMultiplayerHostSubmenu"); return Task.CompletedTask; });
        PopAll(stack);
        await AuditStepAsync(tree, "join-friend", () =>
        {
            Call(menu, "OpenMultiplayerSubmenu");
            PushType(stack, "MainMenu.NJoinFriendScreen");
            return Task.CompletedTask;
        });
        PopAll(stack);

        await AuditArchiveScreensAsync(tree, menu, stack, "");
        await AuditStepAsync(tree, "modding", () => { PushType(stack, "ModdingScreen.NModdingScreen"); return Task.CompletedTask; });
        PopAll(stack);

        await AuditStepAsync(tree, "credits", () =>
        {
            object? credits = CallStatic(GameType(ScreensNs + "Credits.NCreditsScreen"), "Create");
            if (credits == null) throw new InvalidOperationException("credits Create returned null");
            CallWith(ModalContainer(), null, "Add", [credits, false]);
            return Task.CompletedTask;
        });
        Call(ModalContainer(), "Clear");
        await WaitFramesAsync(tree, 20);


        await AuditStepAsync(tree, "feedback", () => { Call(Call(game, "GetOrCreateFeedbackScreen")!, "Open"); return Task.CompletedTask; });
        TryCall(Call(game, "GetOrCreateFeedbackScreen"), "Close");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "abandon-popup-menu", () =>
        {
            object popup = CallStatic(GameType("MegaCrit.Sts2.Core.Nodes.CommonUi.NAbandonRunConfirmPopup"), "Create", menu)!;
            Call(ModalContainer(), "Add", popup);
            return Task.CompletedTask;
        });
        Call(ModalContainer(), "Clear");
        await WaitFramesAsync(tree, 20);
    }

    private static async Task RunInRunAuditAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Type mapType = GameType(ScreensNs + "Map.NMapScreen");
        Call(StaticProp(mapType, "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "ancient", async () =>
        {
            await RunConsoleCmdAsync(Sts2, "AncientConsoleCmd", player, ["NEOW"]);
            await WaitFramesAsync(tree, 150);
        });

        object runState = Prop(player, "RunState")!;
        object submenus = Prop(Prop(StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.NRun"), "Instance")!, "GlobalUi")!, "SubmenuStack")!;
        Type capstoneType = GameType(ScreensNs + "CapstoneSubmenuType");

        await AuditStepAsync(tree, "pause-menu", () =>
        {
            object pause = Call(submenus, "ShowScreen", Enum.Parse(capstoneType, "PauseMenu"))!;
            Call(pause, "Initialize", runState);
            return Task.CompletedTask;
        });
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 20);
        foreach (string kind in new[] { "Settings", "Compendium" })
        {
            await AuditStepAsync(tree, "run-" + kind.ToLowerInvariant(), async () =>
            {
                Call(submenus, "ShowScreen", Enum.Parse(capstoneType, kind));
                if (kind != "Compendium") return;
                await WaitFramesAsync(tree, 50);
                if (FindScreen(tree, "NCompendiumSubmenu") is not { } screen || !CompendiumTextClear(screen))
                    throw new InvalidOperationException("Missing Compendium categories in the pause menu.");
            });
            CloseCapstone(Sts2);
            await WaitFramesAsync(tree, 20);
        }
        await AuditStepAsync(tree, "abandon-popup-run", () =>
        {
            object popup = CallWith(null, GameType("MegaCrit.Sts2.Core.Nodes.CommonUi.NAbandonRunConfirmPopup"), "Create", [null])!;
            Call(ModalContainer(), "Add", popup);
            return Task.CompletedTask;
        });
        Call(ModalContainer(), "Clear");
        await WaitFramesAsync(tree, 20);

        // Card selections open inside a room, as in play; at the run's start the map would cover them.
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["RestSite"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        // A deck big enough that grids scroll and previews hold several cards.
        string[] deckFill = ["ANGER", "ARMAMENTS", "BLOODLETTING", "BURNING_PACT", "BODY_SLAM", "CORRUPTION", "BARRICADE", "BLUDGEON", "BASH", "CLOTHESLINE"];
        for (int i = 0; DeckCount(player) < 24; i++)
            await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, [deckFill[i % deckFill.Length], "Deck"]);
        IList deck = DeckCards(player);
        Type prefsType = GameType("MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs", "CardSelectorPrefs");
        object Prefs(string prompt, int count) => Activator.CreateInstance(prefsType, StaticProp(prefsType, prompt), count)!;
        object Prefs2(string prompt, int min, int max) => Activator.CreateInstance(prefsType, StaticProp(prefsType, prompt), min, max)!;
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        string cs = ScreensNs + "CardSelection.";

        object? remove = null;
        await AuditStepAsync(tree, "select-remove", () =>
        {
            remove = CallStatic(GameType(cs + "NDeckCardSelectScreen"), "Create", deck, Prefs("RemoveSelectionPrompt", 1));
            Call(overlays, "Push", remove!);
            return Task.CompletedTask;
        });
        await AuditStepAsync(tree, "select-remove-preview", async () => { Call(remove!, "OnCardClicked", deck[0]!); await WaitFramesAsync(tree, 40); });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);
        object? removeThree = null;
        await AuditStepAsync(tree, "select-remove3-preview", async () =>
        {
            removeThree = CallStatic(GameType(cs + "NDeckCardSelectScreen"), "Create", deck, Prefs("RemoveSelectionPrompt", 3));
            Call(overlays, "Push", removeThree!);
            await WaitFramesAsync(tree, 30);
            for (int i = 0; i < 3; i++) Call(removeThree!, "OnCardClicked", deck[i]!);
            await WaitFramesAsync(tree, 40);
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        object? upgrade = null;
        await AuditStepAsync(tree, "select-upgrade-preview", async () =>
        {
            upgrade = CallStatic(GameType(cs + "NDeckUpgradeSelectScreen"), "ShowScreen", deck, Prefs("UpgradeSelectionPrompt", 1), runState);
            await WaitFramesAsync(tree, 30);
            Call(upgrade!, "OnCardClicked", deck[1]!);
            await WaitFramesAsync(tree, 40);
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);
        await AuditStepAsync(tree, "select-upgrade2-preview", async () =>
        {
            upgrade = CallStatic(GameType(cs + "NDeckUpgradeSelectScreen"), "ShowScreen", deck, Prefs("UpgradeSelectionPrompt", 2), runState);
            await WaitFramesAsync(tree, 30);
            Call(upgrade!, "OnCardClicked", deck[1]!);
            Call(upgrade!, "OnCardClicked", deck[2]!);
            await WaitFramesAsync(tree, 40);
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "select-transform-preview", async () =>
        {
            Type transformation = GameType("MegaCrit.Sts2.Core.Entities.Cards.CardTransformation", "CardTransformation");
            Type cardModel = GameType("MegaCrit.Sts2.Core.Models.CardModel");
            Delegate toTransform = MakeFunc(cardModel, transformation, card => Activator.CreateInstance(transformation, card)!);
            object screen = CallStatic(GameType(cs + "NDeckTransformSelectScreen"), "ShowScreen", deck, toTransform, Prefs("TransformSelectionPrompt", 1))!;
            await WaitFramesAsync(tree, 30);
            Call(screen, "OnCardClicked", deck[3]!);
            await WaitFramesAsync(tree, 40);
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "select-enchant-preview", async () =>
        {
            object enchantment = ModelDbList("DebugEnchantments").FirstOrDefault()
                ?? throw new InvalidOperationException("no enchantment models");
            object screen = CallStatic(GameType(cs + "NDeckEnchantSelectScreen"), "ShowScreen", deck, enchantment, 1, Prefs("EnchantSelectionPrompt", 1))!;
            await WaitFramesAsync(tree, 30);
            Call(screen, "OnCardClicked", deck[0]!);
            await WaitFramesAsync(tree, 40);
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "select-simple", () =>
        {
            object screen = CallStatic(GameType(cs + "NSimpleCardSelectScreen"), "Create", TypedList("MegaCrit.Sts2.Core.Models.CardModel", deck.Cast<object>().Take(12)), Prefs2("ExhaustSelectionPrompt", 0, 2))!;
            Call(overlays, "Push", screen);
            return Task.CompletedTask;
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "choose-a-card", () =>
        {
            CallStatic(GameType(cs + "NChooseACardSelectionScreen"), "ShowScreen", TypedList("MegaCrit.Sts2.Core.Models.CardModel", deck.Cast<object>().Skip(4).Take(3)), true);
            return Task.CompletedTask;
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "choose-a-bundle", () =>
        {
            Type cardModel = GameType("MegaCrit.Sts2.Core.Models.CardModel");
            Type inner = typeof(IReadOnlyList<>).MakeGenericType(cardModel);
            IList bundles = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(inner))!;
            for (int b = 0; b < 3; b++) bundles.Add(TypedList(cardModel.FullName!, deck.Cast<object>().Skip(b * 3).Take(3)));
            CallStatic(GameType(cs + "NChooseABundleSelectionScreen"), "ShowScreen", bundles);
            return Task.CompletedTask;
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "choose-a-relic", () =>
        {
            CallStatic(GameType(ScreensNs + "NChooseARelicSelection"), "ShowScreen",
                TypedList("MegaCrit.Sts2.Core.Models.RelicModel", ModelDbList("AllRelics").Skip(10).Take(3).Select(r => Call(r, "ToMutable")!)));
            return Task.CompletedTask;
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "inspect-card", () =>
        {
            IList cards = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(GameType("MegaCrit.Sts2.Core.Models.CardModel")))!;
            foreach (object card in deck) cards.Add(card);
            Call(Call(game, "GetInspectCardScreen")!, "Open", cards, 2, false);
            return Task.CompletedTask;
        });
        TryCall(Call(game, "GetInspectCardScreen"), "Close");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "inspect-relic", () =>
        {
            object relics = Prop(player, "Relics")!;
            object first = ((IEnumerable)relics).Cast<object>().First();
            Call(Call(game, "GetInspectRelicScreen")!, "Open", relics, first);
            return Task.CompletedTask;
        });
        TryCall(Call(game, "GetInspectRelicScreen"), "Close");
        await WaitFramesAsync(tree, 20);

        // Combat: the draw, discard and exhaust piles, and a pick from a combat pile.
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await AuditStepAsync(tree, "combat", null);
        // Hover tips: the rightmost hand card, an enemy and the first relic, each under a pointer as a long press would be.
        foreach ((string step, string typeName, bool last) in new[] { ("hover-hand-card", "NHandCardHolder", true), ("hover-enemy", "NCreature", true), ("hover-relic", "NRelicInventoryHolder", false) })
        {
            await AuditStepAsync(tree, step, async () =>
            {
                var nodes = Descendants(tree.Root).OfType<Control>().Where(n => n.GetType().Name == typeName && n.IsVisibleInTree()).ToList();
                if (nodes.Count == 0) throw new InvalidOperationException("nothing to hover: " + typeName);
                Control target = last ? nodes.OrderBy(n => n.GetGlobalRect().GetCenter().X).Last() : nodes[0];
                Vector2 at = tree.Root.GetFinalTransform() * target.GetGlobalRect().GetCenter();
                SendMouseMotion(at, Vector2.Zero, leftMask: false);
                await WaitFramesAsync(tree, 40);
            });
        }
        SendMouseMotion(tree.Root.GetFinalTransform() * new Vector2(540f, 900f), Vector2.Zero, leftMask: false);
        await WaitFramesAsync(tree, 20);
        Type pileTypeEnum = GameType("MegaCrit.Sts2.Core.Entities.Cards.PileType");
        Type pileExt = GameType("MegaCrit.Sts2.Core.Entities.Cards.PileTypeExtensions", "PileTypeExtensions");
        object Pile(string kind) => CallWith(null, pileExt, "GetPile", [Enum.Parse(pileTypeEnum, kind), player])!;
        await ExhaustCardsForProofAsync(Sts2, player, 2);
        foreach (string kind in new[] { "Draw", "Discard", "Exhaust" })
        {
            await AuditStepAsync(tree, "pile-" + kind.ToLowerInvariant(), () =>
            {
                CallStatic(GameType(ScreensNs + "NCardPileScreen"), "ShowScreen", Pile(kind), Array.Empty<string>());
                return Task.CompletedTask;
            });
            CloseCapstone(Sts2);
            await WaitFramesAsync(tree, 20);
        }
        var hand = FindScreen(tree, "NPlayerHand") ?? throw new InvalidOperationException("No hand.");
        var confirm = hand.GetNode<Control>("%SelectModeConfirmButton");
        var handTask = (Task)Call(hand, "SelectCards", Prefs2("DiscardSelectionPrompt", 1, 2), null, null)!;
        await AuditStepAsync(tree, "select-from-hand", async () =>
        {
            await WaitFramesAsync(tree, 30);
            if (Prop(hand, "CurrentMode")?.ToString() != "SimpleSelect" || handTask.IsCompleted)
                throw new InvalidOperationException($"Expected a hand selection, got {Prop(hand, "CurrentMode")}.");
        });
        Control rightmost = HandHolders(tree).MaxBy(h => CentreOf(h).X)!;
        object selected = Prop(rightmost, "CardModel")!;
        await AuditStepAsync(tree, "select-from-hand-picked", async () =>
        {
            await TapAsync(tree, PointOnCard(rightmost, 0.8f, 0.8f));
            await WaitFramesAsync(tree, 30);
            if (handTask.IsCompleted || !confirm.IsVisibleInTree() || Prop(confirm, "IsEnabled") is not true)
                throw new InvalidOperationException("The selected card is not awaiting confirmation.");
        });
        await TapAsync(tree, CentreOf(confirm));
        await WaitFramesAsync(tree, 45);
        if (!handTask.IsCompletedSuccessfully || Prop(handTask, "Result") is not IEnumerable cardsPicked ||
            !cardsPicked.Cast<object>().SequenceEqual(new[] { selected }))
            throw new InvalidOperationException("Confirm did not return the tapped card.");
        await AuditStepAsync(tree, "select-combat-pile", () =>
        {
            object screen = CallWith(null, GameType(cs + "NCombatPileCardSelectScreen"), "Create", [Pile("Draw"), Prefs("DiscardSelectionPrompt", 1), null])!;
            Call(overlays, "Push", screen);
            return Task.CompletedTask;
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        await WaitFramesAsync(tree, 120);
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);

        await AuditStepAsync(tree, "event-fake-merchant", async () =>
        {
            await RunConsoleCmdAsync(Sts2, "EventConsoleCmd", player, ["FAKE_MERCHANT"]);
            await WaitFramesAsync(tree, 120);
            DismissFtues(tree, Sts2);
        });
        await AuditStepAsync(tree, "fake-merchant-inventory", async () =>
        {
            Control merchant = FindScreen(tree, "NFakeMerchant") ?? throw new InvalidOperationException("No fake merchant.");
            await TapAsync(tree, CentreOf(merchant.GetNode<Control>("%MerchantButton")));
            await WaitFramesAsync(tree, 60);
            if (Prop(Prop(merchant, "Inventory")!, "IsOpen") is not true)
                throw new InvalidOperationException("The merchant button did not open the inventory.");
        });
        Call(overlays, "Clear");
        await WaitFramesAsync(tree, 20);
        await AuditCrystalSphereAsync(tree, player);

        await AuditStepAsync(tree, "treasure-ftue", async () =>
        {
            await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Treasure"]);
            await WaitFramesAsync(tree, 120);
            Node? room = Descendants(tree.Root).FirstOrDefault(n => n.GetType().Name == "NTreasureRoom");
            if (room != null) CallWith(room, null, "OnChestButtonReleased", [null]);
            await WaitFramesAsync(tree, 120);
        });
        await AuditStepAsync(tree, "treasure-open", async () =>
        {
            DismissFtues(tree, Sts2);
            await WaitFramesAsync(tree, 30);
        });

        await AuditStepAsync(tree, "rest-smith", async () =>
        {
            await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["RestSite"]);
            await WaitFramesAsync(tree, 120);
            DismissFtues(tree, Sts2);
            await WaitFramesAsync(tree, 20);
        });

        await AuditStepAsync(tree, "game-over-death", async () =>
        {
            await RunConsoleCmdAsync(Sts2, "DieConsoleCmd", player, []);
            await WaitFramesAsync(tree, 240);
        });
        await AuditStepAsync(tree, "game-over-death-summary", async () => await ClickGameOverContinueAsync(tree));
        await AuditStepAsync(tree, "game-over-death-buttons", async () => { await WaitFramesAsync(tree, 240); ShowGameOverButtons(tree); await WaitFramesAsync(tree, 60); });
    }

    /// <summary>
    /// The archive screens off the main menu: the Compendium and each of its screens, the Timeline and the unlock screens,
    /// the Profile and the Patch Notes. Each step is named with <paramref name="prefix"/> in front.
    /// </summary>
    private static async Task AuditCrystalSphereAsync(SceneTree tree, object player)
    {
        await AuditStepAsync(tree, "event-crystal-sphere", async () =>
        {
            await RunConsoleCmdAsync(Sts2, "EventConsoleCmd", player, ["CRYSTAL_SPHERE"]);
            await WaitFramesAsync(tree, 120);
        });
        var uncover = EventOption(tree, "Uncover Future") ?? throw new InvalidOperationException("No Uncover Future option.");
        int gold = (int)Prop(player, "Gold")!;
        await TapAsync(tree, CentreOf(uncover));
        Control? screen = null;
        for (int i = 0; i < 180 && screen == null; i++)
        {
            await WaitFramesAsync(tree, 1);
            screen = FindScreen(tree, "NCrystalSphereScreen");
        }
        if (screen == null) throw new InvalidOperationException("The Crystal Sphere did not open.");
        var counter = screen.GetNode<RichTextLabel>("%DivinationsLeft");
        var body = screen.GetNode<RichTextLabel>("%InstructionsDescription");
        var dialogue = screen.GetNode<Node2D>("Dialogue");
        var line = dialogue.GetNode<RichTextLabel>("DialogueBox/MarginContainer/Text");
        var big = screen.GetNode<Control>("%BigDivinationButton");
        var small = screen.GetNode<Control>("%SmallDivinationButton");
        bool Speaking() => dialogue.Modulate.A > 0.95f && line.VisibleRatio >= 0.99f && line.GetParsedText().Length > 0;
        for (int i = 0; i < 180 && !Speaking(); i++) await WaitFramesAsync(tree, 1);
        Rect2 safe = ScreenBounds(tree).Grow(2f);
        void CheckBackground()
        {
            var cover = screen.GetNode<ColorRect>("EventCover");
            if (!cover.IsVisibleInTree() || cover.Color.A < 1f || cover.MouseFilter != Control.MouseFilterEnum.Ignore ||
                cover.GetIndex() >= screen.GetNode("Bg").GetIndex() || !CanvasRectOf(cover).Grow(2f).Encloses(safe))
                throw new InvalidOperationException($"The event behind the sphere is exposed. Cover bounds {CanvasRectOf(cover)}.");
        }
        CheckBackground();
        var areas = new Control[] { counter, big, small, line, body }.Select(CanvasRectOf).ToArray();
        bool clear = counter.IsVisibleInTree() && counter.GetParsedText().Contains('3') && (int)Prop(player, "Gold")! < gold &&
            HandHolders(tree).Count == 0 && Separate(areas) && areas.All(r => safe.Encloses(r)) &&
            Speaking() && ReadableTextFits(body) && ReadableTextFits(line);
        await AuditStepAsync(tree, "crystal-sphere", null);
        if (!clear)
            throw new InvalidOperationException($"Crystal Sphere controls={string.Join(", ", areas)} body={body.GetContentHeight()}/{body.Size.Y} dialogue={line.GetContentHeight()}/{line.Size.Y}");
        var cells = screen.GetNode<Control>("%Cells");
        for (int left = 2; left >= 0; left--)
        {
            Control cell = cells.GetChildren().OfType<Control>()
                .Where(c => c.GetType().Name == "NCrystalSphereCell" && c.MouseFilter != Control.MouseFilterEnum.Ignore)
                .OrderBy(c => CentreOf(c).DistanceSquaredTo(CentreOf(cells))).First();
            await TapAsync(tree, CentreOf(cell));
            await WaitFramesAsync(tree, 90);
            if (left > 0 && !counter.GetParsedText().Contains(left.ToString(), StringComparison.Ordinal))
                throw new InvalidOperationException($"Crystal Sphere after tapping a cell expected {left}, saw {counter.GetParsedText()}.");
        }
        var proceed = screen.GetNode<Control>("%ProceedButton");
        if (counter.IsVisibleInTree() || !proceed.IsVisibleInTree())
            throw new InvalidOperationException("The last divination did not reveal Proceed.");
        CheckBackground();
        await AuditStepAsync(tree, "crystal-sphere-finished", null);
        await TapAsync(tree, CentreOf(proceed));
        await WaitFramesAsync(tree, 80);
        if (FindScreen(tree, "NMapScreen") is not { } map || Prop(map, "IsOpen") is not true)
            throw new InvalidOperationException("Proceed did not open the travel map.");
        await AuditStepAsync(tree, "crystal-sphere-map", null);
        Call(map, "Close", false);
    }

    private static async Task AuditArchiveScreensAsync(SceneTree tree, object menu, object stack, string prefix)
    {
        await AuditStepAsync(tree, prefix + "compendium", () => { Call(menu, "OpenCompendiumSubmenu"); return Task.CompletedTask; });
        await AuditStepAsync(tree, prefix + "card-library", () => { OpenCardLibrary(stack); return Task.CompletedTask; });
        if (!STS2Mobile.Platform.SafeAreaCanvas.IsPortrait)
            await AuditStepAsync(tree, prefix + "card-library-scrolled", () => DragCardLibrarySidebarAsync(tree));
        Call(stack, "Pop");
        foreach (string screen in new[] { "RelicCollection.NRelicCollection", "PotionLab.NPotionLab", "Bestiary.NBestiary", "StatsScreen.NStatsScreen", "RunHistoryScreen.NRunHistory" })
        {
            string step = screen[(screen.IndexOf(".N", StringComparison.Ordinal) + 2)..].ToLowerInvariant();
            if (screen == "RunHistoryScreen.NRunHistory" && CallStatic(GameType(ScreensNs + screen), "CanBeShown") is not true)
            {
                GD.Print($"Portrait audit: {prefix}{step} unavailable without a finished run.");
                continue;
            }
            await AuditStepAsync(tree, prefix + step, () => { PushType(stack, screen); return Task.CompletedTask; });
            if (screen == "Bestiary.NBestiary") await AuditBestiaryAsync(tree, prefix);
            Call(stack, "Pop");
        }
        PopAll(stack);

        await AuditStepAsync(tree, prefix + "timeline", async () =>
        {
            PushType(stack, "Timeline.NTimelineScreen");
            await MeasureTimelineTutorialAsync(tree, prefix + "timeline");
        });
        // The tutorial blocks the timeline until Proceed is pressed, so in play no unlock screen opens over it.
        await CloseTimelineTutorialAsync(tree);
        await AuditEpochDetailAsync(tree, prefix);
        var timeline = (Control)StaticProp(GameType(ScreensNs + "Timeline.NTimelineScreen"), "Instance")!;
        async Task Unlock(string kind, Action queue)
        {
            await AuditStepAsync(tree, prefix + "unlock-" + kind, async () =>
            {
                // In play the epoch inspector leaves its backstop over the timeline for the queued unlock.
                Call(timeline, "ShowBackstopAndHideUi");
                queue();
                Call(timeline, "OpenQueuedScreen");
                if (kind == "character") await WaitFramesAsync(tree, 150);
            });
            if (!timeline.GetNode<Control>("SharedBackstop").IsVisibleInTree())
                throw new InvalidOperationException($"The {kind} unlock lost the timeline backstop.");
            var screen = Descendants(tree.Root).OfType<Control>().Single(c => c.IsVisibleInTree() &&
                c.GetType().Namespace == ScreensNs + "Timeline.UnlockScreens" && c.HasNode("ConfirmButton"));
            var confirm = screen.GetNode<Control>("ConfirmButton");
            if (kind == "character" && STS2Mobile.Platform.SafeAreaCanvas.IsPortrait)
            {
                Rect2 caption = CanvasRectOf(screen.GetNode<Control>("BottomLabel"));
                Rect2 button = TouchRectOf(confirm);
                float feet = CanvasRectOf(screen.GetNode<Control>("SpineAnchor")).Position.Y;
                if (feet > caption.Position.Y || caption.End.Y >= button.Position.Y || !ScreenBounds(tree).Grow(1f).Encloses(caption))
                    throw new InvalidOperationException($"Character unlock feet={feet} caption={caption} confirm={button}.");
            }
            await TapAsync(tree, CentreOf(confirm));
            for (int i = 0; i < 300; i += 5)
            {
                await WaitFramesAsync(tree, 5);
                if (!GodotObject.IsInstanceValid(screen) || !screen.IsInsideTree()) return;
            }
            throw new InvalidOperationException($"Confirm left the {kind} unlock open.");
        }

        await Unlock("cards", () => Call(timeline, "QueueCardUnlock",
            TypedList("MegaCrit.Sts2.Core.Models.CardModel", ModelDbList("AllCards").Take(3))));
        await Unlock("relics", () => Call(timeline, "QueueRelicUnlock",
            TypedList("MegaCrit.Sts2.Core.Models.RelicModel", ModelDbList("AllRelics").Take(3))));
        await Unlock("potions", () => Call(timeline, "QueuePotionUnlock",
            TypedList("MegaCrit.Sts2.Core.Models.PotionModel", ModelDbList("AllPotions").Take(3))));
        await Unlock("misc", () => Call(timeline, "QueueMiscUnlock",
            "A new mode is now available. This line stands in for the game's unlock text, long enough to wrap."));
        await Unlock("character", () =>
        {
            Type epochType = GameType("MegaCrit.Sts2.Core.Timeline.EpochModel");
            object epoch = CallStatic(epochType, "Get", (string)CallStatic(epochType, "GetId", GameType("MegaCrit.Sts2.Core.Timeline.Epochs.Silent1Epoch"))!)!;
            timeline.GetType().GetMethod("QueueCharacterUnlock")!.MakeGenericMethod(GameType("MegaCrit.Sts2.Core.Models.Characters.Silent"))
                .Invoke(timeline, [epoch]);
        });
        await AuditTimelineExpansionAsync(tree, prefix + "unlock-timeline");
        PopAll(stack);

        await AuditStepAsync(tree, prefix + "profile", () => { Call(menu, "OpenProfileScreen"); return Task.CompletedTask; });
        PopAll(stack);
        await AuditStepAsync(tree, prefix + "patch-notes", () => { Call(Prop(menu, "PatchNotesScreen")!, "Open"); return Task.CompletedTask; });
        TryCall(Prop(menu, "PatchNotesScreen"), "Close");
        await WaitFramesAsync(tree, 20);
    }

    /// <summary>
    /// Lays the reflowed screens out in portrait, turns Portrait Mode off live, and opens them again in landscape: each must be
    /// back to its desktop layout. Then the archive screens in landscape, in Safe Area and in Full Screen, the card library
    /// in portrait again, and last the pause menu in a run, laid out in portrait and then in landscape.
    /// </summary>
    private static async Task RunLandscapeRestoreAuditAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureSafeAreaAsync(tree, game);
        await EnsurePortraitAsync(tree, game);
        object menu = game.MainMenu!;
        object stack = Prop(menu, "SubmenuStack")!;
        async Task OpenAll(string prefix)
        {
            await AuditStepAsync(tree, prefix + "-singleplayer", () => { Call(menu, "OpenSingleplayerSubmenu"); return Task.CompletedTask; });
            await AuditStepAsync(tree, prefix + "-characterselect", () =>
            {
                object submenu = Call(stack, "GetSubmenuType", GameType(ScreensNs + "CharacterSelect.NCharacterSelectScreen"))!;
                Call(submenu, "InitializeSingleplayer");
                Call(stack, "Push", submenu);
                return Task.CompletedTask;
            });
            PopAll(stack);
            if (STS2Mobile.Platform.SafeAreaCanvas.IsPortrait)
            {
                await AuditStepAsync(tree, prefix + "-compendium", () => { Call(menu, "OpenCompendiumSubmenu"); return Task.CompletedTask; });
                PopAll(stack);
            }
            await AuditStepAsync(tree, prefix + "-multiplayer-host", () =>
            {
                Call(menu, "OpenMultiplayerSubmenu");
                PushType(stack, "MainMenu.NMultiplayerHostSubmenu");
                return Task.CompletedTask;
            });
            PopAll(stack);
        }
        await OpenAll("portrait");
        await OpenGraphicsSettingsAsync(tree, game);
        await StepPaginatorAsync(tree, "PhonePortraitMode", 0, expectPortrait: false);
        PopAll(stack);
        await WaitFramesAsync(tree, 30);
        await OpenAll("landscape");
        await AuditArchiveScreensAsync(tree, menu, stack, "landscape-");
        await SetScreenFitFromMenuAsync(tree, game, 1);
        await AuditArchiveScreensAsync(tree, menu, stack, "landscape-fs-");
        await SetScreenFitFromMenuAsync(tree, game, 0);

        // The card library laid out in landscape, opened again in portrait: its sidebar is back where the game put it.
        await EnsurePortraitAsync(tree, game);
        await AuditStepAsync(tree, "portrait-card-library-after", () =>
        {
            Control library = (Control)OpenCardLibrary(stack);
            bool restored = library.GetNodeOrNull<Control>("Sidebar") != null && library.GetNodeOrNull("LandscapeSidebarScroll") == null;
            GD.Print($"Card library after landscape: sidebar restored={restored}");
            return Task.CompletedTask;
        });
        PopAll(stack);

        // In a run: pause menu laid out in portrait, then Portrait Mode off live, then the pause menu again.
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["RestSite"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        object runState = Prop(player, "RunState")!;
        object submenus = Prop(Prop(StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.NRun"), "Instance")!, "GlobalUi")!, "SubmenuStack")!;
        Type capstoneType = GameType(ScreensNs + "CapstoneSubmenuType");
        await AuditStepAsync(tree, "portrait-pause", () =>
        {
            object pause = Call(submenus, "ShowScreen", Enum.Parse(capstoneType, "PauseMenu"))!;
            Call(pause, "Initialize", runState);
            return Task.CompletedTask;
        });
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 20);
        await TogglePortraitOffMidRunAsync(tree, Sts2);
        await WaitFramesAsync(tree, 50);
        await AuditStepAsync(tree, "landscape-pause", () =>
        {
            object pause = Call(submenus, "ShowScreen", Enum.Parse(capstoneType, "PauseMenu"))!;
            Call(pause, "Initialize", runState);
            return Task.CompletedTask;
        });
        CloseCapstone(Sts2);
        await WaitFramesAsync(tree, 20);
        await AuditStepAsync(tree, "landscape-rest", null);
    }

    private static async Task RunVictoryAuditAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        // The game derives the victory banner from the final room.
        object manager = StaticProp(GameType("MegaCrit.Sts2.Core.Runs.RunManager"), "Instance")!;
        object finale = GameType("MegaCrit.Sts2.Core.Models.ModelDb").GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == "Event" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
            .MakeGenericMethod(GameType("MegaCrit.Sts2.Core.Models.Events.TheArchitect")).Invoke(null, null)!;
        object room = Activator.CreateInstance(GameType("MegaCrit.Sts2.Core.Rooms.EventRoom"), [finale])!;
        await (Task)Call(manager, "EnterRoom", room)!;
        object? current = Prop(Call(manager, "DebugOnlyGetState")!, "CurrentRoom");
        if (current == null || Prop(current, "IsVictoryRoom") is not true)
            throw new InvalidOperationException("The victory room did not open.");
        await (Task)Call(manager, "WinRun")!;
        await WaitFramesAsync(tree, 240);
        await AuditStepAsync(tree, "game-over-victory", null);
        await AuditStepAsync(tree, "game-over-victory-later", async () => await WaitFramesAsync(tree, 300));
        var screen = FindScreen(tree, "NGameOverScreen") ?? throw new InvalidOperationException("Victory screen missing.");
        var damage = screen.GetNode<RichTextLabel>("%VictoryDamageLabel");
        var proceed = screen.GetNode<Control>("%ContinueButton");
        CheckDetails();
        PortraitLayout.Current!.Apply(tree, !portrait);
        await WaitFramesAsync(tree, 90);
        await AuditStepAsync(tree, portrait ? "game-over-victory-landscape" : "game-over-victory-portrait", null);
        CheckDetails();
        PortraitLayout.Current.Apply(tree, portrait);
        await WaitFramesAsync(tree, 90);
        await AuditStepAsync(tree, "game-over-victory-return", null);
        CheckDetails();
        await TapAsync(tree, CentreOf(proceed));
        await WaitFramesAsync(tree, 165);
        await AuditStepAsync(tree, "game-over-victory-summary", null);
        await WaitFramesAsync(tree, 300);
        await AuditStepAsync(tree, "game-over-victory-buttons", null);
        var menu = screen.GetNode<Control>("%MainMenuButton");
        if (damage.IsVisibleInTree() || !ActionClear(menu))
            throw new InvalidOperationException("Victory summary did not reach the main menu button.");

        bool ActionClear(Control action) =>
            action.IsVisibleInTree() && ScreenBounds(tree).Grow(1f).Encloses(CanvasRectOf(action)) &&
            !new[] { "ContinueButton", "LeaderboardButton", "MainMenuButton", "ViewRunButton" }
                .Select(name => screen.GetNode<Control>("%" + name))
                .Any(other => other != action && other.IsVisibleInTree() && CanvasRectOf(other).Intersects(CanvasRectOf(action)));

        void CheckDetails()
        {
            Rect2 text = CanvasRectOf(damage);
            if (!STS2Mobile.Platform.SafeAreaCanvas.IsPortrait && LandscapeSafeArea.Measure(tree.Root).IsDesktopSized)
            {
                // The game centres the message in a label that fills the screen.
                Vector2 size = new Vector2(damage.GetContentWidth(), damage.GetContentHeight()) * damage.GetGlobalTransformWithCanvas().Scale;
                text = new Rect2(text.GetCenter() - size * 0.5f, size);
            }
            Rect2 safe = ScreenBounds(tree).Grow(1f);
            var figures = screen.GetNode<Control>("%CreatureContainer").GetChildren().OfType<Node2D>()
                .Select(n => n.GetGlobalTransformWithCanvas().Origin).ToList();
            GD.Print($"Victory screen: text={text} figures={string.Join(", ", figures)} proceed={CanvasRect(proceed)}");
            if (!ReadableTextFits(damage) || !safe.Encloses(text) || !ActionClear(proceed) ||
                text.End.Y > CanvasRectOf(proceed).Position.Y ||
                figures.Count < 2 || figures.Any(p => !safe.HasPoint(p)))
                throw new InvalidOperationException("Victory details, figures or Continue out of bounds.");
        }
    }

    /// <summary>
    /// Proof runs start with no character stats saved, so the game over summary stops at its badges (KeyNotFoundException for
    /// the character) before it shows its buttons. Show them as the summary's end would, to check where they sit.
    /// </summary>
    private static void ShowGameOverButtons(SceneTree tree)
    {
        Node? screen = Descendants(tree.Root).FirstOrDefault(n => n.GetType().Name == "NGameOverScreen");
        if (screen == null) throw new InvalidOperationException("no game over screen");
        // The game shows only the main menu button here; the view run button stays hidden and disabled.
        if (Field(screen, "_mainMenuButton") is not CanvasItem button) return;
        button.Visible = true;
        TryCall(button, "Enable");
    }

    private static async Task ClickGameOverContinueAsync(SceneTree tree)
    {
        Node? button = Descendants(tree.Root).FirstOrDefault(n => n.GetType().Name == "NGameOverContinueButton" && (n as CanvasItem)?.IsVisibleInTree() == true);
        if (button == null) throw new InvalidOperationException("no continue button");
        button.Call("ForceClick");
        await WaitFramesAsync(tree, 120);
    }

    private static object OpenCardLibrary(object stack)
    {
        object library = Call(stack, "GetSubmenuType", GameType(ScreensNs + "CardLibrary.NCardLibrary"))!;
        CallWith(library, null, "Initialize", [null]);
        Call(stack, "Push", library);
        return library;
    }

    private static async Task DragCardLibrarySidebarAsync(SceneTree tree)
    {
        if (Descendants(tree.Root).OfType<ScrollContainer>().FirstOrDefault(n => n.Name == "LandscapeSidebarScroll") is not { } scroll)
            throw new InvalidOperationException("no sidebar scroll");
        if (Descendants(scroll).OfType<Control>().FirstOrDefault(n => n.Name == "CommonRarity") is not { } common)
            throw new InvalidOperationException("no Common tickbox");
        bool tickedBefore = Prop(common, "IsTicked") is true;
        int before = scroll.ScrollVertical;
        Vector2 from = common.GetGlobalRect().GetCenter();
        Vector2 prev = from;
        SendTouch(tree, from, pressed: true);
        await WaitFramesAsync(tree, 3);
        for (int i = 1; i <= 12; i++)
        {
            Vector2 next = from + new Vector2(0f, -40f * i);
            SendTouchDrag(tree, next, prev);
            prev = next;
            await WaitFramesAsync(tree, 2);
        }
        SendTouch(tree, prev, pressed: false);
        await WaitFramesAsync(tree, 20);
        bool tickedAfter = Prop(common, "IsTicked") is true;
        int max = (int)scroll.GetVScrollBar().MaxValue - (int)scroll.Size.Y;
        int tips = Descendants(tree.Root).Count(n => n.GetType().Name == "NHoverTipSet" && (n as CanvasItem)?.IsVisibleInTree() == true);
        GD.Print($"Landscape sidebar: scroll={before}->{scroll.ScrollVertical} max={max} common ticked={tickedBefore}->{tickedAfter} tips={tips} scale={Descendants(scroll).OfType<Control>().First(n => n.Name == "Sidebar").Scale.X:F2}");
        bool wide = LandscapeSafeArea.Measure(tree.Root).IsDesktopSized;
        if (tickedAfter != tickedBefore || (max > 1 || !wide) && scroll.ScrollVertical <= before)
            throw new InvalidOperationException("the sidebar did not scroll, or the drag pressed the tickbox");
        if (!wide) return;
        var upgrades = Descendants(scroll).OfType<Control>().Single(c => c.Name == "Upgrades" && c.GetType().Name == "NLibraryStatTickbox");
        Rect2 view = CanvasRectOf(scroll).Intersection(ScreenBounds(tree)).Grow(1f);
        if (!view.Encloses(CanvasRectOf(upgrades)) ||
            Math.Min(CanvasRectOf(common).Size.Y, CanvasRectOf(upgrades).Size.Y) * ProofPointsPerUnit(tree.Root) < 43.9f)
            throw new InvalidOperationException($"Card filters common={CanvasRectOf(common)} upgrades={CanvasRectOf(upgrades)} view={view}.");
        bool showing = Prop(upgrades, "IsTicked") is true;
        foreach (bool expected in new[] { !showing, showing })
        {
            await TapAsync(tree, CentreOf(upgrades));
            await WaitFramesAsync(tree, 15);
            if (Prop(upgrades, "IsTicked") is not bool actual || actual != expected)
                throw new InvalidOperationException("View Upgrades did not respond to a tap.");
        }
    }

    /// <summary>Sets Screen Fit from the main menu's Graphics settings: 0 is Safe Area, 1 is Full Screen.</summary>
    private static async Task SetScreenFitFromMenuAsync(SceneTree tree, NGame game, int fit)
    {
        await OpenGraphicsSettingsAsync(tree, game);
        await StepPaginatorAsync(tree, "PhoneScreenFit", fit, expectPortrait: null);
        PopAll(Prop(game.MainMenu!, "SubmenuStack")!);
        await WaitFramesAsync(tree, 30);
    }

    // A new profile starts in Full Screen, and these proofs check Safe Area first.
    private static async Task EnsureSafeAreaAsync(SceneTree tree, NGame game)
    {
        if (STS2Mobile.Platform.SafeAreaCanvas.ScreenFit != STS2Mobile.Platform.ScreenFit.SafeArea)
            await SetScreenFitFromMenuAsync(tree, game, 0);
    }

    private static async Task EnsurePortraitAsync(SceneTree tree, NGame game)
    {
        if (STS2Mobile.Platform.SafeAreaCanvas.IsPortrait) return;
        await OpenGraphicsSettingsAsync(tree, game);
        await StepPaginatorAsync(tree, "PhonePortraitMode", 1, expectPortrait: true);
        PopAll(Prop(game.MainMenu!, "SubmenuStack")!);
        await WaitFramesAsync(tree, 25);
    }

    private static async Task AuditStepAsync(SceneTree tree, string step, Func<Task>? open)
    {
        string error = "";
        if (open != null)
        {
            try
            {
                await open();
                await WaitFramesAsync(tree, 45);
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException { InnerException: { } ie } ? ie : e;
                error = $" error={inner.GetType().Name}: {inner.Message.Replace('\n', ' ')}";
            }
        }
        Vector2I win = DisplayServer.WindowGetSize();
        string ftues = string.Join(",", Descendants(tree.Root).Where(n => n.GetType().Namespace == "MegaCrit.Sts2.Core.Nodes.Ftue" && (n as CanvasItem)?.IsVisibleInTree() == true).Select(n => n.GetType().Name));
        GD.Print($"Portrait proof step: {step} window={win.X}x{win.Y} portrait={STS2Mobile.Platform.SafeAreaCanvas.IsPortrait}{error}{(ftues.Length > 0 ? " ftue=" + ftues : "")} {PortraitAudit.Describe(tree.Root)}");
        GD.Print($"Portrait small: {step} {PortraitAudit.DescribeSmall(tree.Root)}");
        if (!STS2Mobile.Platform.SafeAreaCanvas.IsPortrait)
        {
            STS2Mobile.Platform.LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
            var bounds = new Rect2(safe.Left, safe.Top, safe.Width, safe.Height);
            GD.Print($"Landscape safe: {step} fit={STS2Mobile.Platform.SafeAreaCanvas.ScreenFit} {PortraitAudit.Describe(tree.Root, within: bounds)}");
        }
        await WaitForHostStepAckAsync(tree, step);
    }

    /// <summary>
    /// The timeline unlock: what an epoch's <c>QueueTimelineExpansion</c> queues, with up to two epochs
    /// the timeline does not show yet (from new eras first, so it grows), as slots not obtained. Only the timeline's nodes
    /// change; the save does not (the epoch's own call, not used here, is what writes it). The screen shows nothing of its
    /// own: the timeline grows, and the screen closes when that ends, which is when the step measures.
    /// </summary>
    private static async Task AuditTimelineExpansionAsync(SceneTree tree, string step)
    {
        object timeline = StaticProp(GameType(ScreensNs + "Timeline.NTimelineScreen"), "Instance")!;
        var shown = new HashSet<string>(Descendants((Node)timeline).Where(n => n.GetType().Name == "NEpochSlot")
            .Select(n => Field(n, "model")).OfType<object>().Select(model => (string)Prop(model, "Id")!));
        var eras = (IDictionary)Field(timeline, "_uniqueEpochEras")!;
        Type epochType = GameType("MegaCrit.Sts2.Core.Timeline.EpochModel");
        List<object> unseen = ((IEnumerable)StaticProp(epochType, "AllEpochIds")!).Cast<string>().Where(id => !shown.Contains(id))
            .Select(id => CallStatic(epochType, "Get", id)!).ToList();
        List<object> picks = unseen.Where(epoch => !eras.Contains(Prop(epoch, "Era")!)).GroupBy(epoch => Prop(epoch, "Era"))
            .Select(era => era.First()).Take(2).ToList();
        if (picks.Count == 0) picks = unseen.Take(2).ToList();
        if (picks.Count == 0)
        {
            GD.Print($"Portrait audit: {step} unavailable with all epochs on the timeline.");
            return;
        }
        Type state = GameType(ScreensNs + "Timeline.EpochSlotState", "EpochSlotState");
        const string slotData = "MegaCrit.Sts2.Core.Timeline.EpochSlotData";
        IList slots = TypedList(slotData, picks.Select(epoch => Activator.CreateInstance(GameType(slotData), epoch, Enum.Parse(state, "NotObtained"))!));
        GD.Print($"Portrait audit: timeline expansion with {string.Join(",", picks.Select(epoch => Prop(epoch, "Id")))}");
        Call(timeline, "QueueTimelineExpansion", slots);
        Call(timeline, "OpenQueuedScreen");
        for (int i = 0; i < 600 && Descendants(tree.Root).Any(n => n.GetType().Name == "NUnlockTimelineScreen"); i += 10)
            await WaitFramesAsync(tree, 10);
        await WaitFramesAsync(tree, 30);
        await AuditStepAsync(tree, step, null);
    }

    private static Control? TimelineTutorial(SceneTree tree) =>
        Descendants(tree.Root).OfType<Control>().FirstOrDefault(n => n.GetType().Name == "NTimelineTutorial" && n.IsVisibleInTree());

    /// <summary>
    /// Waits for the first-visit tutorial's Proceed button to finish sliding in, then logs it against the timeline's
    /// "Epochs are waiting" line: <c>gap</c> is the space between the two, above or below (0 or less when they touch).
    /// </summary>
    private static async Task MeasureTimelineTutorialAsync(SceneTree tree, string step)
    {
        // The button waits below the screen before it slides up, so it has settled once it has moved and then stopped.
        Control? proceed = null;
        Vector2? start = null;
        Vector2 last = default;
        for (int still = 0, i = 0; still < 10 && i < 600; i++)
        {
            await WaitFramesAsync(tree, 1);
            proceed = TimelineTutorial(tree)?.GetNodeOrNull<Control>("AcknowledgeButton");
            if (proceed == null) continue;
            start ??= proceed.GlobalPosition;
            still = proceed.GlobalPosition == last && last != start ? still + 1 : 0;
            last = proceed.GlobalPosition;
        }
        object timeline = StaticProp(GameType(ScreensNs + "Timeline.NTimelineScreen"), "Instance")!;
        if (proceed == null || ((Node)timeline).GetNodeOrNull<RichTextLabel>("%ReminderLabel") is not { } reminder || !reminder.IsVisibleInTree())
        {
            GD.Print($"Timeline tutorial: {step} proceed={proceed != null} reminder=none");
            return;
        }
        Rect2 button = proceed.GetGlobalRect();
        Rect2 line = reminder.GetGlobalRect();
        float gap = Math.Max(line.Position.Y - button.End.Y, button.Position.Y - line.End.Y);
        GD.Print($"Timeline tutorial: {step} proceed={button} reminder={line} gap={gap:0} {(gap > 0 ? "clear" : "TOUCHING")}");
    }

    private static async Task CloseTimelineTutorialAsync(SceneTree tree)
    {
        if (TimelineTutorial(tree)?.GetNodeOrNull("AcknowledgeButton") is not { } proceed) return;
        proceed.EmitSignal("Released", proceed);
        for (int i = 0; i < 120 && TimelineTutorial(tree) != null; i += 10)
            await WaitFramesAsync(tree, 10);
        GD.Print($"Timeline tutorial closed={TimelineTutorial(tree) == null}");
        await WaitFramesAsync(tree, 20);
    }

    private static Type GameType(string fullName, string? shortName = null) =>
        Sts2.GetType(fullName) ?? (shortName != null ? Sts2.GetTypes().FirstOrDefault(t => t.Name == shortName) : null)
        ?? throw new InvalidOperationException("missing type " + fullName);

    private static object ModalContainer() => StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer"), "Instance")!;

    private static void PushType(object stack, string screen) => Call(stack, "PushSubmenuType", GameType(ScreensNs + screen));

    private static void PopAll(object stack)
    {
        for (int i = 0; i < 8 && Prop(stack, "SubmenusOpen") is true; i++) Call(stack, "Pop");
        TryCall(ModalContainer(), "Clear");
    }

    private static IEnumerable<object> ModelDbList(string property) =>
        ((IEnumerable)StaticProp(GameType("MegaCrit.Sts2.Core.Models.ModelDb"), property)!).Cast<object>();

    private static IList DeckCards(object player)
    {
        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(GameType("MegaCrit.Sts2.Core.Models.CardModel")))!;
        foreach (object card in (IEnumerable)Prop(Prop(player, "Deck")!, "Cards")!) list.Add(card);
        return list;
    }

    private static IList TypedList(string elementType, IEnumerable<object> items)
    {
        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(GameType(elementType)))!;
        foreach (object item in items) list.Add(item);
        return list;
    }

    private static Delegate MakeFunc(Type argType, Type returnType, Func<object, object> body)
    {
        var parameter = System.Linq.Expressions.Expression.Parameter(argType, "x");
        var call = System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(body),
            System.Linq.Expressions.Expression.Convert(parameter, typeof(object)));
        return System.Linq.Expressions.Expression.Lambda(typeof(Func<,>).MakeGenericType(argType, returnType),
            System.Linq.Expressions.Expression.Convert(call, returnType), parameter).Compile();
    }

    private static object? Prop(object target, string name) =>
        target.GetType().GetProperty(name, AnyInstance)?.GetValue(target) ?? Field(target, name);

    private static object? Field(object? target, string name) =>
        target?.GetType().GetField(name, AnyInstance)?.GetValue(target);

    private static object? StaticProp(Type type, string name) =>
        type.GetProperty(name, AnyStatic)?.GetValue(null) ?? type.GetField(name, AnyStatic)?.GetValue(null);

    private static object? Call(object target, string name, params object?[] args) => CallWith(target, null, name, args);

    private static object? CallStatic(Type type, string name, params object?[] args) => CallWith(null, type, name, args);

    private static void TryCall(object? target, string name)
    {
        if (target == null) return;
        try { Call(target, name); }
        catch (Exception e) { GD.Print($"Portrait audit: {target.GetType().Name}.{name} failed: {(e.InnerException ?? e).Message}"); }
    }

    /// <summary>Calls the method whose parameters accept these arguments (nulls match any reference type), filling defaults.</summary>
    private static object? CallWith(object? target, Type? type, string name, object?[] args)
    {
        type ??= target!.GetType();
        BindingFlags flags = target == null ? AnyStatic : AnyInstance;
        for (Type? t = type; t != null; t = t.BaseType)
        {
            foreach (MethodInfo method in t.GetMethods(flags | BindingFlags.DeclaredOnly).Where(m => m.Name == name && !m.IsGenericMethodDefinition))
            {
                ParameterInfo[] ps = method.GetParameters();
                if (args.Length > ps.Length || ps.Skip(args.Length).Any(p => !p.HasDefaultValue)) continue;
                bool fits = true;
                for (int i = 0; i < args.Length && fits; i++)
                {
                    Type pt = ps[i].ParameterType;
                    fits = args[i] == null ? !pt.IsValueType || Nullable.GetUnderlyingType(pt) != null : pt.IsInstanceOfType(args[i]);
                }
                if (!fits) continue;
                object?[] full = args.Concat(ps.Skip(args.Length).Select(p => p.DefaultValue)).ToArray();
                return method.Invoke(target, full);
            }
        }
        throw new MissingMethodException(type.Name, name + "/" + args.Length);
    }
}
