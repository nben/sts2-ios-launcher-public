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
    private static Rect2 ShopStockRect(Control item)
    {
        Rect2 r = CanvasRectOf(item.GetNodeOrNull<Control>("%Hitbox") ?? item);
        return item.GetNodeOrNull<Control>("%CostLabel") is { } price && price.IsVisibleInTree()
            ? r.Merge(CanvasRectOf(price)) : r;
    }

    private static float ShopTipPoints(SceneTree tree, Control owner)
    {
        float points = ProofPointsPerUnit(tree.Root);
        return Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree() && Equals(Field(c, "_owner"), owner))
            .SelectMany(c => Descendants(c).OfType<RichTextLabel>())
            .Where(t => t.Name == "Description" && t.IsVisibleInTree() && t.GetParsedText().Length > 0)
            .Select(t => t.GetThemeFontSize("normal_font_size") * t.GetGlobalTransformWithCanvas().Y.Length() * points)
            .DefaultIfEmpty().Min();
    }

    private static bool StockClearOfHud(SceneTree tree, IEnumerable<Control> slots)
    {
        if (SafeAreaCanvas.IsPortrait || !LandscapeSafeArea.Measure(tree.Root).IsDesktopSized) return true;
        float bar = CanvasRectOf(FindScreen(tree, "NTopBar")!.GetNode<Control>("%TopBarHp")).End.Y;
        var icons = FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>()
            .Select(VisibleRelicIcon).OfType<TextureRect>().Select(CanvasRectOf).ToArray();
        return slots.Select(ShopStockRect).All(r => r.Position.Y >= bar && !icons.Any(icon => r.Intersects(icon)));
    }

    private static async Task<Rect2[]> DrawnTipsFor(SceneTree tree, Control owner)
    {
        Rect2[]? drawn = null;
        void Measure() => drawn ??= Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree() && Equals(Field(c, "_owner"), owner))
            .SelectMany(set => set.GetChildren().OfType<Control>())
            .SelectMany(col => col.GetChildren().OfType<Control>()).Where(t => t.IsVisibleInTree())
            .Select(CanvasRectOf).Where(r => r.HasArea()).ToArray();
        RenderingServer.FramePostDraw += Measure;
        try { await WaitFramesAsync(tree, 4); }
        finally { RenderingServer.FramePostDraw -= Measure; }
        return drawn ?? throw new InvalidOperationException("No frame was drawn for the selected item.");
    }

    private static async Task RunShopPotionsAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object localization = StaticProp(GameType("MegaCrit.Sts2.Core.Localization.LocManager"), "Instance")!;
        string language = (string)Prop(localization, "Language")!;
        object player = await StartProofRunAsync(tree, game, 0, false, false, false, addThreePotions: false, closeRelicHover: true);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        player.GetType().GetProperty("Gold")!.SetValue(player, 999);
        await RunConsoleCmdAsync(Sts2, "RoomConsoleCmd", player, ["Shop"]);
        await WaitFramesAsync(tree, 120);
        DismissFtues(tree, Sts2);
        object merchant = StaticProp(GameType("MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom"), "Instance")!;
        Call(merchant, "OpenInventory");
        await WaitFramesAsync(tree, 90);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);

        var results = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
            if (!passed) throw new InvalidOperationException($"Shop check failed at {step}: {detail}");
        }
        async Task Tap(Control target)
        {
            await TapAsync(tree, CentreOf(target));
            await WaitFramesAsync(tree, 45);
        }
        object?[] Belt() => ((IEnumerable)Prop(player, "PotionSlots")!).Cast<object?>().ToArray();
        int Gold() => Convert.ToInt32(Prop(player, "Gold"));
        static object? Model(Control slot) => Prop(Prop(slot, "Entry")!, "Model");
        static string Description(Control slot) => Prop(Prop(Model(slot)!, "HoverTip")!, "Description")?.ToString() ?? "";
        string VisibleDescription(Control owner)
        {
            var tip = Descendants(game).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NHoverTipSet" &&
                c.IsVisibleInTree() && Equals(Field(c, "_owner"), owner));
            if (tip == null) return "";
            return Descendants(tip).OfType<RichTextLabel>().FirstOrDefault(label => label.Name == "Description" &&
                label.IsVisibleInTree() && tree.Root.GetVisibleRect().HasPoint(CanvasRectOf(label).GetCenter()))?.GetParsedText() ?? "";
        }
        bool Localized(string text) => language == "eng" ? text.Any(char.IsAsciiLetter) :
            text.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\u4e00' and <= '\u9fff');
        List<Control> slots = ShopSlots(tree);
        Control LongestOffer(string kind) => slots.Where(c => c.GetType().Name == kind && Model(c) != null)
            .OrderByDescending(c => Description(c).Length).First();
        Control relic = LongestOffer("NMerchantRelic");
        Control potion = LongestOffer("NMerchantPotion");
        Control inventory = (Control)Prop(merchant, "Inventory")!;
        await CheckShopCardsAsync(tree, inventory, slots, player, relic, Tap, Check, Localized);
        object first = Model(relic)!;
        object second = Model(potion)!;
        int startingGold = Gold(), startingRelics = RelicCount(player);
        object?[] startingBelt = Belt();
        bool Browsing() => Gold() == startingGold && RelicCount(player) == startingRelics && startingBelt.SequenceEqual(Belt()) &&
            Equals(Model(relic), first) && Equals(Model(potion), second);

        async Task<(bool Passed, string Detail)> ShopLayoutClean(Control selectedSlot, Button? buyBtn)
        {
            Control inv = (Control)Prop(merchant, "Inventory")!;
            Control? rug = inv.GetNodeOrNull<Control>("%SlotsContainer");
            Rect2 rugRect = rug != null && rug.IsVisibleInTree() ? CanvasRectOf(rug) : default;
            bool armHidden = inv.GetNodeOrNull<CanvasItem>("MerchantHandContainer") is not { } hand || !hand.IsVisibleInTree();
            Rect2 buyRect = buyBtn != null && buyBtn.IsVisibleInTree() ? CanvasRectOf(buyBtn) : default;
            Rect2 backRect = inv.GetNodeOrNull<Control>("%BackButton") is { } back && back.IsVisibleInTree() ? CanvasRectOf(back) : default;
            Rect2[] tips = await DrawnTipsFor(tree, selectedSlot);
            float font = ShopTipPoints(tree, selectedSlot);
            Rect2[] stock = ShopSlots(tree).Select(ShopStockRect).ToArray();
            Rect2 area = ScreenBounds(tree).Grow(1f);
            bool buyClear = buyRect.HasArea() && area.Encloses(buyRect) && stock.All(r => !buyRect.Intersects(r)) &&
                (!backRect.HasArea() || !buyRect.Intersects(backRect));
            bool tipsClear = tips.Length > 0 && tips.All(t => area.Encloses(t) && stock.All(r => !t.Intersects(r)) &&
                !t.Intersects(buyRect) && (!backRect.HasArea() || !t.Intersects(backRect)));
            if (!portrait)
            {
                LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
                float colRight = safe.Left + LandscapeLayoutMath.ShopDetailColumnWidth(safe);
                bool buySized = buyRect.HasArea() && buyRect.Size.Y >= safe.TouchTarget - 1f;
                bool buyInColumn = safe.IsDesktopSized || (buyRect.Position.X >= safe.Left && buyRect.End.X <= colRight + 2f);
                bool landOk = armHidden && buySized && buyInColumn && buyClear && tipsClear && font >= 11f;
                return (landOk, $"armHidden={armHidden} buy={buyRect} buyInCol={buyInColumn} buyClear={buyClear} " +
                    $"tipsClear={tipsClear} font={font:F1}pt tips={string.Join(", ", tips)}");
            }
            Rect2 safeCanvas = tree.Root.GetFinalTransform().AffineInverse() * DisplayServer.GetDisplaySafeArea();
            bool colorlessInRug = rugRect.HasArea() && (rug?.GetNodeOrNull<Control>("ColorlessCards")?
                .GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree())
                .All(c => ShopStockRect(c).End.Y <= Math.Min(rugRect.End.Y, safeCanvas.End.Y) + 2f &&
                    (!backRect.HasArea() || !ShopStockRect(c).Intersects(backRect))) ?? true);
            bool ok = colorlessInRug && armHidden && buyClear && tipsClear;
            return (ok, $"inRug={colorlessInRug} armHidden={armHidden} buyClear={buyClear} tipsClear={tipsClear} font={font:F1}pt");
        }

        if (!portrait && LandscapeSafeArea.Measure(tree.Root).IsDesktopSized)
        {
            int index = 0;
            foreach (Control item in slots.Where(c => c.GetType().Name is "NMerchantRelic" or "NMerchantPotion"))
            {
                if (item == potion || item == relic || Model(item) == null) continue;
                await Tap(item);
                var layout = await ShopLayoutClean(item, PhoneChoiceConfirm.ShopBuyButton());
                await Check($"shop-item-{++index}", Browsing() && PhoneChoiceConfirm.SelectedSlot() == item &&
                    Localized(VisibleDescription(item)) && layout.Passed, $"item={Model(item)!.GetType().Name} {layout.Detail}");
            }
            var removal = inventory.GetNode<Control>("%SlotsContainer/MerchantCardRemoval");
            var neighbor = slots.Where(s => s.GetType().Name == "NMerchantRelic").MaxBy(s => CentreOf(s).X)!;
            await Tap(removal);
            await Check("shop-removal", Browsing() && PhoneChoiceConfirm.SelectedSlot() == removal &&
                !ShopStockRect(removal).Intersects(ShopStockRect(neighbor)),
                $"removal={ShopStockRect(removal)} relic={ShopStockRect(neighbor)}");
            if (neighbor != relic)
            {
                await Tap(neighbor);
                await Check("shop-neighbor", Browsing() && PhoneChoiceConfirm.SelectedSlot() == neighbor,
                    $"removal={ShopStockRect(removal)} relic={ShopStockRect(neighbor)}");
            }
        }
        await Tap(relic);
        string firstText = VisibleDescription(relic);
        int relicPrice = int.TryParse(relic.GetNode<Label>("%CostLabel").Text, out int rp) ? rp : 0;
        string expectedRelicBuy = STS2Mobile.Platform.PhoneActionPlacement.FormatShopBuyLabel(relicPrice, affordable: true, language);
        Button? relicBuy = PhoneChoiceConfirm.ShopBuyButton();
        (bool relicLayoutOk, string relicLayoutDetail) = await ShopLayoutClean(relic, relicBuy);
        await Check("shop-browse-relic", Browsing() && PhoneChoiceConfirm.SelectedSlot() == relic && Localized(firstText) &&
            relicBuy != null && relicBuy.Text == expectedRelicBuy && Localized(relicBuy.Text) && relicLayoutOk,
            $"language={Prop(localization, "Language")} item={first.GetType().Name} gold={Gold()} buy={relicBuy?.Text ?? "none"} expected={expectedRelicBuy} {relicLayoutDetail} description={firstText}");

        player.GetType().GetProperty("Gold")!.SetValue(player, 0);
        await WaitFramesAsync(tree, 10);
        string expectedRelicNeed = STS2Mobile.Platform.PhoneActionPlacement.FormatShopBuyLabel(relicPrice, affordable: false, language);
        Button? needBuy = PhoneChoiceConfirm.ShopBuyButton();
        await Check("shop-need-gold", needBuy != null && needBuy.Text == expectedRelicNeed && Localized(needBuy.Text),
            $"language={language} need={needBuy?.Text ?? "none"} expected={expectedRelicNeed}");
        player.GetType().GetProperty("Gold")!.SetValue(player, startingGold);
        await WaitFramesAsync(tree, 10);
        Vector2 relicPoint = CentreOf(relic);
        Vector2 empty = tree.Root.GetVisibleRect().Size * new Vector2(0.5f, 0.97f);
        SendTouch(tree, relicPoint, pressed: true);
        await WaitFramesAsync(tree, 12);
        bool heldRelic = Browsing();
        SendTouchDrag(tree, empty, relicPoint);
        await WaitFramesAsync(tree, 4);
        SendTouch(tree, empty, pressed: false);
        await WaitFramesAsync(tree, 45);
        await Check("shop-cancel-relic", heldRelic && Browsing(), $"held={heldRelic} gold={Gold()} relics={RelicCount(player)}");
        await Tap(potion);
        string secondText = VisibleDescription(potion);
        Label priceLabel = potion.GetNode<Label>("%CostLabel");
        bool priced = int.TryParse(priceLabel.Text, out int price) && price > 0 && priceLabel.IsVisibleInTree() &&
            tree.Root.GetVisibleRect().HasPoint(CanvasRectOf(priceLabel).GetCenter());
        Button? potionBuy = PhoneChoiceConfirm.ShopBuyButton();
        string expectedPotionBuy = STS2Mobile.Platform.PhoneActionPlacement.FormatShopBuyLabel(price, affordable: true, language);
        bool buyVisible = potionBuy != null && potionBuy.Text == expectedPotionBuy && Localized(potionBuy.Text) &&
            tree.Root.GetVisibleRect().Encloses(CanvasRectOf(potionBuy));
        (bool potionLayoutOk, string potionLayoutDetail) = await ShopLayoutClean(potion, potionBuy);
        await Check("shop-browse-potion", Browsing() && PhoneChoiceConfirm.SelectedSlot() == potion && priced && buyVisible && Localized(secondText) && potionLayoutOk,
            $"item={second.GetType().Name} price={priceLabel.Text} buy={potionBuy?.Text ?? "none"} gold={Gold()} {potionLayoutDetail} description={secondText}");
        await Tap(potionBuy!);
        await WaitFramesAsync(tree, 60);
        object?[] purchased = Belt();
        int added = Array.IndexOf(purchased, second);
        bool exactBelt = added >= 0 && startingBelt[added] == null &&
            startingBelt.Where((_, i) => i != added).SequenceEqual(purchased.Where((_, i) => i != added));
        await Check("shop-purchase", Gold() == startingGold - price && exactBelt && Model(potion) == null &&
            Equals(Model(relic), first) && RelicCount(player) == startingRelics && PhoneChoiceConfirm.ShopBuyButton() == null,
            $"price={price} gold={startingGold}->{Gold()} received={second.GetType().Name} slot={added}");

        if (FindScreen(tree, "NObtainPotionFtue") is { } tutorial)
            await Tap(tutorial.GetNode<Control>("FtuePopup/FtueConfirmButton"));
        await Tap(inventory.GetNode<Control>("%BackButton"));
        if (Prop(inventory, "IsOpen") is not false)
            throw new InvalidOperationException($"Shop Back did not close the inventory. Pointer over {tree.Root.GuiGetHoveredControl()?.GetPath()}.");
        Control holder = Descendants(FindScreen(tree, "NTopBar")!).OfType<Control>().First(c => c.GetType().Name == "NPotionHolder" &&
            c.IsVisibleInTree() && Prop(c, "Potion") is { } node && Equals(Prop(node, "Model"), second));
        await Tap(holder);
        Control popup = FindScreen(tree, "NPotionPopup") ?? throw new InvalidOperationException(
            $"The potion menu did not open at {CentreOf(holder)}. Pointer over {tree.Root.GuiGetHoveredControl()?.GetPath()}.");
        string ownedText = VisibleDescription(popup.GetNode<Control>("%HoverTipBounds"));
        Control discard = popup.GetNode<Control>("%DiscardButton");
        Rect2 discardRect = CanvasRectOf(discard);
        if (PhoneHitArea.Of(discard) is { } discardPad) discardRect = discardRect.Merge(CanvasRectOf(discardPad));
        Rect2 popupRect = CanvasRectOf(popup);
        Rect2 bottle = CanvasRectOf(holder);
        var panel = popup.GetNode<TextureRect>("Container");
        Rect2 panelRect = CanvasRectOf(panel);
        float tip = panel.Material is ShaderMaterial material ? material.GetShaderParameter("tip").AsSingle() : 0.5f;
        float arrowX = panelRect.Position.X + tip * panelRect.Size.X;
        bool pointsAtBottle = Math.Abs(arrowX - bottle.GetCenter().X) < 8f;
        float minButtonHeight = portrait ? LandscapeLayoutMath.MinTarget - 1f : LandscapeSafeArea.Measure(tree.Root).TouchTarget - 1f;
        bool popupSized = discardRect.Size.Y >= minButtonHeight;
        bool popupSafe = portrait || (popupRect.Position.X >= LandscapeSafeArea.Measure(tree.Root).Left && popupRect.End.X <= LandscapeSafeArea.Measure(tree.Root).Right && popupRect.End.Y <= LandscapeSafeArea.Measure(tree.Root).Bottom);
        await Check("shop-inspect-owned", purchased.SequenceEqual(Belt()) && Gold() == startingGold - price &&
            Localized(ownedText) && discard.IsVisibleInTree() && popupSized && popupSafe && pointsAtBottle,
            $"item={second.GetType().Name} slot={added} bottle={bottle} popup={popupRect} arrowX={arrowX:F1} centreX={bottle.GetCenter().X:F1} " +
            $"discardH={discardRect.Size.Y:F0} popupSafe={popupSafe} description={ownedText}");
        await Tap(discard);
        await Check("shop-discard-owned", startingBelt.SequenceEqual(Belt()) && Gold() == startingGold - price &&
            FindScreen(tree, "NPotionPopup") == null, $"slot={added} occupied={Belt().Count(p => p != null)} gold={Gold()}");

        if (!portrait && LandscapeSafeArea.Measure(tree.Root).IsDesktopSized)
        {
            await FillRelicInventoryAsync(tree, player, 30);
            Call(merchant, "OpenInventory");
            await WaitFramesAsync(tree, 100);
            var stock = ShopSlots(tree);
            foreach (string group in new[] { "CharacterCards", "ColorlessCards" })
            {
                Control card = stock.First(c => c.GetParent().Name == group && Descendants(c).OfType<Control>()
                    .Any(n => n.GetType().Name == "NCard" && n.IsVisibleInTree()));
                await Tap(card);
                Control details = inventory.GetNode<Control>("PhoneShopCardDetail");
                var rules = details.FindChild("CardRules", true, false) as RichTextLabel;
                var scroll = details.GetNode<ScrollContainer>("Scroll");
                await Check("shop-full-" + group, PhoneChoiceConfirm.SelectedSlot() == card && StockClearOfHud(tree, stock) &&
                    rules != null && RulesVisible(rules, scroll) && stock.All(s => !ShopStockRect(s).Intersects(CanvasRectOf(details))),
                    $"card={CanvasRect(card)} detail={CanvasRect(details)}");
            }
            await Tap(relic);
            var layout = await ShopLayoutClean(relic, PhoneChoiceConfirm.ShopBuyButton());
            await Check("shop-full-inventory", layout.Passed && PhoneChoiceConfirm.SelectedSlot() == relic &&
                StockClearOfHud(tree, ShopSlots(tree)) && Gold() == startingGold - price,
                $"relics={RelicCount(player)} gold={Gold()} {layout.Detail}");
            int index = 0;
            foreach (Control item in ShopSlots(tree).Where(c => c.GetType().Name == "NMerchantPotion" && Model(c) != null))
            {
                await Tap(item);
                var offer = await ShopLayoutClean(item, PhoneChoiceConfirm.ShopBuyButton());
                await Check($"shop-full-potion-{++index}", offer.Passed && PhoneChoiceConfirm.SelectedSlot() == item &&
                    Localized(VisibleDescription(item)) && Gold() == startingGold - price,
                    $"item={Model(item)!.GetType().Name} {offer.Detail}");
            }
        }
    }

    private static bool RulesVisible(RichTextLabel rules, ScrollContainer scroll)
    {
        float visible = CanvasRectOf(rules).Intersection(CanvasRectOf(scroll)).Size.Y;
        float line = rules.GetContentHeight() * rules.GetGlobalTransformWithCanvas().Y.Length() / Math.Max(1, rules.GetLineCount());
        return line > 0f && visible + 1f >= line;
    }

    private static async Task CheckShopCardsAsync(SceneTree tree, Control inventory, List<Control> slots, object player,
        Control relic, Func<Control, Task> tap, Func<string, bool, string, Task> check, Func<string, bool> localized)
    {
        var cards = slots.Where(slot => slot.GetType().Name == "NMerchantCard").Select(slot =>
        {
            Control card = Descendants(slot).OfType<Control>().Single(c => c.GetType().Name == "NCard" && c.IsVisibleInTree());
            return (Slot: slot, Model: Prop(card, "Model")!, Title: card.GetNode<Label>("%TitleLabel").Text,
                Rules: card.GetNode<RichTextLabel>("%DescriptionLabel").GetParsedText());
        }).OrderByDescending(offer => offer.Rules.Length).ToArray();
        var longest = cards.First();
        bool portrait = SafeAreaCanvas.IsPortrait;
        Control fifth = inventory.GetNode<Control>("%SlotsContainer/CharacterCards").GetChild<Control>(4);
        var other = longest.Slot == fifth ? cards.First(offer => offer.Title != longest.Title) : cards.First(offer => offer.Slot == fifth);
        int wallet = Convert.ToInt32(Prop(player, "Gold"));
        object[] deck = DeckCards(player).Cast<object>().ToArray();
        bool StillBrowsing() => Convert.ToInt32(Prop(player, "Gold")) == wallet && deck.SequenceEqual(DeckCards(player).Cast<object>());
        Control? Detail() => inventory.FindChild("PhoneShopCardDetail", recursive: true, owned: false) as Control;

        async Task ReadCard(string step, (Control Slot, object Model, string Title, string Rules) offer)
        {
            Vector2 press = CentreOf(offer.Slot);
            await tap(offer.Slot);
            if (PhoneChoiceConfirm.SelectedSlot() != offer.Slot)
                GD.Print($"Shop touch missed {offer.Slot.GetPath()} at {press}, hovered={tree.Root.GuiGetHoveredControl()?.GetPath()}");
            Control? detail = Detail();
            Button? buy = PhoneChoiceConfirm.ShopBuyButton();
            var title = detail?.FindChild("CardTitle", true, false) as Label;
            var rules = detail?.FindChild("CardRules", true, false) as RichTextLabel;
            var scroll = detail?.FindChild("Scroll", true, false) as ScrollContainer;
            Rect2 bounds = detail == null ? default : CanvasRectOf(detail);
            Rect2 safe = DisplayServer.GetDisplaySafeArea();
            bool inside = bounds.HasArea() && safe.Grow(1f).Encloses(tree.Root.GetFinalTransform() * bounds);
            Rect2 buyRect = buy == null ? default : CanvasRectOf(buy);
            Rect2[] tips = await DrawnTipsFor(tree, offer.Slot);
            Control? keywords = detail?.FindChild("ShopTips", true, false) as Control;
            bool tipsCopied = true;
            if (Descendants(tree.Root).OfType<Control>().FirstOrDefault(c =>
                c.GetType().Name == "NHoverTipSet" && Equals(Field(c, "_owner"), offer.Slot)) is { } original)
            {
                static string[] Descriptions(Node node) => Descendants(node).OfType<RichTextLabel>()
                    .Where(label => label.Name == "Description").Select(label => label.GetParsedText()).ToArray();
                string[] expected = Descriptions(original);
                tipsCopied = expected.Length == 0 || (keywords != null && keywords.IsVisibleInTree() &&
                    expected.SequenceEqual(Descriptions(keywords)));
            }
            Rect2[] stock = slots.Select(ShopStockRect).ToArray();
            bool clear = StockClearOfHud(tree, slots) && buyRect.HasArea() && ScreenBounds(tree).Grow(1f).Encloses(buyRect) &&
                buyRect.Size.Y * ProofPointsPerUnit(tree.Root) >= 43.9f && !bounds.Intersects(buyRect) &&
                !bounds.Intersects(CanvasRectOf(inventory.GetNode<Control>("%BackButton"))) &&
                stock.All(r => !bounds.Intersects(r) && !buyRect.Intersects(r) && tips.All(t => !t.Intersects(r)));
            float points = rules == null ? 0f : rules.GetThemeFontSize("normal_font_size") * rules.GetGlobalTransformWithCanvas().Y.Length() * ProofPointsPerUnit(tree.Root);
            string rendered = rules?.GetParsedText() ?? "";
            bool textMatches = title?.Text == offer.Title && rendered == offer.Rules && localized(rendered);
            bool tagsShown = rendered.Contains("[/", StringComparison.Ordinal);
            bool readable = title?.IsVisibleInTree() == true && rules?.IsVisibleInTree() == true && textMatches &&
                !tagsShown && points >= 11f && rules.GetContentHeight() <= rules.Size.Y + 1 && scroll?.ScrollVertical == 0 &&
                RulesVisible(rules, scroll);
            string price = offer.Slot.GetNode<Label>("%CostLabel").Text;
            float pricePoints = cards.Select(c => c.Slot.GetNode<Label>("%CostLabel")).Where(l => l.IsVisibleInTree())
                .Select(l => l.GetThemeFontSize("font_size") * l.GetGlobalTransformWithCanvas().Y.Length() * ProofPointsPerUnit(tree.Root))
                .DefaultIfEmpty().Min();
            await check(step, StillBrowsing() && PhoneChoiceConfirm.SelectedSlot() == offer.Slot && readable && inside && clear &&
                tipsCopied && pricePoints >= 11f &&
                buy != null && buy.Text.Contains(price, StringComparison.Ordinal),
                $"card={offer.Title} rules={rendered} textMatches={textMatches} tagsShown={tagsShown} " +
                $"points={points:F1} height={rules?.GetContentHeight()}/{rules?.Size.Y:F0} scroll={scroll?.ScrollVertical} " +
                $"safe={inside} stockClear={clear} tipsCopied={tipsCopied} bounds={bounds} price={price} minPricePt={pricePoints:F1}");
            if (scroll != null && scroll.GetVScrollBar() is { } bar && bar.MaxValue - bar.Page > 1)
            {
                Rect2 view = CanvasRectOf(scroll);
                Vector2 distance = new(0f, view.Size.Y * 0.33f);
                await DragAsync(tree, view.GetCenter() + distance, view.GetCenter() - distance, 10);
                await WaitFramesAsync(tree, 30);
                // Leaving the card lets it shrink, which can expand the viewport enough to fit every line.
                await check(step + "-scroll", GodotObject.IsInstanceValid(scroll) &&
                    (scroll.ScrollVertical > 0 || bar.MaxValue - bar.Page <= 1) &&
                    (keywords == null || (GodotObject.IsInstanceValid(keywords) && CanvasRectOf(keywords).Intersects(CanvasRectOf(scroll)))) &&
                    PhoneChoiceConfirm.SelectedSlot() == offer.Slot && StillBrowsing(), $"card={offer.Title} gold={Prop(player, "Gold")}");
            }
        }

        await ReadCard("shop-card-first", other);
        if (portrait || LandscapeSafeArea.Measure(tree.Root).IsDesktopSized)
        {
            int index = 0;
            foreach (var offer in cards.Where(c => c.Slot.GetParent().Name == "ColorlessCards" && c.Slot != other.Slot && c.Slot != longest.Slot))
                await ReadCard($"shop-card-colorless-{++index}", offer);
        }
        await ReadCard("shop-card-longest", longest);
        await tap(relic);
        await check("shop-card-to-relic", StillBrowsing() && PhoneChoiceConfirm.SelectedSlot() == relic &&
            Detail()?.IsVisibleInTree() != true, $"gold={Prop(player, "Gold")} deck={DeckCards(player).Count}");
        await ReadCard("shop-card-return", longest);
        int cost = int.Parse(longest.Slot.GetNode<Label>("%CostLabel").Text);
        await tap(PhoneChoiceConfirm.ShopBuyButton()!);
        await WaitFramesAsync(tree, 60);
        object[] gained = DeckCards(player).Cast<object>().Except(deck).ToArray();
        await check("shop-card-purchased", gained.Length == 1 && gained[0].GetType() == longest.Model.GetType() &&
            DeckCards(player).Count == deck.Length + 1 && Convert.ToInt32(Prop(player, "Gold")) == wallet - cost &&
            PhoneChoiceConfirm.ShopBuyButton() == null && Detail()?.IsVisibleInTree() != true,
            $"card={longest.Title} gained={string.Join(",", gained.Select(card => card.GetType().Name))} price={cost} gold={wallet}->{Prop(player, "Gold")}");
    }
}
