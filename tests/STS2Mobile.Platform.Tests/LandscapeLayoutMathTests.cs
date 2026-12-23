using STS2Mobile.Platform;

namespace STS2Mobile.Platform.Tests;

public sealed class LandscapeLayoutMathTests
{
    private static LandscapeSafeBounds Iphone11ProSafeArea() =>
        LandscapeLayoutMath.ComputeSafeBounds(
            canvasWidth: 2085f,
            canvasHeight: 1080f,
            displaySafeLeft: 0f,
            displaySafeTop: 0f,
            displaySafeRight: 2085f,
            displaySafeBottom: 1019.5f,
            sideInsetFraction: 44.0 / 812.0,
            fit: ScreenFit.SafeArea);

    private static LandscapeSafeBounds Iphone11ProFullScreen() =>
        LandscapeLayoutMath.ComputeSafeBounds(
            canvasWidth: 2338f,
            canvasHeight: 1080f,
            displaySafeLeft: 127f,
            displaySafeTop: 0f,
            displaySafeRight: 2211f,
            displaySafeBottom: 1019.5f,
            sideInsetFraction: 44.0 / 812.0,
            fit: ScreenFit.FullScreen);

    [Fact]
    public void SafeBounds_AppliesSideInsetsInFullScreenAndClearsHomeIndicatorInBoth()
    {
        LandscapeSafeBounds safe = Iphone11ProSafeArea();
        Assert.Equal(0f, safe.Left);
        Assert.Equal(2085f, safe.Right);
        Assert.Equal(0f, safe.Top);
        Assert.InRange(safe.Bottom, 1010f, 1022f);

        LandscapeSafeBounds full = Iphone11ProFullScreen();
        Assert.True(full.Left >= 127f);
        Assert.True(full.Right <= 2211f);
        Assert.Equal(0f, full.Top);
        Assert.InRange(full.Bottom, 1010f, 1022f);
    }

    [Theory]
    [InlineData(238, 1920)]
    [InlineData(0, 1682)]
    public void FullScreenKeepsTheClearEdgeOppositeASingleCameraInset(float left, float right)
    {
        var safe = LandscapeLayoutMath.ComputeSafeBounds(1920, 1320, left, 0, right, 1224, 84.0 / 678, ScreenFit.FullScreen);
        Assert.Equal(left, safe.Left);
        Assert.Equal(right, safe.Right);
    }

    [Fact]
    public void SafeBounds_CorrectsUnrotatedPortraitInsetsInLandscape()
    {
        // Programmatic rotation can leave UIView.safeAreaInsets at portrait (top=44 pt, bottom=34 pt),
        // which projects to displaySafeTop=126.7 and displaySafeBottom=982.1 on a 1080-tall canvas.
        LandscapeSafeBounds safe = LandscapeLayoutMath.ComputeSafeBounds(
            canvasWidth: 2085f,
            canvasHeight: 1080f,
            displaySafeLeft: 0f,
            displaySafeTop: 126.7f,
            displaySafeRight: 2085f,
            displaySafeBottom: 982.1f,
            sideInsetFraction: 44.0 / 812.0,
            fit: ScreenFit.SafeArea);
        Assert.Equal(0f, safe.Top);
        Assert.Equal(1080f - LandscapeLayoutMath.LandscapeHomeIndicatorInset, safe.Bottom);
        Assert.Equal(0f, safe.Left);
        Assert.Equal(2085f, safe.Right);

        LandscapeSafeBounds full = LandscapeLayoutMath.ComputeSafeBounds(
            canvasWidth: 2338f,
            canvasHeight: 1080f,
            displaySafeLeft: 0f,
            displaySafeTop: 126.7f,
            displaySafeRight: 2338f,
            displaySafeBottom: 982.1f,
            sideInsetFraction: 44.0 / 812.0,
            fit: ScreenFit.FullScreen);
        Assert.Equal(0f, full.Top);
        Assert.Equal(1080f - LandscapeLayoutMath.LandscapeHomeIndicatorInset, full.Bottom);
        Assert.True(full.Left >= 127f);
        Assert.True(full.Right <= 2211f);
    }

    private static (float CenterX, float CenterY, float HalfW, float HalfH) Drawn(LandscapeSafeBounds safe, PortraitCardSlot slot)
    {
        float rad = MathF.Abs(slot.AngleDegrees) * MathF.PI / 180f;
        float halfH = slot.Scale * (LandscapeLayoutMath.CardHeight * 0.5f * MathF.Cos(rad) +
                                    LandscapeLayoutMath.CardWidth * 0.5f * MathF.Sin(rad));
        return (safe.CanvasWidth * 0.5f + slot.LocalX, safe.CanvasHeight + slot.LocalY,
            PortraitCombatMath.HandSlotHalfExtent(slot.Scale, slot.AngleDegrees), halfH);
    }

    private static PortraitCardSlot Slot(LandscapeSafeBounds safe, int count, int index, int focused, bool tucked)
    {
        LandscapeCombatHudLayout hud = LandscapeLayoutMath.ComputeCombatHud(safe, hasStarCounter: false);
        return LandscapeLayoutMath.ComputeHandCardSlot(
            count, index, focused, playable: true, handDisabled: false, tucked,
            safe, hud.HandLeft, hud.HandRight, hud.HandBottomY);
    }

    [Theory]
    [InlineData(false, false, 5)]
    [InlineData(false, true, 8)]
    [InlineData(true, true, 5)]
    [InlineData(true, false, 10)]
    public void RestingFanUsesTheAvailableCentreAndClearsTheEndTurnTarget(bool fullScreen, bool stars, int count)
    {
        var safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();
        var hud = LandscapeLayoutMath.ComputeCombatHud(safe, stars);
        var cards = Enumerable.Range(0, count).Select(i => Drawn(safe, LandscapeLayoutMath.ComputeHandCardSlot(
            count, i, -1, true, false, true, safe, hud.HandLeft, hud.HandRight, hud.HandBottomY))).ToArray();
        Assert.True(cards[0].CenterX - cards[0].HalfW >= hud.HandLeft - 0.1f);
        Assert.True(cards[^1].CenterX + cards[^1].HalfW < hud.EndTurnTarget.X);
        Assert.True(hud.EndTurnTarget.Height >= safe.TouchTarget);
        Assert.True(hud.EndTurnTarget.Width > LandscapeLayoutMath.EndTurnWidth * hud.EndTurnScale);
        float center = (cards[0].CenterX + cards[^1].CenterX) * 0.5f;
        float rightSpace = hud.HandRight - cards[^1].CenterX - cards[^1].HalfW;
        Assert.True(Math.Abs(center - safe.CenterX) < 0.1f || rightSpace < 0.1f);
        float drop = cards[0].CenterY - cards[count / 2].CenterY;
        Assert.InRange(drop, count == 5 ? 32f : 40f, 50f);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(10)]
    public void ADeepBottomInsetLeavesEveryTuckedCardTouchableBelowTheRaisedCard(int count)
    {
        var safe = new LandscapeSafeBounds(0, 0, 1680, 1424, 1680, 1536, ShortEdgePoints: 466f);
        var raised = Drawn(safe, LandscapeLayoutMath.ComputeReadingCardSlot(count, 0, safe, []));
        var hud = LandscapeLayoutMath.ComputeCombatHud(safe, hasStarCounter: false);
        for (int i = 0; i < count; i++)
        {
            var slot = LandscapeLayoutMath.ComputeHandCardSlot(count, i, -1, false, false, true,
                safe, hud.HandLeft, hud.HandRight, hud.HandBottomY);
            var card = Drawn(safe, slot);
            float tilt = Math.Abs(slot.AngleDegrees) * MathF.PI / 180f;
            float lowerCorner = card.CenterY - card.HalfH + slot.Scale * LandscapeLayoutMath.CardWidth * MathF.Sin(tilt);
            Assert.True(lowerCorner <= safe.Bottom - safe.TouchTarget + 0.01f);
            Assert.True(card.CenterY + card.HalfH > safe.CanvasHeight);
            Assert.True(raised.CenterY + raised.HalfH < card.CenterY - card.HalfH);
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 5)]
    [InlineData(false, 8)]
    [InlineData(false, 10)]
    [InlineData(true, 1)]
    [InlineData(true, 5)]
    [InlineData(true, 8)]
    [InlineData(true, 10)]
    public void TuckedHand_ShowsEachCardTopAboveTheHomeIndicatorAndLeavesAFingerWideStrip(bool fullScreen, int count)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();

