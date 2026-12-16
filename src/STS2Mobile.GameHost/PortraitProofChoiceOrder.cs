using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunChoiceOrderAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, addThreePotions: false, closeRelicHover: true);
        Control map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        object room = await EnterFirstRewardFightAsync(tree, map, Prop(player, "RunState")!);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);
        object overlays = StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!;
        var results = new List<string>();

        async Task Check(string step, bool pass, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={pass} {detail}", results);
            if (!pass) throw new InvalidOperationException($"Choice check failed at {step}: {detail}");
        }
        async Task Tap(Control c)
        {
            await TapAsync(tree, CentreOf(c));
            await WaitFramesAsync(tree, 45);
        }
        async Task CheckPair(string step, Control screen, Control skip, bool pending)
        {
            Control? choose = ChooseOf(screen);
            Rect2 left = CanvasRectOf(skip);
            Rect2 right = choose == null ? default : CanvasRectOf(choose);
            Rect2 safe = DisplayServer.GetDisplaySafeArea();
            Transform2D toWindow = tree.Root.GetFinalTransform();
            await Check(step, pending && skip.IsVisibleInTree() && choose?.IsVisibleInTree() == true &&
                Prop(choose, "IsEnabled") is true && left.HasArea() && right.HasArea() &&
                safe.Grow(0.5f).Encloses(toWindow * left) && safe.Grow(0.5f).Encloses(toWindow * right) &&
                left.End.X <= right.Position.X, $"pending={pending} skip={left} choose={right} safe={safe}");
        }
        async Task ChooseFromRow(string kind, Control screen, string row, Task answer)
        {
            await WaitFramesAsync(tree, 75);
            Control holder = RowItems(screen, row)[0];
            object expected = kind == "card" ? Prop(holder, "CardModel")! : Prop(Prop(holder, "Relic") ?? holder, "Model")!;
            await Tap(holder);
            await CheckPair($"order-{kind}", screen, screen.GetNode<Control>("SkipButton"), !answer.IsCompleted &&
                PhoneChoiceConfirm.SelectedName(screen) == holder.Name.ToString());
            await Tap(ChooseOf(screen)!);
            IEnumerable? chosen = answer.IsCompletedSuccessfully ? Prop(answer, "Result") as IEnumerable : null;
            await Check($"order-{kind}-taken", chosen != null && chosen.Cast<object>().SequenceEqual([expected]), DescribeTask(answer));
            Call(overlays, "Clear");
        }

        Control cardChoice = (Control)CallStatic(GameType(ScreensNs + "CardSelection.NChooseACardSelectionScreen"), "ShowScreen",
            TypedList("MegaCrit.Sts2.Core.Models.CardModel", DeckCards(player).Cast<object>().Skip(4).Take(3)), true)!;
        await ChooseFromRow("card", cardChoice, "CardRow", (Task)Call(cardChoice, "CardsSelected")!);
        Control relicChoice = (Control)CallStatic(GameType(ScreensNs + "NChooseARelicSelection"), "ShowScreen",
            TypedList("MegaCrit.Sts2.Core.Models.RelicModel", ModelDbList("AllRelics").Skip(10).Take(3).Select(r => Call(r, "ToMutable")!)))!;
        await ChooseFromRow("relic", relicChoice, "RelicRow", (Task)Call(relicChoice, "RelicsSelected")!);

        object options = CallStatic(GameType("MegaCrit.Sts2.Core.Runs.CardCreationOptions"), "ForRoom", player, Prop(room, "RoomType"))!;
        Call(room, "AddExtraReward", player, NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.CardReward"), options, 3, player));
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        Control rewards = (await WaitForRewardsAsync(tree))!;
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 40);
        foreach (bool mouse in new[] { false, true })
        {
            Control reward = (await OpenCardRewardAsync(tree, rewards))!;
            Control card = RewardCards(reward)[0];
            Type expected = Prop(card, "CardModel")!.GetType();
            object[] before = DeckCards(player).Cast<object>().ToArray();
            if (mouse)
            {
                Vector2 position = tree.Root.GetFinalTransform() * CentreOf(card);
                SendMouseMotion(position, Vector2.Zero, leftMask: false);
                await WaitFramesAsync(tree, 8);
                SendMouseButton(position, pressed: true);
                await WaitFramesAsync(tree, 4);
                SendMouseButton(position, pressed: false);
            }
            else
            {
                await Tap(card);
                Control skip = reward.GetNode<Control>("UI/RewardAlternatives").GetChildren().OfType<Control>()
                    .First(c => c.Name != PhoneChooseButton.Name && c.IsVisibleInTree());
                await CheckPair("order-reward", reward, skip, PhoneCardRewardChoice.SelectedIndex(reward) == 0 &&
                    before.SequenceEqual(DeckCards(player).Cast<object>()));
                await Tap(ChooseOf(reward)!);
            }
            await WaitFramesAsync(tree, 80);
            IList deck = DeckCards(player);
            object[] added = deck.Cast<object>().Except(before).ToArray();
            await Check(mouse ? "order-reward-mouse" : "order-reward-taken", FindScreen(tree, "NCardRewardSelectionScreen") == null &&
                deck.Count == before.Length + 1 && added.Length == 1 && added[0].GetType() == expected,
                $"deck={before.Length}->{deck.Count} expected={expected.Name} added={string.Join(",", added.Select(c => c.GetType().Name))}");
        }
        Call(overlays, "Clear");
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Treasure"]);
        await WaitFramesAsync(tree, 120);
        Node treasure = Descendants(tree.Root).First(n => n.GetType().Name == "NTreasureRoom");
        CallWith(treasure, null, "OnChestButtonReleased", [null]);
        await WaitMsecAsync(tree, 3000);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 45);
        Control collection = FindScreen(tree, "NTreasureRoomRelicCollection")!;
        Control chestRelic = ((IEnumerable)Field(collection, "_holdersInUse")!).OfType<Control>().Single();
        int relicCount = RelicCount(player);
        await Tap(chestRelic);
        Control proceed = treasure.GetNode<Control>("%ProceedButton");
        Label caption = proceed.GetNode<Label>("%Label");
        string ButtonText(string property) => (string)Call(StaticProp(proceed.GetType(), property)!, "GetFormattedText")!;
        await CheckPair("order-treasure", collection, proceed, Prop(proceed, "IsSkip") is true && caption.Text == ButtonText("SkipLoc") &&
            RelicCount(player) == relicCount && PhoneChoiceConfirm.SelectedName(collection) == chestRelic.Name.ToString());
        await Tap(ChooseOf(collection)!);
        await WaitFramesAsync(tree, 60);
        Vector2 center = CentreOf(proceed);
        Rect2 view = tree.Root.GetVisibleRect();
        await Check("order-treasure-taken", RelicCount(player) == relicCount + 1 && proceed.IsVisibleInTree() &&
            Prop(proceed, "IsSkip") is false && caption.Text == ButtonText("ProceedLoc") && view.HasPoint(center) && center.X > view.GetCenter().X,
            $"relics={relicCount}->{RelicCount(player)} button={caption.Text} center={center}");
    }
}
