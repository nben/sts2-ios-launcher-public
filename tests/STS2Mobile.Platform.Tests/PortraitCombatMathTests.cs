namespace STS2Mobile.Platform.Tests;

public class PortraitCombatMathTests
{
    [Fact]
    public void TargetedAttackLiftsGraduallyAndSettlesBackIntoItsSlot()
    {
        float partialLift = PortraitCombatMath.TargetedAttackLift(30f);
        float aimedLift = PortraitCombatMath.TargetedAttackLift(480f);
        Assert.InRange(partialLift, 1f, 29f);
        Assert.InRange(aimedLift, partialLift + 1f, 70f);
        Assert.Equal(aimedLift, PortraitCombatMath.TargetedAttackLift(1200f));
        Assert.Equal(0f, PortraitCombatMath.TargetedAttackLift(-40f));
    }

    [Theory]
    [InlineData(0, false, 0, 0)]
    [InlineData(1, false, 0, 1)]
    [InlineData(3, false, 0, 3)]
    [InlineData(5, false, 0, 5)]
    [InlineData(6, true, 3, 3)]
    [InlineData(7, true, 4, 3)]
    [InlineData(8, true, 4, 4)]
    [InlineData(9, true, 5, 4)]
    [InlineData(10, true, 5, 5)]
    public void SplitHandRowsUsesSingleRowUpToFiveAndCeilFloorAboveFive(
        int count,
        bool expectedTwoRows,
        int expectedBack,
        int expectedFront)
    {
        HandRowSplit split = PortraitCombatMath.SplitHandRows(count);
        Assert.Equal(expectedTwoRows, split.TwoRows);
        Assert.Equal(expectedBack, split.BackRowCount);
        Assert.Equal(expectedFront, split.FrontRowCount);
        Assert.Equal(count, split.BackRowCount + split.FrontRowCount);
    }

    [Fact]
    public void DraggingSixthCardKeepsTwoRowModeUntilCardPlayFinishes()
    {
        // When a 6-card hand begins dragging 1 card, 5 holders remain in CardHolderContainer while InCardPlay is true.
        bool whileHolding = PortraitCombatMath.IsUncommittedCardHold(
            inCardPlay: true,
            hasDraggedHolder: true,
            draggedHolderIndex: 2,
            cardPlayQueuedForDeletion: false);
        Assert.True(whileHolding);
        int whileDragging = PortraitCombatMath.EffectiveCardCount(activeHoldersInHand: 5, inUncommittedCardPlay: whileHolding);
        Assert.True(PortraitCombatMath.UsesTwoCardRows(whileDragging));

        // Once Cleanup(true) clears _draggedHolderIndex and queues NCardPlay for deletion, the hold ends immediately
        // even before Godot frees the node at end-of-frame.
        Assert.False(PortraitCombatMath.IsUncommittedCardHold(
            inCardPlay: true,
            hasDraggedHolder: true,
            draggedHolderIndex: -1,
            cardPlayQueuedForDeletion: false));
        Assert.False(PortraitCombatMath.IsUncommittedCardHold(
            inCardPlay: true,
            hasDraggedHolder: true,
            draggedHolderIndex: 2,
            cardPlayQueuedForDeletion: true));

        // Once the card play commits, 5 holders remain with InCardPlay false, collapsing to 1 row.
        int afterPlayed = PortraitCombatMath.EffectiveCardCount(activeHoldersInHand: 5, inUncommittedCardPlay: false);
        Assert.False(PortraitCombatMath.UsesTwoCardRows(afterPlayed));
    }

    [Fact]
    public void RetargetDetectionCatchesDesktopOverwriteAcrossSameAndNextFrameAndIgnoresStaleRecords()
    {
        // Same frame (FramePreDraw after ProcessFrame): game overwrote portrait target (-92,-535) with desktop (-80,-50).
        Assert.True(PortraitCombatMath.WasHandCardRetargeted(
            hasRecord: true,
            recordFrame: 100,
            currentFrame: 100,
            recordTargetX: -92f,
            recordTargetY: -535f,
            recordTargetScaleX: 1f,
            recordTargetAngle: -2.5f,
            currentTargetX: -80f,
            currentTargetY: -50f,
            currentTargetScaleX: 1f,
            currentTargetAngle: -2.5f));

        // Next frame (ProcessFrame after FramePreDraw): scale or angle drift alone still counts as retargeted.
        Assert.True(PortraitCombatMath.WasHandCardRetargeted(
            hasRecord: true,
            recordFrame: 100,
            currentFrame: 101,
            recordTargetX: -92f,
            recordTargetY: -535f,
            recordTargetScaleX: 0.824f,
            recordTargetAngle: -1.4f,
            currentTargetX: -92f,
            currentTargetY: -535f,
            currentTargetScaleX: 0.90f,
            currentTargetAngle: -1.4f));

        // Unchanged portrait target: do not restore, let the card keep gliding.
        Assert.False(PortraitCombatMath.WasHandCardRetargeted(
            hasRecord: true,
            recordFrame: 100,
            currentFrame: 101,
            recordTargetX: -92f,
            recordTargetY: -535f,
            recordTargetScaleX: 1f,
            recordTargetAngle: -2.5f,
            currentTargetX: -92f,
            currentTargetY: -535f,
            currentTargetScaleX: 1f,
            currentTargetAngle: -2.5f));

        // Stale record (e.g. a card that was dragged and returned several frames later): never snap back.
        Assert.False(PortraitCombatMath.WasHandCardRetargeted(
            hasRecord: true,
            recordFrame: 100,
            currentFrame: 105,
            recordTargetX: -92f,
            recordTargetY: -535f,
            recordTargetScaleX: 1f,
            recordTargetAngle: -2.5f,
            currentTargetX: -80f,
            currentTargetY: -50f,
            currentTargetScaleX: 1f,
            currentTargetAngle: -2.5f));
    }

