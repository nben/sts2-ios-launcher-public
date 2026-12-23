using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunBlitzShopAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, closeRelicHover: true, mode: "Blitz");
        DismissFtues(tree, Sts2);
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        Control merchant = FindScreen(tree, "NBlitzMerchantRoom") ?? throw new InvalidOperationException("Blitz merchant missing.");
        Call(merchant, "OpenInventory");
        await WaitFramesAsync(tree, 100);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);

        Control inventory = (Control)Prop(merchant, "Inventory")!;
        if (LandscapeSafeArea.Measure(tree.Root).IsDesktopSized)
            await FillRelicInventoryAsync(tree, player, 30);
        object stock = Prop(inventory, "Inventory")!;
        int Choices() => (int)Prop(stock, "BlitzChoicesRemaining")!;
        int Gold() => Convert.ToInt32(Prop(player, "Gold"));
        var counter = inventory.GetNode<RichTextLabel>("%BlitzSelectionText");
        var slots = ShopSlots(tree).Where(c => c.GetType().Name == "NBlitzMerchantSlot").ToList();
        if (Prop(stock, "IsBlitzShop") is not true || slots.Count != 6 || Choices() != 3)
            throw new InvalidOperationException($"Unexpected shop with {slots.Count} offers and {Choices()} choices.");
        int start = Choices(), gold = Gold();
        var results = new List<string>();
        var failures = new List<string>();
        static string Offer(Control slot) => Prop(slot, "Entry")!.GetType().Name;
        Control selected = slots.FirstOrDefault(c => Offer(c) is "BlitzMerchantFullHealAndMaxHpEntry" or
            "BlitzMerchantRandomCardUpgradesEntry" or "BlitzMerchantTwoMoreChoicesEntry") ?? slots[0];
        int change = Offer(selected) == "BlitzMerchantTwoMoreChoicesEntry" ? 1 : -1;
        foreach (bool portrait in new[] { false, true })
        {
            if (portrait)
            {
                PortraitLayout.Current!.Apply(tree, true);
                await WaitFramesAsync(tree, 90);
            }
            string step = portrait ? "portrait" : "landscape";
            Rect2 area = ScreenBounds(tree);
            bool fits = StockClearOfHud(tree, slots) && slots.All(s => area.Encloses(CanvasRectOf(s.GetNodeOrNull<Control>("Hitbox") ?? s)));
            var bar = FindScreen(tree, "NTopBar")!;
            var route = Descendants(bar).OfType<Control>().Where(c => c.GetType().Name == "NBlitzTopBarMapPoint" && c.IsVisibleInTree())
                .Select(TouchRectOf).ToArray();
            fits &= route.Length > 0 && slots.All(s => !route.Any(r => r.Intersects(ShopStockRect(s))));
            float pointsPerUnit = ProofPointsPerUnit(tree.Root);
            float FontPoints(RichTextLabel label) =>
                label.GetThemeFontSize("normal_font_size") * label.GetGlobalTransformWithCanvas().Y.Length() * pointsPerUnit;
            bool Counter() => counter.IsVisibleInTree() && counter.GetParsedText().Contains(Choices().ToString()) &&
                FontPoints(counter) >= 11f && area.Encloses(CanvasRectOf(counter));
            Rect2 back = CanvasRectOf(inventory.GetNode<Control>("%BackButton"));
            Rect2 count = CanvasRectOf(counter);
            bool Clear(Rect2[] panels, Rect2 buttonRect) =>
                panels.Length > 0 && area.Encloses(buttonRect) && buttonRect.Size.Y * pointsPerUnit >= 43.9f &&
                !buttonRect.Intersects(count) && !buttonRect.Intersects(back) && slots.All(s => !buttonRect.Intersects(ShopStockRect(s))) &&
                panels.All(panel => area.Encloses(panel) && !panel.Intersects(count) && !panel.Intersects(back) &&
                    !panel.Intersects(buttonRect) && slots.All(s => !panel.Intersects(ShopStockRect(s)))) &&
                (!portrait || panels.Min(p => p.Position.Y) - count.End.Y is > 0f and < 160f);
            await Check(step, fits && Counter() && Choices() == start && Gold() == gold,
                $"slots={fits} counter={CanvasRect(counter)} font={FontPoints(counter):F1}pt choices={Choices()} offers={string.Join(",", slots.Select(Offer))}");
            if (portrait)
            {
                var carried = await DrawnTipsFor(tree, selected);
                await Check("portrait-pending", PhoneChoiceConfirm.SelectedSlot() == selected &&
                    PhoneChoiceConfirm.ShopBuyButton() is { Disabled: false } pending && Clear(carried, CanvasRectOf(pending)) &&
                    ShopTipPoints(tree, selected) >= 11f && Choices() == start && Gold() == gold,
                    $"choices={Choices()} gold={Gold()}");
                await TapAsync(tree, area.Position + area.Size * new Vector2(0.86f, 0.74f));
                await WaitFramesAsync(tree, 24);
                await Check("portrait-cancel", PhoneChoiceConfirm.SelectedSlot() == null &&
                    PhoneChoiceConfirm.ShopBuyButton() == null && Choices() == start && Gold() == gold,
                    $"choices={Choices()} gold={Gold()}");
            }
            Vector2[] positions = slots.Select(CentreOf).ToArray();
            foreach (Control slot in slots.Where(s => s != selected).Append(selected))
            {
                await TapAsync(tree, CentreOf(slot));
                await WaitFramesAsync(tree, 30);
                var action = PhoneChoiceConfirm.ShopBuyButton();
                var panels = await DrawnTipsFor(tree, slot);
                float ruleSize = ShopTipPoints(tree, slot);
                Rect2 buttonRect = action == null ? default : CanvasRectOf(action);
                bool clear = Clear(panels, buttonRect);
                bool stable = slots.Select((s, i) => CentreOf(s).DistanceTo(positions[i])).All(d => d < 2f);
                bool choose = action is { Disabled: false } && action.Text == PhoneChooseButton.Text() &&
                    PhoneChoiceConfirm.SelectedSlot() == slot;
                string check = slot == selected ? step + "-select" : $"{step}-slot-{slots.IndexOf(slot) + 1}";
                await Check(check, clear && stable && choose && ruleSize >= 11f && Counter() && Choices() == start && Gold() == gold,
                    $"offer={Offer(slot)} clear={clear} stable={stable} font={ruleSize:F1}pt button={action?.Text} {buttonRect} tips={string.Join(", ", panels)} choices={Choices()}");
            }
            if (portrait && PhoneChoiceConfirm.ShopBuyButton() is { } button)
            {
                await TapAsync(tree, CentreOf(button));
                await WaitFramesAsync(tree, 100);
                if (FindScreen(tree, "NRewardsScreen") is { } rewards)
                {
                    var leave = rewards.GetNode<Control>("ProceedButton");
                    await TapAsync(tree, CentreOf(leave));
                    await WaitFramesAsync(tree, 45);
                    if (FindScreen(tree, "NCombatRewardFtue") is { } reminder)
                    {
                        await TapAsync(tree, CentreOf(reminder.GetNode<Control>("FtuePopup/FtueConfirmButton")));
                        await WaitFramesAsync(tree, 30);
                        await TapAsync(tree, CentreOf(leave));
                    }
                    await WaitFramesAsync(tree, 90);
                }
                await Check("portrait-chosen", Choices() == start + change && Gold() == gold && Counter(),
                    $"choices={Choices()} gold={Gold()}");
            }
        }
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(", ", failures));

        async Task Check(string step, bool passed, string detail)
        {
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
        }
    }
}