        for (int i = 0; i < count; i++)
        {
            PortraitCardSlot slot = Slot(safe, count, i, focused: -1, tucked: true);
            var (centerX, centerY, halfW, halfH) = Drawn(safe, slot);
            float cardHeight = LandscapeLayoutMath.CardHeight * slot.Scale;

            Assert.True(centerX - halfW >= safe.Left, $"Card {i}/{count} clipped left: {centerX - halfW} < {safe.Left}");
            Assert.True(centerX + halfW <= safe.Right, $"Card {i}/{count} clipped right: {centerX + halfW} > {safe.Right}");
            Assert.True(centerY + halfH > safe.CanvasHeight, $"Card {i}/{count} is not tucked: bottom {centerY + halfH}");
            // The cost, title and art (the top half) show, and clear the Home indicator by more than a touch target.
            Assert.True(centerY - halfH + cardHeight * 0.5f <= safe.CanvasHeight, $"Card {i}/{count} shows less than half");
            Assert.True(centerY - halfH <= safe.Bottom - LandscapeLayoutMath.MinTarget, $"Card {i}/{count} top {centerY - halfH} too low");

            if (i == 0) continue;
            PortraitCardSlot previous = Slot(safe, count, i - 1, focused: -1, tucked: true);
            Assert.True(slot.LocalX - previous.LocalX >= LandscapeLayoutMath.MinTarget,
                $"Card {i - 1}/{count} shows a strip of {slot.LocalX - previous.LocalX}, under 44 points");
        }
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(false, 8)]
    [InlineData(true, 5)]
    [InlineData(true, 8)]
    public void ReadingCard_StandsOnTheTuckedStripsBelowTheTopBarAtReadingSize(bool fullScreen, int count)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();

        for (int i = 0; i < count; i++)
        {
            PortraitCardSlot raised = Slot(safe, count, i, focused: i, tucked: true);
            PortraitCardSlot reading = LandscapeLayoutMath.ComputeReadingCardSlot(count, raised.LocalX, safe, []);
            var (centerX, centerY, halfW, halfH) = Drawn(safe, reading);

            Assert.Equal(LandscapeLayoutMath.ReadingCardScale, reading.Scale);
            Assert.True(centerY - halfH >= LandscapeLayoutMath.TopBarBgBottom, $"Card {i}/{count} reaches the top bar: {centerY - halfH}");
            Assert.True(centerX - halfW >= safe.Left && centerX + halfW <= safe.Right, $"Card {i}/{count} leaves the safe area");
            for (int j = 0; j < count; j++)
            {
                if (j == i) continue;
                var strip = Drawn(safe, Slot(safe, count, j, focused: -1, tucked: true));
                Assert.True(centerY + halfH <= strip.CenterY - strip.HalfH,
                    $"Card {i}/{count} covers the strip of card {j}: bottom {centerY + halfH}, strip top {strip.CenterY - strip.HalfH}");
            }
        }
    }

    [Fact]
    public void ReadingCard_MovesToTheNearestPlaceClearOfEveryIntent()
    {
        LandscapeSafeBounds safe = Iphone11ProSafeArea();
        PortraitCardSlot raised = Slot(safe, 5, 3, focused: 3, tucked: true);
        float wanted = Drawn(safe, LandscapeLayoutMath.ComputeReadingCardSlot(5, raised.LocalX, safe, [])).CenterX;
        UiRect[] intents = [new(wanted - 20f, 480f, 90f, 80f), new(wanted + 300f, 480f, 90f, 80f)];

        var reading = LandscapeLayoutMath.ComputeReadingCardSlot(5, raised.LocalX, safe, intents);
        var (centerX, centerY, _, halfH) = Drawn(safe, reading);
        float left = centerX - (LandscapeLayoutMath.CardWidth * 0.5f + PortraitCombatMath.ReadingCardCostBadgeOverhang) * reading.Scale;
        float right = centerX + LandscapeLayoutMath.CardWidth * 0.5f * reading.Scale;

        foreach (UiRect r in intents)
            Assert.True(right <= r.X || left >= r.Right || centerY + halfH <= r.Y || centerY - halfH >= r.Bottom,
                $"Card {left}..{right} covers the intent at {r.X}..{r.Right}");
        Assert.True(centerX < wanted, "The nearer clear place is to the left of the first intent.");
    }

    [Theory]
    [InlineData(375f, 5, 0)]
    [InlineData(402f, 8, 7)]
    public void ReadableRulesFitBetweenHealthAndIntent(float points, int count, int tapped)
    {
        var safe = Iphone11ProSafeArea() with { ShortEdgePoints = points };
        var bar = new UiRect(438f, 745f, 264f, 40f);
        var intent = new UiRect(1240f, 480f, 110f, 84f);
        var raised = Slot(safe, count, tapped, tapped, true);
        var card = LandscapeLayoutMath.ComputeReadingCardSlot(count, raised.LocalX, safe, [intent], [bar]);
        float width = LandscapeLayoutMath.CardWidth * card.Scale;
        float height = LandscapeLayoutMath.CardHeight * card.Scale;
        var bounds = new UiRect(safe.CanvasWidth * 0.5f + card.LocalX - width * 0.5f,
            safe.CanvasHeight + card.LocalY - height * 0.5f, width, height);
        Assert.True(21f * card.Scale / safe.EffectiveUnitsPerPoint >= 11f);
        Assert.False(bounds.Intersects(bar));
        Assert.False(bounds.Intersects(intent));
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 10)]
    public void UntuckedHand_StaysWholeAboveTheHomeIndicator(bool fullScreen, int count)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();
        for (int i = 0; i < count; i++)
        {
            var (centerX, centerY, halfW, halfH) = Drawn(safe, Slot(safe, count, i, focused: -1, tucked: false));
            Assert.True(centerX - halfW >= safe.Left && centerX + halfW <= safe.Right, $"Card {i}/{count} clipped at a side");
            Assert.True(centerY + halfH <= safe.Bottom, $"Card {i}/{count} touched Home indicator: {centerY + halfH} > {safe.Bottom}");
        }
    }

    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(5, 2, true)]
    [InlineData(10, 9, true)]
    [InlineData(5, 2, false)]
    public void FocusedLandscapeHandCard_RisesUprightAndWholeInsideSafeBounds(int count, int focusedIndex, bool tucked)
    {
        LandscapeSafeBounds safe = Iphone11ProSafeArea();
        PortraitCardSlot resting = Slot(safe, count, focusedIndex, focused: -1, tucked);
        PortraitCardSlot raised = Slot(safe, count, focusedIndex, focusedIndex, tucked);

        Assert.Equal(0f, raised.AngleDegrees);
        Assert.True(raised.Scale > resting.Scale + 0.05f);
        Assert.True(raised.LocalY < resting.LocalY - 30f);

        var (centerX, centerY, halfW, halfH) = Drawn(safe, raised);
        Assert.True(centerX - halfW >= safe.Left);
        Assert.True(centerX + halfW <= safe.Right);
        Assert.True(centerY + halfH <= safe.Bottom, $"Raised card bottom {centerY + halfH} past {safe.Bottom}");
        Assert.True(centerY - halfH >= LandscapeLayoutMath.RelicBandBottom, $"Raised card top {centerY - halfH} under the relics");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CombatHud_StaysInsideSafeBoundsAndMeetsPhoneTargetSizes(bool fullScreen)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();
        LandscapeCombatHudLayout hud = LandscapeLayoutMath.ComputeCombatHud(safe, hasStarCounter: true);

        float pileVisHalf = LandscapeLayoutMath.PileButtonSize * 0.5f * hud.PileScale;
        float drawLeft = hud.DrawShowX + 40f - pileVisHalf;
        float drawBottom = hud.DrawShowY + 40f + pileVisHalf;
        float discardRight = hud.DiscardShowX + 40f + pileVisHalf;
        float discardBottom = hud.DiscardShowY + 40f + pileVisHalf;

        Assert.True(drawLeft >= safe.Left);
        Assert.True(drawBottom <= safe.Bottom);
        Assert.True(discardRight <= safe.Right);
        Assert.True(discardBottom <= safe.Bottom);

        float starSize = LandscapeLayoutMath.StarSize * hud.StarScale;
        Assert.True(hud.StarX >= hud.EnergyX + LandscapeLayoutMath.EnergySize);
        Assert.True(hud.StarX + starSize < hud.HandLeft);
        Assert.True(hud.StarY + starSize < hud.DrawShowY + 40f - pileVisHalf);

        float endVisHalfW = LandscapeLayoutMath.EndTurnWidth * 0.5f * hud.EndTurnScale;
        float endVisHalfH = LandscapeLayoutMath.EndTurnHeight * 0.5f * hud.EndTurnScale;
        float endRight = hud.EndTurnShowX + 110f + endVisHalfW;
        float endBottom = hud.EndTurnShowY + 45f + endVisHalfH;
        float discardTop = hud.DiscardShowY + 40f - pileVisHalf;

        Assert.True(endRight <= safe.Right);
        Assert.True(endBottom < discardTop);
        Assert.InRange(hud.EndTurnScale, 1.0f, 1.20f);
        Assert.True(hud.HandLeft < hud.HandRight);

        // Multiplayer Ping button stays clear of HandRight, Exhaust, EndTurn, relics, and safe right edge.
        float exhaustTop = hud.ExhaustShowY + 40f - pileVisHalf;
        Assert.True(hud.PingShowX >= hud.HandRight, $"PingShowX {hud.PingShowX} overlaps HandRight {hud.HandRight}");
        Assert.True(hud.PingShowX + 150f <= safe.Right, $"Ping right {hud.PingShowX + 150f} exceeds safe.Right {safe.Right}");
        Assert.True(hud.PingShowY >= LandscapeLayoutMath.RelicBandBottom + 16f);
        Assert.True(hud.PingShowY + 70f + 28.5f <= exhaustTop, $"Ping hit pad overlaps Exhaust top {exhaustTop}");
    }

    [Fact]
    public void EventTextOffsetTop_ComputesFromBaselineAndClampsBelowTopBand()
    {
        // Fits at baseline: stays at baseline.
        float fits = LandscapeLayoutMath.ComputeEventTextOffsetTop(
            initialOffsetTop: 260f, originY: 0f, scaleY: 1f, contentHeight: 600f, topBand: 204f, safeBottom: 1036f);
        Assert.Equal(260f, fits);

        // Tall event overflows bottom: lifts from baseline but never crosses above topBand + 14.
        float tall = LandscapeLayoutMath.ComputeEventTextOffsetTop(
            initialOffsetTop: 260f, originY: 0f, scaleY: 1f, contentHeight: 900f, topBand: 204f, safeBottom: 1036f);
        Assert.Equal(218f, tall);

        // Repeated per-frame evaluation produces the exact same OffsetTop (no cumulative drift).
        float nextFrame = LandscapeLayoutMath.ComputeEventTextOffsetTop(
            initialOffsetTop: 260f, originY: 0f, scaleY: 1f, contentHeight: 900f, topBand: 204f, safeBottom: 1036f);
        Assert.Equal(tall, nextFrame);

        // When a subsequent event page is shorter, OffsetTop returns to the baseline.
        float shorter = LandscapeLayoutMath.ComputeEventTextOffsetTop(
            initialOffsetTop: 260f, originY: 0f, scaleY: 1f, contentHeight: 400f, topBand: 204f, safeBottom: 1036f);
        Assert.Equal(260f, shorter);

        // Higher topBand (2-row relic strip) pushes OffsetTop below topBand + 14.
        float twoRowRelics = LandscapeLayoutMath.ComputeEventTextOffsetTop(
            initialOffsetTop: 260f, originY: 0f, scaleY: 1f, contentHeight: 400f, topBand: 300f, safeBottom: 1036f);
        Assert.Equal(314f, twoRowRelics);
    }

    [Fact]
    public void EventTextOverflow_MeasuresPastTheSafeBottomInLocalUnits()
    {
        Assert.Equal(0f, LandscapeLayoutMath.ComputeEventTextOverflow(0f, 1f, 218f, 700f, 1022f));
        Assert.Equal(142f, LandscapeLayoutMath.ComputeEventTextOverflow(0f, 1f, 218f, 926f, 1022f));
        Assert.Equal(71f, LandscapeLayoutMath.ComputeEventTextOverflow(0f, 2f, 109f, 463f, 1022f));
    }

    [Fact]
    public void EventTextFit_WidensThenShrinksToReadableThenScrolls()
    {
        var start = new EventTextFit(Wide: false, FontSize: 36, ScrollHeight: 0f);
        Assert.Equal(start, LandscapeLayoutMath.NextEventTextFit(start, overflow: 0f, descriptionHeight: 500f));

        EventTextFit wide = LandscapeLayoutMath.NextEventTextFit(start, overflow: 90f, descriptionHeight: 500f);
        Assert.Equal(start with { Wide = true }, wide);

        // A few units past the margin use the margin; the same text drawn larger passes it by more and still shrinks.
        Assert.Equal(wide, LandscapeLayoutMath.NextEventTextFit(wide, overflow: 13f, descriptionHeight: 500f));
        Assert.Equal(34, LandscapeLayoutMath.NextEventTextFit(wide, overflow: 15f, descriptionHeight: 500f, scaleY: 1.5f).FontSize);

        EventTextFit smaller = LandscapeLayoutMath.NextEventTextFit(wide, overflow: 90f, descriptionHeight: 500f);
        Assert.Equal(34, smaller.FontSize);
        EventTextFit smallest = LandscapeLayoutMath.NextEventTextFit(smaller, overflow: 89f, descriptionHeight: 480f);
        Assert.Equal(LandscapeLayoutMath.EventDescriptionMinFontSize, smallest.FontSize);
        Assert.False(smallest.Scrolls);

        EventTextFit scrolls = LandscapeLayoutMath.NextEventTextFit(smallest, overflow: 89f, descriptionHeight: 460f);
        Assert.Equal(LandscapeLayoutMath.EventDescriptionMinFontSize, scrolls.FontSize);
        Assert.Equal(371f, scrolls.ScrollHeight);
        Assert.Equal(scrolls, LandscapeLayoutMath.NextEventTextFit(scrolls, overflow: 0f, descriptionHeight: 371f));

        // Rows added after the description took its height shorten it again, never below the four-line floor.
        Assert.Equal(300f, LandscapeLayoutMath.NextEventTextFit(scrolls, overflow: 71f, descriptionHeight: 371f).ScrollHeight);
        Assert.Equal(LandscapeLayoutMath.EventDescriptionMinScrollHeight,
            LandscapeLayoutMath.NextEventTextFit(scrolls, overflow: 900f, descriptionHeight: 371f).ScrollHeight);
    }

    [Fact]
    public void CombatStageLift_PreservesRelicClearanceForTallBosses()
    {
        float roomy = LandscapeLayoutMath.ComputeCombatStageLift(460f, LandscapeLayoutMath.RelicBandBottom);
        Assert.True(roomy > 0f && 460f - roomy >= LandscapeLayoutMath.RelicBandBottom + 18f);
        Assert.Equal(40f, LandscapeLayoutMath.ComputeCombatStageLift(460f, LandscapeLayoutMath.RelicBandBottom, desiredLift: 40f));
        float tight = LandscapeLayoutMath.ComputeCombatStageLift(250f, LandscapeLayoutMath.RelicBandBottom);
        Assert.True(tight >= 0f && 250f - tight >= LandscapeLayoutMath.RelicBandBottom + 18f);
        Assert.Equal(0f, LandscapeLayoutMath.ComputeCombatStageLift(190f, LandscapeLayoutMath.RelicBandBottom));

        // HP-bar-aware lift lifts only as far as needed to clear the hand top + clearance, capped by headroom.
        Assert.Equal(0f, LandscapeLayoutMath.ComputeCombatStageLiftForHand(
            lowestHealthBarBottomY: 640f, handTopY: 700f, highestIntentTopY: 420f, relicsBottomY: LandscapeLayoutMath.RelicBandBottom));
        float lift = LandscapeLayoutMath.ComputeCombatStageLiftForHand(
            lowestHealthBarBottomY: 740f, handTopY: 690f, highestIntentTopY: 420f, relicsBottomY: LandscapeLayoutMath.RelicBandBottom, hpClearance: 24f);
        Assert.Equal(74f, lift);

        // Below a tucked hand the stage comes down into the freed space, keeping the bars clear of the cards.
        Assert.Equal(-84f, LandscapeLayoutMath.ComputeCombatStageLiftForHand(
            lowestHealthBarBottomY: 663f, handTopY: 837f, highestIntentTopY: 420f, relicsBottomY: LandscapeLayoutMath.RelicBandBottom,
            hpClearance: 26f, restingGap: 90f, maxDrop: 110f));
        Assert.Equal(-110f, LandscapeLayoutMath.ComputeCombatStageLiftForHand(
            lowestHealthBarBottomY: 500f, handTopY: 837f, highestIntentTopY: 300f, relicsBottomY: LandscapeLayoutMath.RelicBandBottom,
            hpClearance: 26f, restingGap: 90f, maxDrop: 110f));
        Assert.Equal(0f, LandscapeLayoutMath.ComputeCombatStageLiftForHand(
            lowestHealthBarBottomY: 760f, handTopY: 837f, highestIntentTopY: 420f, relicsBottomY: LandscapeLayoutMath.RelicBandBottom,
            hpClearance: 26f, restingGap: 90f, maxDrop: 110f));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StageClearOfEndTurn_SlidesEnemiesLeftThenLiftsWhatTheSlideCannot(bool fullScreen)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();
        UiRect endTurn = LandscapeLayoutMath.ComputeCombatHud(safe, hasStarCounter: false).EndTurnTarget;
        Assert.True(endTurn.Right <= safe.Right && endTurn.Bottom <= safe.Bottom);

        static bool Clear(UiRect part, UiRect button, float shift, float lift) =>
            part.Right - shift <= button.X - 24f || part.Bottom - lift <= button.Y - 24f;

        // A health bar reaching under End Turn's left edge: the enemies slide left until it clears, with no lift.
        UiRect bar = new(endTurn.X - 60f, endTurn.Y + 10f, 140f, 20f);
        UiRect intent = new(bar.X + 40f, bar.Y - 150f, 60f, 60f);
        (float shift, float lift) = LandscapeLayoutMath.ComputeStageClearOfEndTurn([bar, intent], endTurn, allyRight: 600f, clearance: 24f, allyGap: 60f, safe.Right);
        Assert.Equal(0f, lift);
        Assert.True(Clear(bar, endTurn, shift, lift));
        Assert.Equal(bar.Right - (endTurn.X - 24f), shift, 0.01f);

        // Parts above End Turn, or left of it, move nothing.
        UiRect high = bar with { Y = endTurn.Y - 60f };
        Assert.Equal((0f, 0f), LandscapeLayoutMath.ComputeStageClearOfEndTurn([high], endTurn, 600f, 24f, 60f, safe.Right));

        // A formation that already reaches the player slides only as far as the gap allows, and the stage lifts the rest.
        UiRect wideLeft = new(700f, bar.Y, 140f, 20f);
        (shift, lift) = LandscapeLayoutMath.ComputeStageClearOfEndTurn([wideLeft, bar], endTurn, 600f, 24f, 60f, safe.Right);
        Assert.Equal(40f, shift, 0.01f);
        Assert.True(lift > 0f);
        Assert.True(Clear(bar, endTurn, shift, lift));
    }

    [Fact]
    public void HealthBarsAboveEndTurnStayInsideTheRightEdge()
    {
        var endTurn = new UiRect(1370, 1200, 300, 128);
        var health = new UiRect(1538, 947, 180, 35);
        var intent = new UiRect(780, 716, 80, 110);
        var (shift, lift) = LandscapeLayoutMath.ComputeStageClearOfEndTurn([health, intent], endTurn, 600, 28, 60, 1680);
        Assert.True(health.Right - shift <= 1680 - 28);
        Assert.True(intent.X - shift >= 660);
        Assert.Equal(0, lift);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TopBarAndMapLegend_StayInsideSafeBounds(bool fullScreen)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();
        LandscapeTopBarMetrics topBar = LandscapeLayoutMath.ComputeTopBar(safe, potionCount: 5, hasTimer: true);

        Assert.True(topBar.LeftOffset >= safe.Left);
        Assert.True(topBar.ButtonWidth >= 100f);
        Assert.True(topBar.PotionSlotSize >= 70f);
        Assert.True(topBar.RightWidth >= 3f * topBar.ButtonWidth + 8f + 132f);

        LandscapeMapLegendMetrics legend = LandscapeLayoutMath.ComputeMapLegend(safe, topBar.BarHeight, 260f, 450f);
        Assert.True(legend.PillX >= safe.Left);
        Assert.True(legend.PillX + legend.PillWidth <= safe.Right);
        Assert.True(legend.DrawerScale >= 1.2f);
        Assert.True(legend.DrawerX + 260f * legend.DrawerScale <= safe.Right);
        float pillCenter = legend.PillY + legend.PillHeight * 0.5f;
        Assert.True(pillCenter - safe.TouchTarget * 0.5f >= topBar.BarHeight);
        Assert.True(pillCenter + safe.TouchTarget * 0.5f <= legend.DrawerY);
        float legendBottom = LandscapeLayoutMath.MapLegendBottom(safe);
        Assert.True(legendBottom + 12f <= safe.Bottom - 12f - safe.TouchTarget);
        Assert.True(legend.DrawerY + 450f * legend.DrawerScale <= legendBottom + 0.01f);

        float rowHeight = LandscapeLayoutMath.ComputeMapLegendRowHeight(legend, 450f, 48f, rows: 6, legendBottom, safe.TouchTarget);
        Assert.True(rowHeight > 48f && rowHeight * legend.DrawerScale <= safe.TouchTarget + 0.01f);
        Assert.True(legend.DrawerY + (450f + 6f * (rowHeight - 48f)) * legend.DrawerScale <= legendBottom - 10f + 0.01f);
    }

    [Fact]
    public void GameOverTarget_ExtendsUpwardAtTheHomeIndicator()
    {
        var pad = LandscapeLayoutMath.ComputeHitPadGrowth(260, 58, 1, 1, 127, 127, 984, false, bottomLimit: 1070);
        Assert.Equal(127, 58 + pad.Top + pad.Bottom);
        Assert.Equal(1070, 984 + 58 + pad.Bottom);
    }

    [Theory]
    [InlineData(209, 1471, 1070)]
    [InlineData(0, 1680, 1424)]
    public void HostModes_CenterProportionallyAboveBackOnNarrowScreens(float left, float right, float bottom)
    {
        var safe = new LandscapeSafeBounds(left, 0, right, bottom, 1680, bottom + 84);
        var row = LandscapeLayoutMath.ComputeModeSubmenuLayout(safe, 5 * 362, 705);
        Assert.True(row.Scale >= 0.64f);
        Assert.True(row.VisualLeft >= left + 35.5f);
        Assert.True(row.VisualRight <= right - 35.5f);
        Assert.InRange(row.VisualTop, 35.5f, bottom - 131.5f);
        Assert.InRange(row.VisualBottom, row.VisualTop + 300, bottom - 131.5f);
    }

    [Fact]
    public void HitPadGrowth_ClampsTopBarPadsAtZeroAndMapsIntoContainerChildSpace()
    {
        // Top-bar button at y=0 shifts all vertical growth downward so the hit pad never enters y < 0.
        HitPadGrowth topBarBtn = LandscapeLayoutMath.ComputeHitPadGrowth(
            localWidth: 127f, localHeight: 104f, scaleX: 1f, scaleY: 1f,
            minCanvasWidth: 127f, minCanvasHeight: 127f, canvasTopY: 0f, clampTopToZero: true);
        Assert.Equal(0f, topBarBtn.Left);
        Assert.Equal(0f, topBarBtn.Right);
        Assert.Equal(0f, topBarBtn.Top);
        Assert.Equal(23f, topBarBtn.Bottom);

        // Near-top portrait button at y=8 grows 8 upward (to y=0) and puts the rest downward.
        HitPadGrowth nearTop = LandscapeLayoutMath.ComputeHitPadGrowth(
            localWidth: 88f, localHeight: 88f, scaleX: 1f, scaleY: 1f,
            minCanvasWidth: 127f, minCanvasHeight: 127f, canvasTopY: 8f, clampTopToZero: true);
        Assert.Equal(8f, nearTop.Top);
        Assert.Equal(31f, nearTop.Bottom);
        Assert.Equal(19.5f, nearTop.Left);

        // A relic just under the bar stops 4 units above itself and grows the rest downward.
        HitPadGrowth relic = LandscapeLayoutMath.ComputeHitPadGrowth(
            localWidth: 88f, localHeight: 88f, scaleX: 1f, scaleY: 1f,
            minCanvasWidth: 127f, minCanvasHeight: 127f, canvasTopY: 112f, clampTopToZero: true, topLimit: 108f);
        Assert.Equal(4f, relic.Top);
        Assert.Equal(35f, relic.Bottom);

        // Unclamped settings button stays symmetric even when scrolled near or past top.
        HitPadGrowth settingsBtn = LandscapeLayoutMath.ComputeHitPadGrowth(
            localWidth: 200f, localHeight: 70f, scaleX: 1.25f, scaleY: 1.25f,
            minCanvasWidth: 127f, minCanvasHeight: 127f, canvasTopY: -50f, clampTopToZero: false);
        Assert.Equal(0f, settingsBtn.Left);
        Assert.Equal(settingsBtn.Top, settingsBtn.Bottom, 3);
        Assert.Equal(127f, (70f + settingsBtn.Top + settingsBtn.Bottom) * 1.25f, 2);

        // MarginContainer -> centred 64x64 Icon maps full 127x127 target rect into Icon local space.
        var desired = new LocalRect(0f, 0f, 127f, 127f);
        ControlTransformStep[] marginToIcon = [new ControlTransformStep(31f, 20f, 32f, 32f, 1f, 1f)];
        Assert.True(LandscapeLayoutMath.TryMapRectToDescendantSpace(desired, marginToIcon, out LocalRect inIcon));
        Assert.Equal(-31f, inIcon.Left, 3);
        Assert.Equal(-20f, inIcon.Top, 3);
        Assert.Equal(96f, inIcon.Right, 3);
        Assert.Equal(107f, inIcon.Bottom, 3);

        // Multi-hop scaled container -> child mapping preserves exact outer bounds.
        ControlTransformStep[] multiHop =
        [
            new ControlTransformStep(10f, 5f, 0f, 0f, 1f, 1f),
            new ControlTransformStep(20f, 10f, 16f, 16f, 2f, 2f),
        ];
        Assert.True(LandscapeLayoutMath.TryMapRectToDescendantSpace(new LocalRect(10f, 5f, 110f, 85f), multiHop, out LocalRect nested));
        Assert.Equal(50f, nested.Right - nested.Left, 3);
        Assert.Equal(40f, nested.Bottom - nested.Top, 3);
    }

    [Fact]
    public void MapNodeHitHalf_NeverOverlapsNeighboursOrObstacles()
    {
        var rooms = new (float X, float Y)[] { (100f, 100f), (190f, 100f), (500f, 500f) };
        var obstacles = new (float Left, float Top, float Right, float Bottom)[] { (450f, 400f, 550f, 460f) };

        float half0 = LandscapeLayoutMath.ComputeMapNodeHitHalf(rooms[0], rooms, 0, obstacles);
        float half1 = LandscapeLayoutMath.ComputeMapNodeHitHalf(rooms[1], rooms, 1, obstacles);
        float half2 = LandscapeLayoutMath.ComputeMapNodeHitHalf(rooms[2], rooms, 2, obstacles);

        Assert.Equal(45f, half0);
        Assert.Equal(45f, half1);
        Assert.Equal(40f, half2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BetweenAndMenuMetrics_StayInsideSafeBounds(bool fullScreen)
    {
        LandscapeSafeBounds safe = fullScreen ? Iphone11ProFullScreen() : Iphone11ProSafeArea();

        LandscapeShopMetrics shop = LandscapeLayoutMath.ComputeShopLayout(
            safe, panelWidth: 1747f, contentLeft: 210f, contentRight: 1580f, contentTop: 150f, contentHeight: 660f,
            openY: 80f, topBand: LandscapeLayoutMath.RelicBandBottom);
        Assert.True(shop.Scale > 1.0f);
        float shopLeft = safe.CanvasWidth * 0.5f + shop.OffsetLeft + shop.PivotX + (210f - shop.PivotX) * shop.Scale;
        Assert.True(shopLeft >= safe.Left + LandscapeLayoutMath.ShopDetailColumnWidth(safe) - 1f);
        Assert.True(shopLeft + 1370f * shop.Scale <= safe.Right);
        Assert.True(shop.BackButtonX >= safe.Left);
        Assert.True(shop.BackButtonY < safe.Bottom);

        float rewardsScale = LandscapeLayoutMath.ComputeRewardsScale(safe, 652f, 650f, LandscapeLayoutMath.RelicBandBottom);
        Assert.True(rewardsScale >= 1.10f);

        LandscapeGridMetrics deckGrid = LandscapeLayoutMath.ComputeCardGrid(safe, LandscapeLayoutMath.RelicBandBottom, 64f, hasSorting: true);
        Assert.True(deckGrid.Left >= safe.Left + 180f);
        Assert.True(deckGrid.Left + deckGrid.VirtualWidth * deckGrid.Scale <= safe.Right + 0.5f);
        float sortVisualTop = deckGrid.Top + deckGrid.SortRowTop * deckGrid.Scale;
        Assert.InRange(sortVisualTop, LandscapeLayoutMath.RelicBandBottom - 2f, LandscapeLayoutMath.RelicBandBottom + 8f);
        Assert.True(deckGrid.Top + deckGrid.VirtualHeight * deckGrid.Scale >= safe.Bottom - 68f);

        // Two-row relic strip pushes both sorting and non-sorting grids clear of active relicsBottomY.
        LandscapeGridMetrics twoRowDeck = LandscapeLayoutMath.ComputeCardGrid(safe, topBand: 300f, footerHeight: 64f, hasSorting: true);
        Assert.True(twoRowDeck.Top + twoRowDeck.SortRowTop * twoRowDeck.Scale >= 299.5f);
        LandscapeGridMetrics twoRowPile = LandscapeLayoutMath.ComputeCardGrid(safe, topBand: 300f, footerHeight: 64f, hasSorting: false);
        Assert.True(twoRowPile.Top >= 304f);

        LandscapeGridMetrics pileGrid = LandscapeLayoutMath.ComputeCardGrid(safe, LandscapeLayoutMath.RelicBandBottom, 64f, hasSorting: false);
        Assert.True(pileGrid.Left >= safe.Left + 180f);
        Assert.True(pileGrid.Top >= LandscapeLayoutMath.RelicBandBottom);
        Assert.True(pileGrid.Top + pileGrid.VirtualHeight * pileGrid.Scale >= safe.Bottom - 68f);

        // Landscape Shop Buy docks inside the reserved left column for both cards and relics/potions/removal.
        float detailReserve = LandscapeLayoutMath.ShopDetailColumnWidth(safe);
        Assert.True(detailReserve + 1370f < safe.Width);
        LandscapeShopBuyDock cardDock = LandscapeLayoutMath.ComputeShopBuyDock(
            safe.Left, safe.Top, safe.Width, safe.Bottom, buttonWidth: 360f, buttonHeight: LandscapeLayoutMath.MinTarget,
            backTopY: safe.Bottom - 116f, hasCardDetail: true);
        Assert.NotNull(cardDock.DetailRect);
        Assert.True(cardDock.DetailRect.Value.Width >= 359f * safe.ReadableFontUnits / 22f);
        Assert.True(cardDock.BuyRect.X >= safe.Left);
        Assert.True(cardDock.BuyRect.Right <= safe.Left + detailReserve);
        Assert.True(cardDock.BuyRect.Bottom <= safe.Bottom - 116f - 16f + 0.5f);
        Assert.True(cardDock.BuyRect.Y >= cardDock.DetailRect!.Value.Bottom + 11.5f);

        LandscapeShopBuyDock relicDock = LandscapeLayoutMath.ComputeShopBuyDock(
            safe.Left, safe.Top, safe.Width, safe.Bottom, buttonWidth: 480f, buttonHeight: LandscapeLayoutMath.MinTarget,
            backTopY: safe.Bottom - 116f, hasCardDetail: false);
        Assert.Null(relicDock.DetailRect);
        Assert.Equal(cardDock.BuyRect.Y, relicDock.BuyRect.Y);
        Assert.True(relicDock.BuyRect.X >= safe.Left);
        Assert.True(relicDock.BuyRect.Right <= safe.Left + detailReserve);
        Assert.True(relicDock.BuyRect.Bottom <= safe.Bottom - 116f - 16f + 0.5f);
        Assert.True(relicDock.BuyRect.Y >= LandscapeLayoutMath.RelicBandBottom + 200f);

        LandscapeSettingsMetrics settings = LandscapeLayoutMath.ComputeSettings(safe, inRun: true);
        Assert.True(settings.TabsLeft >= safe.Left);
        Assert.True(settings.TabsLeft + settings.TabsWidth <= safe.Right + 0.5f);
        Assert.True(settings.PanelLeft >= safe.Left + LandscapeLayoutMath.SettingsSideMargin - 0.5f);
        Assert.True(settings.ScrollbarLeft <= safe.Right);

        // A narrower canvas still keeps the side margin, where the Back button sits, clear of the panels.
        var narrow = new LandscapeSafeBounds(0f, 0f, 1600f, 1036f, 1600f, 1080f);
        LandscapeSettingsMetrics narrowSettings = LandscapeLayoutMath.ComputeSettings(narrow, inRun: false);
        Assert.True(narrowSettings.PanelLeft >= narrow.Left + LandscapeLayoutMath.SettingsSideMargin - 0.5f);

        (float inputScale, float inputLeft, float inputW) = LandscapeLayoutMath.ComputeInputSettingsLayout(safe, rawPanelWidth: 1600f);
        Assert.True(inputScale is >= 0.5f and <= 1.15f);
        Assert.True(inputLeft >= safe.Left + LandscapeLayoutMath.SettingsSideMargin - 0.5f);
        Assert.True(inputLeft + inputW * inputScale <= safe.Right - LandscapeLayoutMath.SettingsSideMargin + 0.5f);

        float pauseScale = LandscapeLayoutMath.ComputePauseScale(safe, buttonCount: 6);
        Assert.True(pauseScale >= 1.10f);

        foreach (int count in new[] { 4, 6, 7 })
        {
            LandscapeMainMenuMetrics menu = LandscapeLayoutMath.ComputeMainMenuLayout(safe, count);
            float menuLeft = safe.CanvasWidth * 0.5f + menu.ButtonsOffsetLeft;
            float menuRight = safe.CanvasWidth * 0.5f + menu.ButtonsOffsetRight;
            float menuTop = safe.CanvasHeight * 0.5f + menu.ButtonsOffsetTop;
            float menuBottom = safe.CanvasHeight * 0.5f + menu.ButtonsOffsetBottom;
            Assert.True(menu.LogoOffsetX < -100f && menu.LogoOffsetY > 80f);
            Assert.True(menuLeft >= safe.CenterX - 80f && menuRight <= safe.Right - 24f);
            Assert.True(menuTop >= safe.Top + 80f && menuBottom <= safe.Bottom - 20f);
            Assert.True(menu.RowHeight >= 64f && menu.FontSize >= 32);
        }

        LandscapeCharSelectMetrics cs = LandscapeLayoutMath.ComputeCharacterSelectLayout(
            safe, rawCharRowWidth: 680f, rawCharRowHeight: 154f, rawAscensionHeight: 118f, rawInfoHeight: 400f, ascensionVisible: true);
        Assert.InRange(cs.CharButtonsScale, 1.18f, 1.25f);
        Assert.True(680f * cs.CharButtonsScale <= safe.Width - 520f + 0.5f);
        Assert.True(cs.CharRowBottomY <= safe.Bottom - 14f);

        // Choose-a-card layout enlarges cards, lifts the banner, and keeps Choose/Skip clear of cards, peek, and bottom.
        foreach (int cardCount in new[] { 2, 3, 4, 5 })
        {
            LandscapeChooseCardMetrics choose = LandscapeLayoutMath.ComputeChooseCardLayout(
                safe, cardCount, safe.CanvasWidth * 0.5f, safe.CanvasHeight * 0.5f, peekVisible: true);
            float rowW = ((cardCount - 1) * 340f + 328f * 0.8f) * choose.RowScale;
            float rowCentreY = safe.CanvasHeight * 0.5f + choose.RowOffsetY;
            float cardHalfH = 225f * 0.8f * choose.RowScale;
            float buttonCentreY = safe.CanvasHeight * 0.5f + choose.ButtonRowCentreYOffset;
            float buttonTop = buttonCentreY - LandscapeLayoutMath.MinTarget * 0.5f;
            float buttonBottom = buttonCentreY + LandscapeLayoutMath.MinTarget * 0.5f;

            Assert.True(choose.BannerLift > 0f);
            Assert.True(rowW <= safe.Width - 64f + 0.5f);
            Assert.True(rowCentreY + cardHalfH <= buttonTop - 16f);
            Assert.True(buttonBottom <= safe.Bottom - 15.5f);
            Assert.True(choose.ButtonRowWidth >= 300f);
        }

        float vPopupScale = LandscapeLayoutMath.ComputeVerticalPopupScale(safe, width: 522f, height: 600f);
        Assert.True(522f * vPopupScale <= safe.Width - 72f + 0.5f);
        Assert.True(600f * vPopupScale <= safe.Height - 48f + 0.5f);
        Assert.InRange(vPopupScale, 1.25f, 1.33f);

        float pPopupScale = LandscapeLayoutMath.ComputePotionPopupScale(buttonHeight: 86f, parentScaleY: 1f);
        Assert.InRange(pPopupScale, 1.15f, 1.25f);
        Assert.True(cs.AscensionBottomY <= cs.CharRowTopY - 14f);
        Assert.True(cs.InfoPanelY + 400f * cs.InfoPanelScale <= cs.AscensionTopY - 18f);
        Assert.True(cs.CornerButtonBottomY <= safe.Bottom - 16f);

        LandscapeModeSubmenuMetrics fourModes = LandscapeLayoutMath.ComputeModeSubmenuLayout(safe, 4f * 362f, 705f);
        Assert.InRange(fourModes.Scale, 1.05f, 1.15f);
        Assert.True(fourModes.VisualLeft >= safe.Left + 219.5f);
        Assert.True(fourModes.VisualRight <= safe.Right - 35.5f);
        Assert.True(fourModes.VisualTop >= safe.Top + 35.5f);
        Assert.True(fourModes.VisualBottom <= safe.Bottom - 35.5f);

        LandscapeModeSubmenuMetrics fiveModes = LandscapeLayoutMath.ComputeModeSubmenuLayout(safe, 5f * 362f, 705f);
        Assert.True(fiveModes.Scale >= 0.95f);
        Assert.True(fiveModes.VisualLeft >= safe.Left + 219.5f);
        Assert.True(fiveModes.VisualRight <= safe.Right - 35.5f);

        LandscapeRewardsMetrics rewards = LandscapeLayoutMath.ComputeRewardsLayout(
            safe, panelWidth: 526f, panelHeight: 640f, bannerTopOverhang: 28f,
            initialOffsetTop: -304f, initialOffsetBottom: 336f, topBand: LandscapeLayoutMath.RelicBandBottom);
        Assert.True(rewards.Scale >= 1.10f);
        Assert.True(rewards.BannerTop >= LandscapeLayoutMath.RelicBandBottom + 11.5f);
        Assert.True(rewards.PanelBottom <= safe.Bottom - 11.5f);
    }

    [Fact]
    public void PointAwareScaling_TapersFromPhoneBaselineToDesktopAt550Points()
    {
        Assert.Equal(1f, LandscapeLayoutMath.PhoneScaleFactorFor(375f), 3);
        Assert.InRange(LandscapeLayoutMath.PhoneScaleFactorFor(402f), 0.80f, 0.88f);
        Assert.InRange(LandscapeLayoutMath.PhoneScaleFactorFor(440f), 0.58f, 0.68f);
        Assert.InRange(LandscapeLayoutMath.PhoneScaleFactorFor(466f), 0.44f, 0.52f);
        Assert.Equal(0f, LandscapeLayoutMath.PhoneScaleFactorFor(550f), 3);
        Assert.Equal(0f, LandscapeLayoutMath.PhoneScaleFactorFor(669f), 3);

        LandscapeSafeBounds openDuo = new(0f, 0f, 2000f, 1180f, 2000f, 1180f, ShortEdgePoints: 669f);
        Assert.True(openDuo.IsDesktopSized);
        Assert.Equal(0f, LandscapeLayoutMath.ShopDetailColumnWidth(openDuo));
        Assert.Equal(1.0f, LandscapeLayoutMath.MapPointScaleFor(openDuo), 3);
        Assert.Equal(1.12f, LandscapeLayoutMath.ReadingCardScaleFor(openDuo), 3);
    }

    [Fact]
    public void NarrowShopFitsReadableTipsBesideTheStock()
    {
        LandscapeSafeBounds safe = new(0f, 0f, 1680f, 1192f, 1680f, 1260f, ShortEdgePoints: 445.5f);
        var stock = LandscapeLayoutMath.ComputeShopLayout(safe, 1747f, 210f, 1580f, 150f, 660f, 80f, LandscapeLayoutMath.RelicBandBottom);
        var dock = LandscapeLayoutMath.ComputeShopBuyDock(safe.Left, safe.Top, safe.Width, safe.Bottom,
            316f, safe.TouchTarget, safe.Bottom - 116f, hasCardDetail: true);
        float left = safe.CanvasWidth * 0.5f + stock.OffsetLeft + stock.PivotX + (210f - stock.PivotX) * stock.Scale;
        var detail = Assert.IsType<UiRect>(dock.DetailRect);
        Assert.True(detail.Width >= 359f * safe.ReadableFontUnits / 22f);
        Assert.True(detail.Right <= left);
        Assert.True(left + 1370f * stock.Scale <= safe.Right);
        Assert.True(detail.Bottom < dock.BuyRect.Y);
    }

    [Fact]
    public void NarrowModeSubmenu_CentersProportionalCardsAboveBack()
    {
        LandscapeSafeBounds closedDuo = new(0f, 0f, 1680f, 1200f, 1680f, 1260f, ShortEdgePoints: 466f);
        LandscapeModeSubmenuMetrics fiveModes = LandscapeLayoutMath.ComputeModeSubmenuLayout(closedDuo, 5f * 362f, 705f);
        Assert.True(fiveModes.Scale > 0.85f);
        Assert.InRange((fiveModes.VisualLeft + fiveModes.VisualRight) * 0.5f, closedDuo.CenterX - 1f, closedDuo.CenterX + 1f);
        Assert.True(fiveModes.VisualBottom <= closedDuo.Bottom - 131.5f);
    }

    [Fact]
    public void AncientContentLayout_LiftsFullBoxClearOfHomeIndicatorAndFitsThreeOptions()
    {
        LandscapeSafeBounds safe = Iphone11ProSafeArea();
        float lift = LandscapeLayoutMath.ComputeAncientContentLift(boxTopY: 320f, fullBoxHeight: 720f, safe.Bottom);
        Assert.InRange(lift, 28f, 35f);
        float liftedTop = 320f - lift;
        Assert.True(liftedTop + 720f <= safe.Bottom - 9.5f);

        // One dialogue line plus three 134-tall options fits inside the lifted 720-tall box.
        float targetY = LandscapeLayoutMath.ComputeAncientContentTargetY(
            boxHeight: 720f, boxTopY: liftedTop, contentHeight: 540f, safe.Bottom);
        Assert.InRange(targetY, 175f, 185f);
        Assert.True(liftedTop + targetY + 540f <= safe.Bottom - 9.5f);
    }

    [Fact]
    public void PlaceHoverTip_MovesAwayFromEnemyIntentsInsideSafeBounds()
    {
        LandscapeSafeBounds safe = Iphone11ProFullScreen();
        var owner = new UiRect(1100f, 480f, 180f, 240f);
        var intent = new UiRect(1290f, 460f, 120f, 90f);
        var desktop = new UiRect(1290f, 450f, 360f, 220f);

        UiRect placed = LandscapeLayoutMath.PlaceHoverTip(desktop, owner, 360f, 220f, safe, [intent]);
        Assert.True(placed.X >= safe.Left && placed.Right <= safe.Right);
        Assert.True(placed.Y >= safe.Top && placed.Bottom <= safe.Bottom);
        Assert.False(placed.X < intent.Right && placed.Right > intent.X && placed.Y < intent.Bottom && placed.Bottom > intent.Y);
    }

    [Theory]
    [InlineData(1.05f)]
    [InlineData(1.2f)]
    [InlineData(1.35f)]
    public void RewardRows_AreAFullTouchTargetTallWithTextOfElevenPointsOrMore(float panelScale)
    {
        LandscapeRewardRows rows = LandscapeLayoutMath.ComputeRewardRows(panelScale);
        Assert.True(rows.RowHeight * panelScale >= LandscapeLayoutMath.MinTarget);
        Assert.True(rows.FontSize * panelScale / LandscapeLayoutMath.UnitsPerPoint >= 11f);
        float gameAspect = LandscapeLayoutMath.RewardRowWidth / LandscapeLayoutMath.RewardRowHeight;
        Assert.InRange(rows.RowWidth / rows.RowHeight, gameAspect * 0.98f, gameAspect * 1.02f);
        Assert.Equal(rows.RowWidth - LandscapeLayoutMath.RewardRowWidth, rows.ExtraWidth);
    }

    [Fact]
    public void RewardRows_KeepTheGameSizeWhenThePanelIsAlreadyLargeEnough()
    {
        LandscapeRewardRows rows = LandscapeLayoutMath.ComputeRewardRows(1.6f);
        Assert.Equal(1f, rows.Grow);
        Assert.Equal(LandscapeLayoutMath.RewardRowHeight, rows.RowHeight);
        Assert.Equal(0f, rows.ExtraWidth);
        Assert.Equal(LandscapeLayoutMath.RewardRowFontSize, rows.FontSize);
    }

    [Fact]
    public void CornerButtonPlacement_PreservesEdgeOverhangInSafeAreaAndClearsNotchInFullScreen()
    {
        LandscapeSafeBounds safe = Iphone11ProSafeArea();
        LandscapeCornerButtonPlacement safeBack = LandscapeLayoutMath.ComputeCornerButtonPlacement(
            gameShowX: -40f, gameShowY: 726f, gameHideX: -220f, buttonHeight: 110f, rightEdge: false, safe);
        Assert.Equal(-40f, safeBack.ShowX);
        Assert.Equal(726f, safeBack.ShowY);
        Assert.Equal(-220f, safeBack.HideX);

        LandscapeCornerButtonPlacement safeConfirm = LandscapeLayoutMath.ComputeCornerButtonPlacement(
            gameShowX: safe.CanvasWidth - 160f, gameShowY: 726f, gameHideX: safe.CanvasWidth + 20f,
            buttonHeight: 110f, rightEdge: true, safe, targetBottomY: safe.Bottom - 18f);
        Assert.Equal(safe.CanvasWidth - 160f, safeConfirm.ShowX);
        Assert.Equal(safe.Bottom - 18f - 110f, safeConfirm.ShowY);
        Assert.Equal(safe.CanvasWidth + 20f, safeConfirm.HideX);

        // Full Screen shifts ShowX inward past the notch while keeping disabled HideX off the physical canvas.
        LandscapeSafeBounds full = Iphone11ProFullScreen();
        LandscapeCornerButtonPlacement fullBack = LandscapeLayoutMath.ComputeCornerButtonPlacement(
            gameShowX: -40f, gameShowY: 726f, gameHideX: -220f, buttonHeight: 110f, rightEdge: false, full);
        Assert.Equal(full.Left - 40f, fullBack.ShowX);
        Assert.True(fullBack.ShowX + 67f >= full.Left);
        Assert.True(fullBack.HideX <= -220f);

        LandscapeCornerButtonPlacement fullConfirm = LandscapeLayoutMath.ComputeCornerButtonPlacement(
            gameShowX: full.CanvasWidth - 160f, gameShowY: 726f, gameHideX: full.CanvasWidth + 20f,
            buttonHeight: 110f, rightEdge: true, full, targetBottomY: full.Bottom - 18f);
        Assert.Equal(full.Right - 160f, fullConfirm.ShowX);
        Assert.True(fullConfirm.ShowX + 115f <= full.Right);
        Assert.True(fullConfirm.HideX >= full.CanvasWidth + 20f);
    }

    [Fact]
    public void CornerButtonPlacement_ClampsBottomAboveSafeBottomOnShortCanvas()
    {
        var shortSafe = new LandscapeSafeBounds(0f, 0f, 1920f, 800f, 1920f, 1080f, ShortEdgePoints: 375f);
        LandscapeCornerButtonPlacement back = LandscapeLayoutMath.ComputeCornerButtonPlacement(
            gameShowX: -40f, gameShowY: 726f, gameHideX: -220f, buttonHeight: 110f, rightEdge: false, shortSafe);
        Assert.Equal(800f - 12f - 110f, back.ShowY);
    }
}