    [Fact]
    public void OvershootClampStopsSlowFrameLerpPastTargetWithoutTouchingNormalGlide()
    {
        // Normal step along (0, -540) -> (-92, -535) stays untouched.
        (float nx, float ny) = PortraitCombatMath.ClampOvershootTowardTarget(0f, -540f, -25f, -538.6f, -92f, -535f);
        Assert.Equal(-25f, nx);
        Assert.Equal(-538.6f, ny);

        // Slow-frame overshoot (dt * 7 > 1) snaps to the target instead of bouncing past it.
        (float cx, float cy) = PortraitCombatMath.ClampOvershootTowardTarget(0f, -540f, -110f, -534f, -92f, -535f);
        Assert.Equal(-92f, cx);
        Assert.Equal(-535f, cy);

        Assert.Equal(-2.5f, PortraitCombatMath.ClampScalarOvershoot(0f, -3.1f, -2.5f, 0.05f));
        Assert.Equal(-1.2f, PortraitCombatMath.ClampScalarOvershoot(0f, -1.2f, -2.5f, 0.05f));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(9)]
    [InlineData(10)]
    public void AllHandSlotsStayInsidePortraitCanvasAndClearCornerPiles(int count)
    {
        const float canvasHeight = 2341f;
        const float stageTopY = 436f;
        bool twoRows = PortraitCombatMath.UsesTwoCardRows(count);
        PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows);

        float drawPileTop = hud.DrawShowY + 40f - 40f * hud.PileScale;
        float energyBottom = hud.EnergyContainerY + 64f + 64f * hud.EnergyScale;

