namespace STS2Mobile.Platform.Tests;

public class PortraitBetweenMathTests
{
    [Fact]
    public void MapScrollRangeBringsBossUnderTopBarAndStartAboveBottomEdge()
    {
        MapScrollRange range = PortraitBetweenMath.MapScrollRange(bossTop: -806f, startBottom: 2300f, visibleTop: 450f, visibleBottom: 2200f);
        Assert.True(range.Min < range.Max);
        Assert.Equal(450f, range.Max + -806f, 3);
        Assert.Equal(2200f, range.Min + 2300f, 3);
    }

    [Fact]
    public void MapScrollRangeCollapsesToCentreWhenWholeMapFits()
    {
        MapScrollRange range = PortraitBetweenMath.MapScrollRange(bossTop: 0f, startBottom: 1000f, visibleTop: 400f, visibleBottom: 2200f);
        Assert.Equal(range.Min, range.Max);
        Assert.Equal(800f, range.Max, 3);
    }

    [Fact]
    public void MapScrollClampKeepsGameTargetsInsidePortraitRange()
    {
        var range = new MapScrollRange(-250f, 560f);
        Assert.Equal(-250f, PortraitBetweenMath.ClampMapScroll(-600f, range));
        Assert.Equal(560f, PortraitBetweenMath.ClampMapScroll(1800f, range));
        Assert.Equal(100f, PortraitBetweenMath.ClampMapScroll(100f, range));
    }

    [Theory]
    [InlineData(-5f, 990f, 1080f, 47.5f)]
    [InlineData(40f, 1040f, 1080f, 0f)]
    [InlineData(-400f, 200f, 1080f, 120f)]
    [InlineData(900f, 1500f, 1080f, -120f)]
    public void MapCentreShiftCentresTheRoomPointsAndStaysBounded(float left, float right, float canvas, float expected)
    {
        Assert.Equal(expected, PortraitBetweenMath.MapCentreShift(left, right, canvas), 3);
    }

    [Theory]
    [InlineData(1080f, 0f)]
    [InlineData(2337f, 628.5f)]
    public void MapBackgroundShiftFollowsCanvasCentre(float canvas, float expected)
    {
        Assert.Equal(expected, PortraitBetweenMath.MapBackgroundShift(canvas), 3);
    }

    [Fact]
    public void FourRewardCardsFormTwoByTwoGridAroundCentre()
    {
        var slots = PortraitBetweenMath.RewardSlots(4, cardWidth: 300f, cardHeight: 420f, gapX: 40f, gapY: 30f);
        Assert.Equal(4, slots.Count);
        Assert.Equal(new GridSlot(-170f, -225f), slots[0]);
        Assert.Equal(new GridSlot(170f, -225f), slots[1]);
        Assert.Equal(new GridSlot(-170f, 225f), slots[2]);
        Assert.Equal(new GridSlot(170f, 225f), slots[3]);
    }

