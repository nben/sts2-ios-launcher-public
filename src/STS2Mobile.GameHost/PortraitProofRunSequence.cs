using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static string SequenceCheckpoint(object player)
    {
        object run = Prop(player, "RunState")!;
        object coordinate = Prop(run, "CurrentMapCoord")!;
        static string Names(IEnumerable models) => string.Join(",", models.Cast<object?>().Select(m => m?.GetType().Name ?? "-"));
        return $"act={Prop(run, "CurrentActIndex")} floor={Prop(run, "ActFloor")} coord={Prop(coordinate, "col")},{Prop(coordinate, "row")}" +
            $" hp={Prop(Prop(player, "Creature")!, "CurrentHp")} gold={Prop(player, "Gold")} deck={Names(DeckCards(player))}" +
            $" relics={Names((IEnumerable)Prop(player, "Relics")!)} belt={Names((IEnumerable)Prop(player, "PotionSlots")!)}";
    }

    private static async Task RunSequenceAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        string checkpoint = ProjectSettings.GlobalizePath("user://proof-checkpoint.txt");
        System.IO.File.Delete(checkpoint);
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, shouldSave: true);
        object run = Prop(player, "RunState")!;
        object manager = StaticProp(GameType("MegaCrit.Sts2.Core.Runs.RunManager"), "Instance")!;
        Control map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        Call(map, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);
        var results = new List<string>();
        async Task Check(string step, bool pass, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={pass} {detail}", results);
            if (!pass) throw new InvalidOperationException($"Run sequence failed at {step}: {detail}");
        }
        async Task Tap(Control c)
        {
            await TapAsync(tree, CentreOf(c));
            await WaitFramesAsync(tree, 60);
        }
        int Gold() => Convert.ToInt32(Prop(player, "Gold"));
        object?[] Belt() => ((IEnumerable)Prop(player, "PotionSlots")!).Cast<object?>().ToArray();
        static IEnumerable<object> Children(object point) => ((IEnumerable)Prop(point, "Children")!).Cast<object>();
        static string? Kind(object point) => Prop(point, "PointType")?.ToString();
        object fight = ((IEnumerable)Call(Prop(run, "Map")!, "GetAllMapPoints")!).Cast<object>()
            .Where(p => Kind(p) == "Monster" && Children(p).Any(c => Kind(c) == "Shop"))
            .OrderBy(p => Convert.ToInt32(Prop(Prop(p, "coord")!, "row"))).First();
        object shop = Children(fight).First(p => Kind(p) == "Shop");
        await (Task)Call(manager, "EnterMapCoord", Prop(fight, "coord"))!;
        await WaitFramesAsync(tree, 150);
        DismissFtues(tree, Sts2);
        List<Control> enemies = GetLivingEnemyNodes(tree);
        if (enemies.Count == 0) throw new InvalidOperationException($"No enemies at {fight}.");
        foreach (Control enemy in enemies) Call(Prop(enemy, "Entity")!, "SetCurrentHpInternal", 1m);
        await TrimHandToAsync(Sts2, player, Enumerable.Repeat("STRIKE_IRONCLAD", Math.Max(5, enemies.Count)).ToArray());
        await SetPlayerEnergyAsync(Sts2, player, 9m);
        await WaitFramesAsync(tree, 70);

        async Task<Vector2> HoldStrike()
        {
            Control strike = HandHolders(tree)[0];
            Vector2 from = PointOnCard(strike, 0.12f, 0.4f);
            Vector2 lifted = from - new Vector2(0, 70);
            SendTouch(tree, from, pressed: true);
            await WaitFramesAsync(tree, 3);
            for (int i = 1; i <= 5; i++)
            {
                SendTouchDrag(tree, from.Lerp(lifted, i / 5f), from.Lerp(lifted, (i - 1) / 5f));
                await WaitFramesAsync(tree, 2);
            }
            if (HeldHolder(tree) != strike) throw new InvalidOperationException("The touch did not hold its Strike.");
            return lifted;
        }
        int handSize = HandHolders(tree).Count, energy = EnergyOf(player);
        bool Unspent() => energy == EnergyOf(player) && HandHolders(tree).Count == handSize && enemies.All(e => CreatureHp(e) == 1);
        Vector2 held = await HoldStrike();
        await BackgroundStepAsync(tree, "sequence-drag-held", $"energy={energy} hand={handSize}", results);
        SendTouch(tree, held, pressed: false);
        await WaitFramesAsync(tree, 45);
        await Check("sequence-drag-return", Unspent() && !InCardPlay(tree), $"energy={EnergyOf(player)} hand={HandHolders(tree).Count}");
        await HoldStrike();
        await TogglePortraitMidRunAsync(tree, Sts2, !portrait);
        await WaitFramesAsync(tree, 40);
        bool rotated = SafeAreaCanvas.IsPortrait != portrait;
        SendTouch(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.5f, 0.98f), pressed: false);
        await WaitFramesAsync(tree, 40);
        await Check("sequence-drag-rotated", rotated && Unspent() && !InCardPlay(tree),
            $"portrait={SafeAreaCanvas.IsPortrait} energy={EnergyOf(player)} hand={HandHolders(tree).Count}");
        await TogglePortraitMidRunAsync(tree, Sts2, portrait);
        await WaitFramesAsync(tree, 45);
        if (SafeAreaCanvas.IsPortrait != portrait) throw new InvalidOperationException("The original orientation did not return.");
        foreach (Control enemy in enemies)
        {
            object entity = Prop(enemy, "Entity")!;
            await DragAsync(tree, PointOnCard(HandHolders(tree)[0], 0.12f, 0.4f), EnemyCentre(enemy), 14, holdFrames: 8);
            await WaitFramesAsync(tree, 85);
            if (Convert.ToInt32(Prop(entity, "CurrentHp")) > 0) throw new InvalidOperationException("Releasing Strike did not defeat its target.");
        }
        Control rewards = await WaitForRewardsAsync(tree) ?? throw new InvalidOperationException("The fight did not yield rewards.");
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 45);
        await Check("sequence-fight-won", RewardButtons(rewards).Count >= 2, $"room={fight} strikes={enemies.Count} rows={RewardButtons(rewards).Count}");
        Control gold = RewardButtons(rewards).First(c => RewardKind(c) == "GoldReward");
        int before = Gold(), amount = Convert.ToInt32(Prop(Prop(gold, "Reward")!, "Amount"));
        await Tap(gold);
        await Check("sequence-gold", amount > 0 && Gold() == before + amount, $"offered={amount} gold={before}->{Gold()}");
        Control offer = (await OpenCardRewardAsync(tree, rewards))!;
        List<Control> cards = RewardCards(offer);
        Type expected = Prop(cards[1], "CardModel")!.GetType();
        object[] deck = DeckCards(player).Cast<object>().ToArray();
        await Tap(cards[1]);
        bool Pending() => FindScreen(tree, "NCardRewardSelectionScreen") == offer && cards.SequenceEqual(RewardCards(offer)) &&
            PhoneCardRewardChoice.SelectedIndex(offer) == 1 && deck.SequenceEqual(DeckCards(player).Cast<object>());
        if (!Pending()) throw new InvalidOperationException("The tapped reward did not stay pending.");
        await BackgroundStepAsync(tree, "sequence-reward-selected", $"card={expected.Name} deck={deck.Length}", results);
        if (!Pending()) throw new InvalidOperationException("Returning to the reward changed the offer, selection or deck.");
        await Tap(ChooseOf(offer)!);
        object[] added = DeckCards(player).Cast<object>().Except(deck).ToArray();
        await Check("sequence-reward-taken", added.Length == 1 && added[0].GetType() == expected && DeckCards(player).Count == deck.Length + 1,
            $"card={expected.Name} deck={deck.Length}->{DeckCards(player).Count}");
        await Tap(rewards.GetNode<Control>("ProceedButton"));
        if (FindScreen(tree, "NCombatRewardFtue") is { } reminder)
        {
            await Tap(reminder.GetNode<Control>("FtuePopup/FtueConfirmButton"));
            await Tap(rewards.GetNode<Control>("ProceedButton"));
        }

        async Task Travel(object destination)
        {
            await WaitFramesAsync(tree, 70);
            Control point = Descendants(map).OfType<Control>().First(c => c.GetType().BaseType?.Name == "NMapPoint" &&
                Equals(Prop(c, "Point"), destination) && Prop(c, "State")?.ToString() == "Travelable");
            if (!map.IsVisibleInTree() || !tree.Root.GetVisibleRect().HasPoint(CentreOf(point)))
                throw new InvalidOperationException($"The destination {destination} is outside the visible map.");
            await Tap(point);
            await WaitFramesAsync(tree, 130);
            if (map.IsVisibleInTree() || !Equals(Prop(run, "CurrentMapPoint"), destination))
                throw new InvalidOperationException($"Map travel did not arrive at {destination}.");
        }
        await Travel(shop);
        object merchant = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom"), "Instance")!;
        await Tap((Control)Prop(merchant, "MerchantButton")!);
        Control inventory = (Control)Prop(merchant, "Inventory")!;
        Control[] slots = ShopSlots(tree).Where(c => c.GetType().Name == "NMerchantPotion").Take(2).ToArray();
        object?[] oldBelt = Belt();
        int wallet = Gold();
        foreach (Control slot in slots)
        {
            await Tap(slot);
            if (PhoneChoiceConfirm.SelectedSlot() != slot || wallet != Gold() || !oldBelt.SequenceEqual(Belt()))
                throw new InvalidOperationException("Browsing a potion changed ownership or the wrong slot was selected.");
        }
        Control purchase = slots[1];
        object bottle = Prop(Prop(purchase, "Entry")!, "Model")!;
        int price = int.Parse(purchase.GetNode<Label>("%CostLabel").Text);
        await Tap(purchase);
        object?[] belt = Belt();
        await Check("sequence-shop-bought", price > 0 && Gold() == wallet - price && Array.IndexOf(belt, bottle) >= 0 &&
            belt.Count(p => p != null) == oldBelt.Count(p => p != null) + 1,
            $"shop={shop} potion={bottle.GetType().Name} price={price} gold={wallet}->{Gold()}");
        if (FindScreen(tree, "NObtainPotionFtue") is { } tutorial)
            await Tap(tutorial.GetNode<Control>("FtuePopup/FtueConfirmButton"));
        await Tap(inventory.GetNode<Control>("%BackButton"));
        await Tap(((Node)merchant).GetNode<Control>("%ProceedButton"));
        object next = Children(shop).First();
        int floor = Convert.ToInt32(Prop(run, "ActFloor"));
        await Travel(next);
        string state = SequenceCheckpoint(player);
        await Check("sequence-map-travel", Convert.ToInt32(Prop(run, "ActFloor")) == floor + 1 &&
            wallet - price == Gold() && DeckCards(player).Count == deck.Length + 1 && belt.SequenceEqual(Belt()),
            $"next={Kind(next)} {state}");
        System.IO.File.WriteAllText(checkpoint, state);
    }
}