        for (int i = 0; i < count; i++)
        {
            PortraitCardSlot slot = PortraitCombatMath.ComputeHandCardSlot(count, i, focusedIndex: -1, playable: true, handDisabled: false);
            float halfH = PortraitCombatMath.CardDefaultHeight * slot.Scale * 0.5f;
            float top = canvasHeight + slot.LocalY - halfH;
            float bottom = canvasHeight + slot.LocalY + halfH;

            Assert.True(top > energyBottom, $"Card {i}/{count} top {top} overlapped HUD bottom {energyBottom}.");
            Assert.True(bottom < drawPileTop, $"Card {i}/{count} bottom {bottom} overlapped corner piles top {drawPileTop}.");
        }
    }

    // Without this, the leftmost card's cost badge and left side would go past the screen edge.
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public void EveryHandCardStaysInsideTheSideEdgesWithItsBadgeAndRotationWhateverIsFocused(int count)
    {
        for (int focused = -1; focused < count; focused++)
        {
            for (int i = 0; i < count; i++)
            {
                PortraitCardSlot slot = PortraitCombatMath.ComputeHandCardSlot(count, i, focused, playable: true, handDisabled: false);
                float extent = PortraitCombatMath.HandSlotHalfExtent(slot.Scale, slot.AngleDegrees);
                float left = 540f + slot.LocalX - extent;
                float right = 540f + slot.LocalX + extent;
                Assert.True(left >= PortraitCombatMath.HandEdgeMargin - 0.01f, $"Card {i}/{count} (focused {focused}) left edge {left}.");
                Assert.True(right <= 1080f - PortraitCombatMath.HandEdgeMargin + 0.01f, $"Card {i}/{count} (focused {focused}) right edge {right}.");
            }
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(10)]
    public void FocusingACardLeavesEveryOtherCardWhereItWas(int count)
    {
        // A touch focuses the card under the finger; the rest of the hand must not move.
        for (int focused = 0; focused < count; focused++)
        {
            for (int i = 0; i < count; i++)
            {
                if (i == focused) continue;
                PortraitCardSlot rest = PortraitCombatMath.ComputeHandCardSlot(count, i, focusedIndex: -1, playable: true, handDisabled: false);
                PortraitCardSlot slot = PortraitCombatMath.ComputeHandCardSlot(count, i, focused, playable: true, handDisabled: false);
                Assert.Equal(rest, slot);
            }
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    public void HoldingACardLeavesItsSlotEmptySoTheOthersStayPut(int count)
    {
        // Every touch picks the card up; the rest of the hand keeps the places it had with the card in it.
        for (int held = 0; held < count; held++)
        {
            for (int i = 0; i < count - 1; i++)
            {
                int slot = PortraitCombatMath.SlotIndexBesideHeldCard(i, held);
                int original = i < held ? i : i + 1;
                Assert.Equal(original, slot);
                Assert.Equal(
                    PortraitCombatMath.ComputeHandCardSlot(count, original, focusedIndex: -1, playable: true, handDisabled: false),
                    PortraitCombatMath.ComputeHandCardSlot(count, slot, focusedIndex: -1, playable: true, handDisabled: false));
            }
        }
        Assert.Equal(3, PortraitCombatMath.SlotIndexBesideHeldCard(3, -1));
    }

    [Fact]
    public void FiveCardFanStillSpreadsAcrossMostOfTheWidth()
    {
        PortraitCardSlot first = PortraitCombatMath.ComputeHandCardSlot(5, 0, focusedIndex: -1, playable: true, handDisabled: false);
        PortraitCardSlot second = PortraitCombatMath.ComputeHandCardSlot(5, 1, focusedIndex: -1, playable: true, handDisabled: false);
        PortraitCardSlot last = PortraitCombatMath.ComputeHandCardSlot(5, 4, focusedIndex: -1, playable: true, handDisabled: false);
        Assert.InRange(last.LocalX - first.LocalX, 660f, 710f);
        Assert.Equal(-first.LocalX, last.LocalX, 3);
        float pitch = second.LocalX - first.LocalX;
        float visibleFraction = pitch / (PortraitCombatMath.CardDefaultWidth * first.Scale);
        Assert.True(visibleFraction >= 0.60f, $"5-card visible card fraction {visibleFraction:F3} should be >= 0.60.");
        Assert.True(MathF.Abs(first.AngleDegrees) <= 4.0f, $"5-card outer tilt {first.AngleDegrees:F1} should stay gentle.");

        const float canvasHeight = 2339f;
        float rad = first.AngleDegrees * MathF.PI / 180f;
        float dx = -0.38f * PortraitCombatMath.CardDefaultWidth * first.Scale;
        float dy = -0.10f * PortraitCombatMath.CardDefaultHeight * first.Scale;
        float touchY = canvasHeight + first.LocalY + dx * MathF.Sin(rad) + dy * MathF.Cos(rad);
        float liftedY = touchY - 60f;
        Assert.True(liftedY >= canvasHeight * 0.75f + 8f, $"Lifting an outer 5-card hand card 60 units reached y={liftedY:F1}, too close to the play-zone threshold.");
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(98f)]
    [InlineData(130f)]
    public void CornerPilesClearRoundedCornersHomeIndicatorAndHandCards(float safeBottomInset)
    {
        const float canvasHeight = 2341f;
        const float stageTopY = 508f;
        float extraLift = PortraitCombatMath.ExtraBottomLift(safeBottomInset);

        foreach (bool twoRows in new[] { false, true })
        {
            PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows, hasStarCounter: false, safeBottomInset);
            float pileHalf = 40f * hud.PileScale;
            float drawLeft = hud.DrawShowX + 40f - pileHalf;
            float discardRight = hud.DiscardShowX + 40f + pileHalf;
            float pileBottom = hud.DrawShowY + 40f + pileHalf;
            float pileTop = hud.DrawShowY + 40f - pileHalf;
            float safeBottomY = canvasHeight - Math.Max(safeBottomInset, PortraitCombatMath.DefaultSafeBottomInset);

            Assert.True(drawLeft >= PortraitCombatMath.PileSideEdgeMargin - 0.1f, $"Draw pile left {drawLeft} too close to rounded corner.");
            Assert.True(discardRight <= SafeAreaCanvas.PortraitWidth - PortraitCombatMath.PileSideEdgeMargin + 0.1f, $"Discard pile right {discardRight} too close to rounded corner.");
            Assert.True(pileBottom <= safeBottomY - PortraitCombatMath.PileBottomMarginAboveSafe + 0.1f, $"Pile bottom {pileBottom} must stay clear above Home indicator {safeBottomY}.");

            int count = twoRows ? 10 : 5;
            for (int i = 0; i < count; i++)
            {
                PortraitCardSlot slot = PortraitCombatMath.ComputeHandCardSlot(count, i, focusedIndex: -1, playable: false, handDisabled: false, extraBottomLift: extraLift);
                float cardBottom = canvasHeight + slot.LocalY + PortraitCombatMath.CardDefaultHeight * slot.Scale * 0.5f;
                Assert.True(cardBottom < pileTop, $"Unplayable card {i}/{count} bottom {cardBottom} overlapped lifted pile top {pileTop}.");
            }
        }
    }

    [Fact]
    public void TenCardTwoRowFanExposesOverSeventyFivePercentOfBackRowCards()
    {
        PortraitCardSlot backCenter = PortraitCombatMath.ComputeHandCardSlot(10, 2, focusedIndex: -1, playable: true, handDisabled: false);
        PortraitCardSlot frontCenter = PortraitCombatMath.ComputeHandCardSlot(10, 7, focusedIndex: -1, playable: true, handDisabled: false);

        Assert.Equal(0, backCenter.RowIndex);
        Assert.Equal(1, frontCenter.RowIndex);

        float cardHeight = PortraitCombatMath.CardDefaultHeight * backCenter.Scale;
        float visibleBackHeight = frontCenter.LocalY - backCenter.LocalY;
        Assert.InRange(visibleBackHeight / cardHeight, 0.78f, 1.2f);
    }

    [Fact]
    public void StageDropsLowerWhenHandCollapsesFromTwoRowsToOneRow()
    {
        const float canvasHeight = 2341f;
        const float stageTopY = 436f;
        PortraitHudLayout hudTwo = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows: true);
        PortraitHudLayout hudOne = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows: false);

        Assert.True(hudOne.HudTopY > hudTwo.HudTopY + 180f);

        PortraitCreatureSlot[] enemiesTwo = PortraitCombatMath.ComputeEnemyStageSlots(2, stageTopY, hudTwo.HudTopY, twoRows: true);
        PortraitCreatureSlot[] enemiesOne = PortraitCombatMath.ComputeEnemyStageSlots(2, stageTopY, hudOne.HudTopY, twoRows: false);
        Assert.True(enemiesOne[0].CanvasFeetY > enemiesTwo[0].CanvasFeetY + 120f);
    }

    [Fact]
    public void FiveEnemyAndPetStageUsesTwoBackPlusThreeFrontStaggerWithoutCrossingColumns()
    {
        const float stageTopY = 436f;
        const float hudTopY = 1209f;

        PortraitCreatureSlot[] allies = PortraitCombatMath.ComputeAllyStageSlots(
            playerCount: 1, petCount: 1, hasOrbs: true, stageTopY, hudTopY, twoRows: true);
        Assert.Equal(2, allies.Length);
        Assert.All(allies, slot => Assert.InRange(slot.CanvasX, 120f, 395f));
        Assert.True(allies[1].CanvasFeetY > allies[0].CanvasFeetY + 150f);

        PortraitCreatureSlot[] enemies = PortraitCombatMath.ComputeEnemyStageSlots(5, stageTopY, hudTopY, twoRows: true);
        Assert.Equal(5, enemies.Length);
        Assert.Equal(2, enemies.Count(e => e.RowDepth == 0));
        Assert.Equal(3, enemies.Count(e => e.RowDepth == 1));
        Assert.All(enemies, slot => Assert.InRange(slot.CanvasX, 480f, 1010f));

        // Alternating front/back stagger: indices 0, 2, 4 are front; 1, 3 are back sitting horizontally between them.
        Assert.Equal(1, enemies[0].RowDepth);
        Assert.Equal(0, enemies[1].RowDepth);
        Assert.Equal(1, enemies[2].RowDepth);
        Assert.Equal(0, enemies[3].RowDepth);
        Assert.Equal(1, enemies[4].RowDepth);
        Assert.True(enemies[1].CanvasFeetY < enemies[0].CanvasFeetY - 200f);
        Assert.InRange(enemies[1].CanvasX, enemies[0].CanvasX + 60f, enemies[2].CanvasX - 60f);
        Assert.InRange(enemies[3].CanvasX, enemies[2].CanvasX + 60f, enemies[4].CanvasX - 60f);
    }

    [Fact]
    public void EnemiesKeepCleanGapFromTheLonePlayerWhileStayingLarge()
    {
        Assert.Equal(431f, PortraitCombatMath.EnemyStageLeft(playersHitRight: 311f, alliesHitRight: 311f, minimum: 360f));
        // A pet in front of the player keeps half a gap from the enemies.
        Assert.Equal(512f, PortraitCombatMath.EnemyStageLeft(playersHitRight: 300f, alliesHitRight: 452f, minimum: 360f));
        Assert.Equal(360f, PortraitCombatMath.EnemyStageLeft(playersHitRight: 0f, alliesHitRight: 0f, minimum: 360f));

        PortraitCreatureSlot[] lone = PortraitCombatMath.ComputeAllyStageSlots(1, 0, hasOrbs: false, 436f, 1480f, twoRows: false);
        Assert.Equal(PortraitCombatMath.LonePlayerX, lone[0].CanvasX);
        Assert.True(lone[0].BaseScale >= 1.12f);
    }

    [Theory]
    [InlineData(0, 0, 14f)]
    [InlineData(1, 1, 118f)]
    [InlineData(10, 1, 118f)]
    [InlineData(11, 2, 222f)]
    [InlineData(30, 2, 222f)]
    public void DynamicRelicBandShrinksToOneRowUpToTenRelicsAndCapsAtTwoRows(
        int relicCount,
        int expectedRows,
        float expectedHeight)
    {
        Assert.Equal(expectedRows, PortraitCombatMath.RelicRowCount(relicCount));
        Assert.Equal(expectedHeight, PortraitCombatMath.ComputeRelicBandHeight(relicCount));
    }

    [Fact]
    public void StageKeepsAShortFloorGapAndStaggersSingleAndMultiEnemyFights()
    {
        const float oneRowRelicsTop = 162f + 248f + 118f;
        const float hudOneRow = 1477f;
        const float hudTwoRows = 1229f;

        // The floor gap under the hand leaves room for the HP bars and powers without empty floor.
        float feetOne = PortraitCombatMath.ComputeFrontFeetY(hudOneRow, twoRows: false);
        float feetTwo = PortraitCombatMath.ComputeFrontFeetY(hudTwoRows, twoRows: true);
        Assert.InRange(hudOneRow - feetOne, 130f, 150f);
        Assert.InRange(hudTwoRows - feetTwo, 115f, 135f);

        PortraitCreatureSlot[] solo = PortraitCombatMath.ComputeEnemyStageSlots(1, oneRowRelicsTop, hudOneRow, twoRows: false);
        Assert.True(solo[0].BaseScale >= 1.30f);
        Assert.Equal(1.30f, PortraitCombatMath.FitCreatureScale(solo[0].BaseScale, 400f, 500f, 520f, 650f));

        PortraitCreatureSlot[] pair = PortraitCombatMath.ComputeEnemyStageSlots(2, oneRowRelicsTop, hudOneRow, twoRows: false);
        Assert.True(pair[0].BaseScale >= 1.20f);
        Assert.True(pair[0].CanvasFeetY - pair[1].CanvasFeetY >= 200f);
        Assert.True(pair[1].CanvasFeetY > oneRowRelicsTop + 300f);

        PortraitCreatureSlot[] trio = PortraitCombatMath.ComputeEnemyStageSlots(3, oneRowRelicsTop, hudOneRow, twoRows: false);
        Assert.Equal(1, trio[0].RowDepth);
        Assert.Equal(0, trio[1].RowDepth);
        Assert.Equal(1, trio[2].RowDepth);
        Assert.True(trio[0].CanvasFeetY - trio[1].CanvasFeetY >= 160f);
        Assert.True(trio[0].BaseScale >= 1.12f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMiddleOfThreeStandsJustAboveTheIntentsOfTheEnemiesInFront(bool twoRows)
    {
        float hud = twoRows ? 1209f : 1477f;
        const float intentBand = 118f;
        PortraitCreatureSlot[] trio = PortraitCombatMath.ComputeEnemyStageSlots(3, 436f, hud, twoRows);
        PortraitCreatureSlot[] pair = PortraitCombatMath.ComputeEnemyStageSlots(2, 436f, hud, twoRows);
        float front = trio[0].CanvasFeetY;

        // Behind short slimes its health bar sits just above their intents, lower than the tallest lift.
        float slime = twoRows ? 60f : 150f;
        float behindSlimes = PortraitCombatMath.GroundedMiddleFeetY(front, front - slime, 436f, intentBand, twoRows);
        Assert.True(behindSlimes > trio[1].CanvasFeetY);
        Assert.Equal(front - slime - intentBand - PortraitCombatMath.HealthBarDrop, behindSlimes);

        // Behind tall ones (the Kin Priest, 260) it stays at the tallest lift; never lower than the back of two.
        Assert.Equal(trio[1].CanvasFeetY, PortraitCombatMath.GroundedMiddleFeetY(front, front - 260f, 436f, intentBand, twoRows));
        Assert.Equal(pair[1].CanvasFeetY, PortraitCombatMath.GroundedMiddleFeetY(front, front, 436f, intentBand, twoRows));
    }

    [Fact]
    public void FrontEnemiesUnderABackRowGrowOnlyAsFarAsItsHealthBarsAllow()
    {
        PortraitCreatureSlot[] quad = PortraitCombatMath.ComputeEnemyStageSlots(4, 436f, 1477f, twoRows: false);
        float lift = quad[0].CanvasFeetY - quad[1].CanvasFeetY;
        float grow = PortraitCombatMath.GrowHeightUnderBackRow(lift, 118f, twoRows: false);

        Assert.Equal(lift - 118f - PortraitCombatMath.HealthBarDrop, grow);
        Assert.True(grow < PortraitCombatMath.CreatureGrowHeight(false));
        // A rat (214 tall at 1.10) is already taller: it keeps its slot's scale. A small slime (102) still grows.
        Assert.Equal(1.10f, PortraitCombatMath.FitCreatureScale(1.10f, 200f, 214f, 330f, 430f, grow));
        Assert.True(PortraitCombatMath.FitCreatureScale(1.10f, 154f, 102f, 330f, 430f, grow) > 1.10f);
    }

    [Fact]
    public void ShortCreaturesGrowTowardTheGrowHeightWhileTallOnesKeepTheirScale()
    {
        const float grow = 300f;

        // A slime 102 units tall: 1.12 grows by the most allowed, still well under the grow height.
        Assert.Equal(1.12f * PortraitCombatMath.MaxCreatureGrow, PortraitCombatMath.FitCreatureScale(1.12f, 154f, 102f, 390f, 510f, grow), 0.0001f);
        // A rat 214 tall: grown only until it is drawn 300 tall.
        Assert.Equal(300f, 214f * PortraitCombatMath.FitCreatureScale(1.10f, 200f, 214f, 330f, 430f, grow), 0.5f);
        // A creature already drawn taller than the grow height, and one held by its box, keep the scale they have without growing.
        Assert.Equal(
            PortraitCombatMath.FitCreatureScale(1.24f, 350f, 316f, 390f, 570f),
            PortraitCombatMath.FitCreatureScale(1.24f, 350f, 316f, 390f, 570f, grow));
        Assert.Equal(
            PortraitCombatMath.FitCreatureScale(1.38f, 610f, 504f, 600f, 740f),
            PortraitCombatMath.FitCreatureScale(1.38f, 610f, 504f, 600f, 740f, grow));
        // The box still holds a grown creature: a wide one is held to the allowed width.
        Assert.Equal(1.20f, PortraitCombatMath.FitCreatureScale(1.10f, 300f, 200f, 360f, 430f, grow), 0.0001f);

        // A taller creature is never drawn shorter than a shorter one.
        float lastDrawn = 0f;
        for (float h = 60f; h <= 520f; h += 10f)
        {
            float drawn = h * PortraitCombatMath.FitCreatureScale(1.12f, 200f, h, 390f, 900f, grow);
            Assert.True(drawn >= lastDrawn - 0.01f, $"height {h} drawn {drawn} after {lastDrawn}");
            lastDrawn = drawn;
        }
    }

    [Fact]
    public void ASqueezedEnemyGroupStartsAtTheGapAndKeepsItsArrangement()
    {
        Assert.Equal(1f, PortraitCombatMath.EnemyGroupSqueeze(leftmostHitLeft: 540f, enemyLeft: 527f));
        float k = PortraitCombatMath.EnemyGroupSqueeze(leftmostHitLeft: 415f, enemyLeft: 527f);
        Assert.InRange(k, 0.82f, 0.84f);

        // The leftmost hit box started 140 units left of its slot's centre; drawn k times as large, it starts 140 * k left
        // of the squeezed centre, which is where the gap ends.
        var slot = new PortraitCreatureSlot(555f, 1200f, 0.76f, 1);
        PortraitCreatureSlot squeezed = PortraitCombatMath.SqueezeEnemySlot(slot, k);
        Assert.Equal(527f, squeezed.CanvasX - 140f * k, 0.5f);
        Assert.Equal(slot.CanvasFeetY, squeezed.CanvasFeetY);
        Assert.Equal(0.76f * k, squeezed.BaseScale, 0.0001f);
        Assert.Equal(slot, PortraitCombatMath.SqueezeEnemySlot(slot, 1f));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public void EnemyStageSlotsAreStrictlyLeftToRightWithAlternatingFrontBackDepth(int count, bool twoRows)
    {
        PortraitCreatureSlot[] slots = PortraitCombatMath.ComputeEnemyStageSlots(
            count, stageTopY: 436f, hudTopY: twoRows ? 1209f : 1477f, twoRows);

        Assert.Equal(count, slots.Length);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(i % 2 == 0 ? 1 : 0, slots[i].RowDepth);
            Assert.InRange(slots[i].CanvasX, 480f, 960f);
            if (i > 0)
                Assert.True(slots[i].CanvasX > slots[i - 1].CanvasX + 60f,
                    $"Count {count}: slot {i} X ({slots[i].CanvasX}) must be well right of slot {i - 1} X ({slots[i - 1].CanvasX})");
        }
    }

    [Fact]
    public void SyncEnemySlotsSortsInitialEncounterByDesktopXStably()
    {
        EnemyDesktopEntry[] incoming =
        [
            new(30, 920f),
            new(10, 480f),
            new(20, 700f),
            new(21, 700f),
        ];

        ulong[] slots = PortraitCombatMath.SyncEnemySlots([], incoming);
        Assert.Equal(new ulong[] { 10, 20, 21, 30 }, slots);
    }

    [Fact]
    public void SyncEnemySlotsKeepsSurvivorsInPlaceAcrossDeathAndSummonReuse()
    {
        ulong[] initial = PortraitCombatMath.SyncEnemySlots(
            [],
            [new(1, 500f), new(2, 700f), new(3, 900f)]);
        Assert.Equal(new ulong[] { 1, 2, 3 }, initial);

        // Middle enemy dies: survivors stay at indices 0 and 2.
        ulong[] afterDeath = PortraitCombatMath.SyncEnemySlots(
            initial,
            [new(3, 900f), new(1, 500f)]);
        Assert.Equal(new ulong[] { 1, 0, 3 }, afterDeath);

        // A summon reuses the freed slot 1 without moving survivors.
        ulong[] afterSummon = PortraitCombatMath.SyncEnemySlots(
            afterDeath,
            [new(1, 500f), new(3, 900f), new(4, 680f)]);
        Assert.Equal(new ulong[] { 1, 4, 3 }, afterSummon);

        // With two freed holes, a summon picks the hole that matches its DesktopX order.
        ulong[] twoHoles = [1, 0, 3, 0];
        ulong[] rightSummon = PortraitCombatMath.SyncEnemySlots(
            twoHoles,
            [new(1, 500f), new(3, 750f), new(5, 950f)]);
        Assert.Equal(new ulong[] { 1, 0, 3, 5 }, rightSummon);

        // When more summons arrive than freed slots, remaining summons append without shifting survivors.
        ulong[] overflow = PortraitCombatMath.SyncEnemySlots(
            afterDeath,
            [new(1, 500f), new(3, 900f), new(4, 680f), new(5, 1020f)]);
        Assert.Equal(new ulong[] { 1, 4, 3, 5 }, overflow);

        // Two summons into two holes stay ordered left-to-right even when both DesktopX sit to the right.
        ulong[] pairIntoTwoHoles = PortraitCombatMath.SyncEnemySlots(
            twoHoles,
            [new(1, 500f), new(3, 750f), new(5, 850f), new(6, 950f)]);
        Assert.Equal(new ulong[] { 1, 5, 3, 6 }, pairIntoTwoHoles);

        // Full wave replacement (zero survivors) re-sorts fresh enemies by DesktopX.
        ulong[] splitWave = PortraitCombatMath.SyncEnemySlots(
            [99],
            [new(102, 820f), new(101, 540f)]);
        Assert.Equal(new ulong[] { 101, 102 }, splitWave);

        // Empty enemy list clears every slot.
        Assert.Empty(PortraitCombatMath.SyncEnemySlots(initial, []));
    }

    [Fact]
    public void ComputeHudLayoutUsesUnifiedTouchSizedEndTurnScaleInsideCanvas()
    {
        PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(2341f, 436f, twoRows: false);

        Assert.Equal(PortraitCombatMath.EndTurnTargetScale, hud.EndTurnScale);
        Assert.Equal(PortraitCombatMath.PileTargetScale, hud.PileScale);
        Assert.Equal(PortraitCombatMath.PileTargetScale, hud.ExhaustScale);

        float visualRight = hud.EndTurnShowX + 110f * (1f + hud.EndTurnScale);
        Assert.Equal(SafeAreaCanvas.PortraitWidth - PortraitCombatMath.HudEdgeMargin, visualRight, 0.01f);
        Assert.True(90f * hud.EndTurnScale >= 126f);
    }

    [Fact]
    public void EnforceMonotonicCentersPreventsClampingCrossoversWithinBounds()
    {
        // Wide rightmost enemy clamped left past the middle enemy pulls the middle enemy left while staying in bounds.
        float[] centers = [525f, 740f, 720f];
        float[] mins = [450f, 500f, 600f];
        float[] maxs = [950f, 950f, 720f];

        PortraitCombatMath.EnforceMonotonicCenters(centers, mins, maxs, minStep: 40f);

        Assert.Equal(525f, centers[0]);
        Assert.Equal(680f, centers[1]);
        Assert.Equal(720f, centers[2]);
        for (int i = 0; i < centers.Length; i++)
            Assert.InRange(centers[i], mins[i], maxs[i]);

        // Already monotonic centres with sufficient spacing stay untouched.
        float[] clean = [525f, 740f, 935f];
        PortraitCombatMath.EnforceMonotonicCenters(clean, mins, [960f, 960f, 960f], minStep: 40f);
        Assert.Equal(new[] { 525f, 740f, 935f }, clean);

        // Left enemy pushed right pushes the next enemy right within its max bound.
        float[] pushedRight = [660f, 650f, 900f];
        PortraitCombatMath.EnforceMonotonicCenters(pushedRight, [660f, 500f, 500f], [960f, 960f, 960f], minStep: 40f);
        Assert.Equal(660f, pushedRight[0]);
        Assert.Equal(700f, pushedRight[1]);
        Assert.Equal(900f, pushedRight[2]);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(8, true)]
    public void PortraitReadingCardStandsClearOfHudStageTopAndCanvasEdgesAtReadingSize(int count, bool twoRows)
    {
        const float canvasHeight = 2341f;
        const float stageTopY = 528f;
        PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows);

        for (int i = 0; i < count; i++)
        {
            PortraitCardSlot baseSlot = PortraitCombatMath.ComputeHandCardSlot(count, i, i, playable: true, handDisabled: false, twoRows);
            PortraitCardSlot reading = PortraitCombatMath.ComputePortraitReadingCardSlot(
                baseSlot.LocalX, stageTopY, hud.HudTopY, canvasHeight, []);

            float centerX = SafeAreaCanvas.PortraitWidth * 0.5f + reading.LocalX;
            float centerY = canvasHeight + reading.LocalY;
            float leftHalf = (PortraitCombatMath.CardDefaultWidth * 0.5f + PortraitCombatMath.ReadingCardCostBadgeOverhang) * reading.Scale;
            float rightHalf = PortraitCombatMath.CardDefaultWidth * 0.5f * reading.Scale;
            float halfH = PortraitCombatMath.CardDefaultHeight * 0.5f * reading.Scale;

            Assert.Equal(PortraitCombatMath.ReadingCardScale, reading.Scale);
            Assert.Equal(0f, reading.AngleDegrees);
            Assert.True(centerX - leftHalf >= PortraitCombatMath.ReadingCardEdgeMargin - 0.1f, $"Card {i}/{count} clips left");
            Assert.True(centerX + rightHalf <= SafeAreaCanvas.PortraitWidth - PortraitCombatMath.ReadingCardEdgeMargin + 0.1f, $"Card {i}/{count} clips right");
            Assert.True(centerY - halfH >= stageTopY, $"Card {i}/{count} overlaps stageTopY");
            Assert.True(centerY + halfH <= hud.HudTopY, $"Card {i}/{count} overlaps HUD");
        }
    }

    [Fact]
    public void PortraitReadingCardMovesClearOfEnemyIntents()
    {
        const float canvasHeight = 2341f;
        const float stageTopY = 528f;
        PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows: false);

        // Two Nibbit-like intents on the right half of the stage.
        UiRect[] intents = [new(530f, 1020f, 120f, 120f), new(840f, 760f, 120f, 120f)];

        // Tapping a right-side card slides left over the hero so every intent stays visible.
        PortraitCardSlot reading = PortraitCombatMath.ComputePortraitReadingCardSlot(
            raisedLocalX: 220f, stageTopY, hud.HudTopY, canvasHeight, intents);

        float centerX = SafeAreaCanvas.PortraitWidth * 0.5f + reading.LocalX;
        float centerY = canvasHeight + reading.LocalY;
        float left = centerX - (PortraitCombatMath.CardDefaultWidth * 0.5f + PortraitCombatMath.ReadingCardCostBadgeOverhang) * reading.Scale;
        float right = centerX + PortraitCombatMath.CardDefaultWidth * 0.5f * reading.Scale;
        float top = centerY - PortraitCombatMath.CardDefaultHeight * 0.5f * reading.Scale;
        float bottom = centerY + PortraitCombatMath.CardDefaultHeight * 0.5f * reading.Scale;
        var cardRect = new UiRect(left, top, right - left, bottom - top);

        Assert.Equal(PortraitCombatMath.ReadingCardScale, reading.Scale);
        foreach (UiRect intent in intents)
            Assert.False(cardRect.Intersects(intent), $"Reading card {cardRect} overlapped intent {intent}");
        Assert.True(centerX < SafeAreaCanvas.PortraitWidth * 0.5f);
    }

    [Fact]
    public void PortraitReadingCardStepsDownScaleToClearTightMultiEnemyIntent()
    {
        const float canvasHeight = 2341f;
        const float stageTopY = 528f;
        PortraitHudLayout hud = PortraitCombatMath.ComputeHudLayout(canvasHeight, stageTopY, twoRows: true);

        // Front-left enemy intent at X=476..580 leaves room for MinReadingCardScale (1.40x -> right edge ~456) but not 1.51x (~491).
        UiRect[] intents = [new(476f, 780f, 104f, 104f), new(690f, 560f, 104f, 104f), new(880f, 780f, 104f, 104f)];
        PortraitCardSlot reading = PortraitCombatMath.ComputePortraitReadingCardSlot(
            raisedLocalX: 0f, stageTopY, hud.HudTopY, canvasHeight, intents);

        float centerX = SafeAreaCanvas.PortraitWidth * 0.5f + reading.LocalX;
        float centerY = canvasHeight + reading.LocalY;
        float left = centerX - (PortraitCombatMath.CardDefaultWidth * 0.5f + PortraitCombatMath.ReadingCardCostBadgeOverhang) * reading.Scale;
        float right = centerX + PortraitCombatMath.CardDefaultWidth * 0.5f * reading.Scale;
        float top = centerY - PortraitCombatMath.CardDefaultHeight * 0.5f * reading.Scale;
        float bottom = centerY + PortraitCombatMath.CardDefaultHeight * 0.5f * reading.Scale;
        var cardRect = new UiRect(left, top, right - left, bottom - top);

        Assert.InRange(reading.Scale, PortraitCombatMath.MinReadingCardScale, PortraitCombatMath.ReadingCardScale);
        foreach (UiRect intent in intents)
            Assert.False(cardRect.Intersects(intent), $"Reading card {cardRect} overlapped intent {intent}");
    }

    [Theory]
    [InlineData(1, true, 169f, 1.16f, 460f)]
    [InlineData(2, true, 169f, 1.16f, 460f)]
    [InlineData(3, true, 169f, 1.16f, 460f)]
    [InlineData(5, true, 169f, 1.16f, 460f)]
    [InlineData(7, true, 169f, 1.16f, 460f)]
    [InlineData(10, true, 169f, 1.16f, 460f)]
    [InlineData(3, true, 169f, 1.00f, 460f)]
    [InlineData(6, true, 154f, 1.02f, 460f)]
    [InlineData(3, false, 140f, 0.94f, 460f)]
    [InlineData(10, false, 140f, 0.94f, 460f)]
    public void PortraitOrbManagerKeepsAllOrbsInsideScreenAndClearOfEnemies(
        int capacity,
        bool isLocal,
        float creatureCanvasX,
        float creatureScale,
        float maxCanvasX)
    {
        PortraitOrbLayout layout = PortraitCombatMath.ComputeOrbManagerLayout(
            capacity, isLocal, creatureCanvasX, creatureScale, desktopOrbLocalX: 0f,
            minCanvasX: PortraitCombatMath.OrbEdgeMargin, maxCanvasX: maxCanvasX);

        Assert.InRange(layout.Scale, PortraitCombatMath.PortraitOrbMinScale, PortraitCombatMath.PortraitOrbMaxScale);

        float radius = (225f + 75f * ((capacity - 3f) / 7f)) * (isLocal ? 1f : 0.75f);
        float rightCenterX = 0.8660254f * radius;
        float leftCenterX = capacity == 1 ? rightCenterX : -0.9063078f * radius;
        float orbHalf = PortraitCombatMath.OrbVisualHalfWidth * (isLocal ? 1f : 0.85f);

        float visualLeft = creatureCanvasX + (layout.LocalX + (leftCenterX - orbHalf) * layout.Scale) * creatureScale;
        float visualRight = creatureCanvasX + (layout.LocalX + (rightCenterX + orbHalf) * layout.Scale) * creatureScale;

        Assert.True(visualLeft >= PortraitCombatMath.OrbEdgeMargin - 0.1f,
            $"Leftmost orb visual edge {visualLeft:F1} clipped past left margin {PortraitCombatMath.OrbEdgeMargin} for {capacity} slots.");
        Assert.True(visualRight <= maxCanvasX + 0.1f,
            $"Rightmost orb visual edge {visualRight:F1} crossed max band {maxCanvasX} for {capacity} slots.");
        if (capacity <= 5)
            Assert.Equal(PortraitCombatMath.PortraitOrbMaxScale, layout.Scale, 4);
    }

    [Fact]
    public void PortraitOrbManagerStaysCentredWhenSurroundedOrEmpty()
    {
        PortraitOrbLayout surrounded = PortraitCombatMath.ComputeOrbManagerLayout(
            orbCapacity: 3, isLocal: true, creatureCanvasX: 540f, creatureScale: 1.16f,
            desktopOrbLocalX: 0f, minCanvasX: PortraitCombatMath.OrbEdgeMargin, maxCanvasX: 1056f);
        Assert.Equal(PortraitCombatMath.PortraitOrbMaxScale, surrounded.Scale, 4);
        Assert.Equal(0f, surrounded.LocalX, 3);

        PortraitOrbLayout empty = PortraitCombatMath.ComputeOrbManagerLayout(
            orbCapacity: 0, isLocal: true, creatureCanvasX: 169f, creatureScale: 1.16f, desktopOrbLocalX: 12f);
        Assert.Equal(PortraitCombatMath.PortraitOrbMaxScale, empty.Scale, 4);
        Assert.Equal(12f, empty.LocalX, 3);
    }
}