    [Fact]
    public void ThreeRewardCardsArePairAboveCentredThird()
    {
        var slots = PortraitBetweenMath.RewardSlots(3, cardWidth: 300f, cardHeight: 420f, gapX: 40f, gapY: 30f);
        Assert.Equal(new GridSlot(-170f, -225f), slots[0]);
        Assert.Equal(new GridSlot(170f, -225f), slots[1]);
        Assert.Equal(new GridSlot(0f, 225f), slots[2]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OneOrTwoRewardCardsStayOnOneRow(int count)
    {
        var slots = PortraitBetweenMath.RewardSlots(count, cardWidth: 300f, cardHeight: 420f, gapX: 40f, gapY: 30f);
        Assert.All(slots, s => Assert.Equal(0f, s.CenterY));
        Assert.Equal(0f, slots[0].CenterX + slots[^1].CenterX, 3);
    }

    [Fact]
    public void FiveRewardCardsUseRowsOfTwo()
    {
        var slots = PortraitBetweenMath.RewardSlots(5, cardWidth: 300f, cardHeight: 420f, gapX: 40f, gapY: 30f);
        Assert.Equal(3, slots.Select(s => s.CenterY).Distinct().Count());
        Assert.Equal(0f, slots[4].CenterX);
    }

    [Fact]
    public void NoRewardCardsGiveNoSlots()
    {
        Assert.Empty(PortraitBetweenMath.RewardSlots(0, 300f, 420f, 40f, 30f));
    }

    [Fact]
    public void ShopPanelPivotPutsContentUnderTopBarWhenOpenAndOffScreenWhenClosed()
    {
        const float scale = 0.815f;
        float pivot = PortraitBetweenMath.PivotForVisualTop(openY: 80f, contentTop: 150f, visualTop: 280f, scale);
        float VisualY(float positionY, float localY) => positionY + pivot + (localY - pivot) * scale;
        Assert.Equal(280f, VisualY(80f, 150f), 3);
        Assert.True(VisualY(-1000f, 978f) < 0f);
    }

    [Fact]
    public void PivotIsZeroAtFullScale()
    {
        Assert.Equal(0f, PortraitBetweenMath.PivotForVisualTop(80f, 150f, 280f, 1f));
    }

    [Theory]
    [InlineData(1920f, 1040f, 1040f / 1920f)]
    [InlineData(800f, 1040f, 1f)]
    [InlineData(0f, 1040f, 1f)]
    public void FitScaleNeverEnlarges(float content, float available, float expected)
    {
        Assert.Equal(expected, PortraitBetweenMath.FitScale(content, available), 4);
    }

    [Theory]
    [InlineData(3, 686f)]
    [InlineData(3, 790f)]
    [InlineData(4, 686f)]
    [InlineData(4, 790f)]
    public void PortraitRewardReflowKeepsSelectedOutlineClearOfNeighborsBannerAndButtons(int count, float bannerBottom)
    {
        const float canvasW = 1080f;
        const float canvasH = 2341f;
        const float safeBottom = 2243f;
        PortraitRewardLayout layout = PortraitBetweenMath.ComputePortraitRewardLayout(count, canvasW, canvasH, bannerBottom, safeBottom);
        var slots = PortraitBetweenMath.RewardSlots(count, 300f * layout.CardScale, 422f * layout.CardScale, layout.GapX, layout.GapY);

        // Selected card grows 1.25x on hover with a 312x434 outline (+6 shadow per side).
        float selectedHalfW = 162f * 1.25f * layout.CardScale;
        float selectedHalfH = 223f * 1.25f * layout.CardScale;
        float restHalfW = 150f * layout.CardScale;
        float restHalfH = 211f * layout.CardScale;

        for (int i = 0; i < slots.Count; i++)
        {
            float cx = canvasW * 0.5f + slots[i].CenterX;
            float cy = layout.BlockCentreY + slots[i].CenterY;
            var selectedRect = new UiRect(cx - selectedHalfW, cy - selectedHalfH, selectedHalfW * 2f, selectedHalfH * 2f);

            Assert.True(selectedRect.X >= 10f, $"Selected card {i} left {selectedRect.X} clipped screen.");
            Assert.True(selectedRect.Right <= canvasW - 10f, $"Selected card {i} right {selectedRect.Right} clipped screen.");
            Assert.True(selectedRect.Y > bannerBottom, $"Selected card {i} top {selectedRect.Y} hit banner {bannerBottom}.");
            Assert.True(selectedRect.Bottom < layout.AlternativesTopY, $"Selected card {i} bottom {selectedRect.Bottom} hit Skip/Choose {layout.AlternativesTopY}.");

            for (int j = 0; j < slots.Count; j++)
            {
                if (i == j) continue;
                float ox = canvasW * 0.5f + slots[j].CenterX;
                float oy = layout.BlockCentreY + slots[j].CenterY;
                var neighbor = new UiRect(ox - restHalfW, oy - restHalfH, restHalfW * 2f, restHalfH * 2f);
                Assert.False(selectedRect.Intersects(neighbor), $"Selected card {i} outline overlapped neighbor {j}.");
            }
        }

        // Dedicated tooltip band remains tall enough for both text tips and card hover tips (e.g. Shiv) between the cards and Skip/Choose.
        float cardsBottom = layout.BlockCentreY + slots[^1].CenterY + selectedHalfH;
        float bandHeight = layout.AlternativesTopY - cardsBottom;
        Assert.True(bandHeight >= 320f, $"Tooltip band {bandHeight:F1} too short for card hover tips.");
    }

    // The portrait shop's four rows in the panel's own units: two rows of cards, the relics and potions, the colorless cards.
    private const float ShopContentTop = 150f;
    private const float ShopContentHeight = 1103.55f;
    private const float ShopRowWidth = 3f * 195f + 2f * 12f;

    [Theory]
    [InlineData(505f)]
    [InlineData(605f)]
    public void PortraitShopFillsTheIPhone11ProScreenWithBiggerItems(float visualTop)
    {
        const float canvasHeight = 2338f;
        const float safeBottom = 2240f;
        PortraitShopLayout shop = PortraitBetweenMath.ComputePortraitShopLayout(
            1080f, canvasHeight, visualTop, safeBottom, 16f, ShopRowWidth, ShopContentTop, ShopContentHeight);

        Assert.True(shop.Scale >= 1.45f, $"Scale {shop.Scale:F2} leaves the items small.");
        Assert.True(shop.ContentVisualBottom <= safeBottom, $"Rows end at {shop.ContentVisualBottom:F0}, under the Home indicator.");
        Assert.True(shop.ContentVisualBottom >= safeBottom - 40f, $"Rows end at {shop.ContentVisualBottom:F0}, leaving the screen's bottom empty.");
        float rugBottom = visualTop + (shop.RequiredRugHeight - ShopContentTop) * shop.Scale;
        Assert.True(rugBottom >= canvasHeight - 0.5f, $"Rug ends at {rugBottom:F0}, above the canvas bottom.");
    }

    [Fact]
    public void PortraitShopOnATallScreenStopsAtTheWidth()
    {
        PortraitShopLayout shop = PortraitBetweenMath.ComputePortraitShopLayout(
            1080f, 3200f, 505f, 3100f, 16f, ShopRowWidth, ShopContentTop, ShopContentHeight);

        Assert.True(shop.Scale * ShopRowWidth <= 1080f - 2f * 16f + 0.01f);
        Assert.True(shop.ContentVisualBottom < 3100f - 16f);
        Assert.True(505f + (shop.RequiredRugHeight - ShopContentTop) * shop.Scale >= 3200f - 0.5f);
    }

    [Fact]
    public void PortraitShopOnAShortScreenKeepsTheSmallestScale()
    {
        PortraitShopLayout shop = PortraitBetweenMath.ComputePortraitShopLayout(
            1080f, 900f, 505f, 860f, 16f, ShopRowWidth, ShopContentTop, ShopContentHeight);

        Assert.Equal(0.5f, shop.Scale, 4);
        Assert.True(shop.RequiredRugHeight >= ShopContentTop + ShopContentHeight);
    }

    [Fact]
    public void PortraitGridFooterClearsHomeIndicatorViewUpgradesAndButtons()
    {
        const float canvasW = 1080f;
        const float canvasH = 2338f;
        const float safeBottom = 2240f; // 98u Home indicator inset on iPhone 11 Pro

        // Deck View / Upgrade Select (has ViewUpgrades + Back button).
        PortraitGridFooterLayout withUpgrades = PortraitBetweenMath.ComputePortraitGridFooter(
            canvasW, canvasH, safeBottom, hasViewUpgrades: true, hasPeek: false, hasLeftButton: true, hasRightButton: true);
        float viewUpgradesBottomY = canvasH - withUpgrades.ViewUpgradesBottomMargin;
        float viewUpgradesTopY = viewUpgradesBottomY - 127f;
        float backButtonBottomY = canvasH - 244f;
        Assert.True(viewUpgradesBottomY <= safeBottom - 8f, $"ViewUpgrades bottom {viewUpgradesBottomY} encroaches Home indicator {safeBottom}.");
        Assert.True(viewUpgradesTopY >= backButtonBottomY, $"ViewUpgrades top {viewUpgradesTopY} overlaps Back button {backButtonBottomY}.");
        float promptBottomY = canvasH - withUpgrades.BottomTextBottomMargin;
        Assert.True(promptBottomY <= viewUpgradesTopY - 12f, $"Bottom prompt {promptBottomY} overlaps ViewUpgrades {viewUpgradesTopY}.");
        Assert.True(withUpgrades.BottomTextLeft >= 176f && withUpgrades.BottomTextRight <= canvasW - 176f);

        // Combat Pile Select (has Peek + Confirm, no ViewUpgrades).
        PortraitGridFooterLayout combatGrid = PortraitBetweenMath.ComputePortraitGridFooter(
            canvasW, canvasH, safeBottom, hasViewUpgrades: false, hasPeek: true, hasLeftButton: false, hasRightButton: true);
        Assert.True(canvasH - combatGrid.BottomTextBottomMargin <= safeBottom - 12f);
        Assert.True(combatGrid.BottomTextLeft >= 180f, "Prompt must clear bottom-left PeekButton.");

        // Remove / Transform Select (no ViewUpgrades, no Peek).
        PortraitGridFooterLayout deckSelect = PortraitBetweenMath.ComputePortraitGridFooter(
            canvasW, canvasH, safeBottom, hasViewUpgrades: false, hasPeek: false, hasLeftButton: true, hasRightButton: true);
        Assert.True(canvasH - deckSelect.BottomTextBottomMargin <= safeBottom - 12f);
        Assert.True(deckSelect.BottomTextRight - deckSelect.BottomTextLeft >= 1000f);
    }

    [Fact]
    public void PortraitRewardsExtraHeightFitsSixRowsClearOfProceedAndSafeBottom()
    {
        const float canvasH = 2338f;
        const float safeBottom = 2240f;
        float extra = PortraitBetweenMath.ComputePortraitRewardsExtraHeight(canvasH, safeBottom);
        float maskHeight = 484f + extra;
        // 5 rows need 35 + 5*86 + 4*10 = 505; 6 rows need 601.
        Assert.True(maskHeight >= 601f, $"Mask height {maskHeight} should fit 6 reward rows unclipped.");
        float visualBottom = (canvasH * 0.5f - 304f + 400f) + (640f - 400f + extra) * 1.5f;
        Assert.True(visualBottom <= canvasH - 360f, $"Rewards bottom {visualBottom} encroaches ProceedButton.");
        Assert.True(visualBottom <= safeBottom - 16f);
    }

    [Theory]
    [InlineData(4, 2, 2)]
    [InlineData(5, 3, 2)]
    [InlineData(6, 3, 3)]
    public void RestSiteTwoRowWrapsFourPlusChoicesInsidePortraitWidth(int count, int topCount, int bottomCount)
    {
        PortraitRestSiteTwoRowLayout layout = PortraitBetweenMath.ComputeRestSiteTwoRowLayout(count, 1080f);
        Assert.Equal(count, layout.Positions.Count);
        Assert.True(layout.Scale >= 1.15f, $"2-row scale {layout.Scale:F2} should stay large for touch.");
        Assert.True(layout.ContainerWidth * layout.Scale <= 1080f - 40f);
        Assert.Equal(topCount, layout.Positions.Count(p => p.CenterY == 0f));
        Assert.Equal(bottomCount, layout.Positions.Count(p => p.CenterY > 0f));
        // Second row clears first row's button height (163) plus its 32u caption.
        Assert.True(layout.Positions[topCount].CenterY >= 163f + 32f);
    }

    [Theory]
    [InlineData(3, 672f)]
    [InlineData(3, 776f)]
    public void PortraitChooseBundleTwoOverOneFitsInsidePortraitCanvas(int count, float bannerBottom)
    {
        const float canvasW = 1080f;
        const float canvasH = 2338f;
        const float safeBottom = 2240f;
        PortraitRewardLayout layout = PortraitBetweenMath.ComputePortraitBundleLayout(count, canvasW, canvasH, bannerBottom, safeBottom);
        var slots = PortraitBetweenMath.RewardSlots(count, 400f * layout.CardScale, 560f * layout.CardScale, layout.GapX, layout.GapY);

        Assert.True(layout.CardScale >= 1.0f, $"Bundle 2-over-1 scale {layout.CardScale:F2} should stay readable.");
        float halfW = 200f * layout.CardScale;
        float halfH = 280f * layout.CardScale;
        foreach (GridSlot slot in slots)
        {
            float cx = canvasW * 0.5f + slot.CenterX;
            float cy = layout.BlockCentreY + slot.CenterY;
            Assert.True(cx - halfW >= 40f, $"Bundle left {cx - halfW} clipped screen.");
            Assert.True(cx + halfW <= canvasW - 40f, $"Bundle right {cx + halfW} clipped screen.");
            Assert.True(cy - halfH >= bannerBottom, $"Bundle top {cy - halfH} hit banner {bannerBottom}.");
            Assert.True(cy + halfH <= layout.AlternativesTopY, $"Bundle bottom {cy + halfH} hit Skip {layout.AlternativesTopY}.");
        }
        Assert.True(layout.AlternativesTopY + 127f <= safeBottom);
    }
}
