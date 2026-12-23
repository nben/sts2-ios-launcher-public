using STS2Mobile.Platform;

namespace STS2Mobile.Platform.Tests;

public sealed class PhoneActionPlacementTests
{
    [Fact]
    public void BottomSafeLimitRespectsHomeIndicatorAndFloor()
    {
        // iPhone 11 Pro portrait: canvas 2338, safeBottom 2240 (98 unit Home bar) + 36 margin = 134 -> floor 144.
        Assert.Equal(144f, PhoneActionPlacement.BottomSafeLimit(2338f, 2240f, 36f, 144f));
        // Deeper bottom inset (140 units) + 36 margin = 176 exceeds floor.
        Assert.Equal(176f, PhoneActionPlacement.BottomSafeLimit(2338f, 2198f, 36f, 144f));
    }

    // iPhone 11 Pro portrait: the safe area under the notch and above the Home indicator, the shop's Back button and the
    // top of the shop's first row at a scale of 1.56.
    private static readonly UiRect ShopSafe = new(16f, 139f, 1048f, 2102f);
    private static readonly UiRect ShopBack = new(-40f, 1975f, 200f, 127f);
    private const float ShopTop = 505f;

    [Theory]
    [InlineData(232f, 505f, 304f, 496f)]   // first row card
    [InlineData(536f, 1020f, 304f, 496f)]  // second row card
    [InlineData(46f, 1530f, 150f, 200f)]   // relic at the left end of the small row
    [InlineData(890f, 1530f, 150f, 200f)]  // potion at the right end of the small row
    [InlineData(229f, 1730f, 304f, 496f)]  // colorless card in the bottom row
    [InlineData(547f, 1730f, 304f, 496f)]  // colorless card in the bottom row
    public void PortraitShopDockNeverCoversTheSelectedItemBackOrTheHomeIndicator(float x, float y, float w, float h)
    {
        var selected = new UiRect(x, y, w, h);
        PortraitShopDock dock = PhoneActionPlacement.PlacePortraitShopDock(310f, 127f, 290f, ShopSafe, ShopTop, selected, ShopBack);

        foreach (UiRect part in new[] { dock.Buy, dock.Detail })
        {
            Assert.False(part.Intersects(selected), $"{part} covers the selected item {selected}.");
            Assert.False(part.Intersects(ShopBack), $"{part} covers Back.");
            Assert.True(part.Bottom <= ShopSafe.Bottom && part.Y >= ShopTop, $"{part} leaves the shop's safe band.");
            Assert.True(part.X >= ShopSafe.X && part.Right <= ShopSafe.Right, $"{part} leaves the screen.");
        }
        Assert.False(dock.Buy.Intersects(dock.Detail));
        Assert.True(dock.Buy.Height >= 127f && dock.Detail.Height >= 280f && dock.Detail.Width >= 400f);
    }

    [Fact]
    public void PortraitShopDockStaysAtTheBottomUnlessTheSelectedItemIsThere()
    {
        PortraitShopDock forRelic = PhoneActionPlacement.PlacePortraitShopDock(
            310f, 127f, 290f, ShopSafe, ShopTop, new UiRect(46f, 1530f, 150f, 200f), ShopBack);
        PortraitShopDock forColorless = PhoneActionPlacement.PlacePortraitShopDock(
            310f, 127f, 290f, ShopSafe, ShopTop, new UiRect(229f, 1730f, 304f, 496f), ShopBack);

        Assert.Equal(ShopSafe.Bottom, forRelic.Buy.Bottom, 3);
        Assert.True(forRelic.Detail.X >= ShopBack.Right);
        Assert.Equal(ShopTop, forColorless.Buy.Y, 3);
        Assert.Equal(ShopSafe.X, forColorless.Detail.X, 3);
    }

    [Fact]
    public void PortraitShopTipInTheDockClearsBuyBackAndTheSelectedItem()
    {
        var selected = new UiRect(46f, 1530f, 150f, 200f);
        PortraitShopDock dock = PhoneActionPlacement.PlacePortraitShopDock(310f, 127f, 290f, ShopSafe, ShopTop, selected, ShopBack);
        PlacedTip tip = PhoneActionPlacement.PlaceTipAvoiding(
            desktop: new UiRect(200f, 1530f, 320f, 235f),
            owner: selected,
            baseWidth: 320f,
            baseHeight: 235f,
            maxScale: 1.4f,
            minScale: 0.8f,
            safeArea: ShopSafe,
            avoidRects: [dock.Buy, ShopBack],
            preferredDocks: [dock.Detail]);

        Assert.False(tip.Rect.Intersects(dock.Buy));
        Assert.False(tip.Rect.Intersects(ShopBack));
        Assert.False(tip.Rect.Intersects(selected));
        Assert.True(tip.Scale >= 1.0f);
    }

    [Fact]
    public void MapPotionTipAvoidsPortraitLegendPillAndPotionPopup()
    {
        var safe = new UiRect(0f, 162f, 1080f, 2081f);
        var popup = new UiRect(280f, 395f, 324f, 235f);
        var legendPill = new UiRect(830f, 550f, 230f, 127f);

        PlacedTip tip = PhoneActionPlacement.PlaceTipAvoiding(
            desktop: new UiRect(614f, 395f, 320f, 160f),
            owner: popup,
            baseWidth: 320f,
            baseHeight: 160f,
            maxScale: 1.4f,
            minScale: 0.9f,
            safeArea: safe,
            avoidRects: [legendPill]);

        Assert.False(tip.Rect.Intersects(popup));
        Assert.False(tip.Rect.Intersects(legendPill));
        Assert.Equal(1.4f, tip.Scale, 3);
    }

    [Fact]
    public void CombatTipCanUseSpaceAboveThePlayerBesideAnIntent()
    {
        var safe = new UiRect(0f, 425f, 1260f, 1420f);
        var owner = new UiRect(609f, 611f, 250f, 240f);
        var intent = new UiRect(596f, 769f, 120f, 104f);
        var hand = new UiRect(0f, 940f, 1260f, 905f);
        var tip = PhoneActionPlacement.PlaceTipAvoiding(
            new UiRect(87f, 435f, 522f, 348f), owner, 522f, 348f, 1f, 0.9f, safe, [intent, hand]);

        Assert.False(tip.Rect.Intersects(owner));
        Assert.False(tip.Rect.Intersects(intent));
        Assert.False(tip.Rect.Intersects(hand));
        Assert.Equal(1f, tip.Scale);
    }

    [Fact]
    public void CombatTipUsesTheGapBetweenOrbsAndAnIntentBesideTheRelic()
    {
        var area = new UiRect(5f, 303f, 1071f, 1515f);
        var enemy = new UiRect(482f, 758f, 287f, 194f);
        UiRect[] blocked =
        [
            new(0f, 298f, 135f, 135f),
            new(12f, 432f, 342f, 215f),
            new(759f, 441f, 152f, 154f),
            new(531f, 626f, 192f, 116f),
            new(0f, 758f, 1081f, 1060f),
        ];
        var dock = Assert.IsType<UiRect>(PhoneActionPlacement.FindCombatTipSpace(area, enemy, blocked, 359f, 239f, 0.9f, 1.45f));
        Assert.True(dock.Width >= 359f * 1.1f);
        Assert.True(dock.Y < blocked[0].Bottom);
        Assert.False(dock.Intersects(enemy));
        Assert.All(blocked, rect => Assert.False(dock.Intersects(rect)));
        Assert.Null(PhoneActionPlacement.FindCombatTipSpace(area, enemy, blocked, 359f, 239f, 1.4f, 1.45f));
    }

    [Fact]
    public void PortraitCombatTipAvoidsEnemyIntents()
    {
        var safe = new UiRect(0f, 162f, 1080f, 2081f);
        var raisedCard = new UiRect(290f, 1040f, 450f, 600f);
        UiRect[] intents =
        [
            new(470f, 820f, 110f, 110f),
            new(690f, 640f, 110f, 110f),
            new(880f, 820f, 110f, 110f),
        ];

        PlacedTip tip = PhoneActionPlacement.PlaceTipAvoiding(
            desktop: new UiRect(450f, 790f, 340f, 200f),
            owner: raisedCard,
            baseWidth: 340f,
            baseHeight: 200f,
            maxScale: 1.4f,
            minScale: 0.9f,
            safeArea: safe,
            avoidRects: intents);

        Assert.False(tip.Rect.Intersects(raisedCard));
        foreach (UiRect intent in intents)
            Assert.False(tip.Rect.Intersects(intent), $"Tip {tip.Rect} overlapped enemy intent {intent}");
    }

    [Theory]
    [InlineData(120, true, "eng", "Buy  120 Gold")]
    [InlineData(120, false, "eng", "Need 120 Gold")]
    [InlineData(0, true, "eng", "Buy")]
    [InlineData(120, true, "jpn", "購入 120ゴールド")]
    [InlineData(120, false, "jpn", "120ゴールド必要")]
    [InlineData(0, true, "jpn", "購入")]
    [InlineData(75, true, null, "Buy  75 Gold")]
    public void FormatShopBuyLabelLocalizesEnglishAndJapanese(int cost, bool affordable, string? language, string expected)
    {
        Assert.Equal(expected, PhoneActionPlacement.FormatShopBuyLabel(cost, affordable, language));
    }
}
