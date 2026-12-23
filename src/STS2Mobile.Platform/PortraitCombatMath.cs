using System;
using System.Collections.Generic;

namespace STS2Mobile.Platform;

public readonly record struct HandRowSplit(bool TwoRows, int BackRowCount, int FrontRowCount);

public readonly record struct PortraitCardSlot(
    float LocalX,
    float LocalY,
    float Scale,
    float AngleDegrees,
    int RowIndex);

public readonly record struct PortraitHudLayout(
    float HudTopY,
    float EnergyContainerX,
    float EnergyContainerY,
    float EnergyScale,
    float StarX,
    float StarY,
    float StarScale,
    float ExhaustShowX,
    float ExhaustShowY,
    float ExhaustHideX,
    float ExhaustScale,
    float EndTurnShowX,
    float EndTurnShowY,
    float EndTurnHideX,
    float EndTurnScale,
    float DrawShowX,
    float DrawShowY,
    float DrawHideX,
    float DrawHideY,
    float DiscardShowX,
    float DiscardShowY,
    float DiscardHideX,
    float DiscardHideY,
    float PileScale);

public readonly record struct PortraitCreatureSlot(
    float CanvasX,
    float CanvasFeetY,
    float BaseScale,
    int RowDepth);

public readonly record struct PortraitOrbLayout(
    float Scale,
    float LocalX);

public readonly record struct EnemyDesktopEntry(ulong Id, float DesktopX);

/// <summary>
/// Portrait combat geometry and the playable and unaffordable card colours, on the 1080-wide portrait canvas.
/// Kept free of engine types so layout invariants are directly unit-tested on the host.
/// </summary>
public static class PortraitCombatMath
{
    public const float CardDefaultWidth = 300f;
    public const float CardDefaultHeight = 422f;
    public const float SingleRowCardScale = 0.95f;
    public const float SingleRowOuterAngleDegrees = 3.5f;
    public const float TwoRowCardScale = 0.824f;
    public const float UnplayableBodyBrightness = 0.54f;

    /// <summary>Scale of a tap-raised portrait hand card for reading its rules (21-unit rules * 1.51 * 375/1080 = 11.0 pt).</summary>
    public const float ReadingCardScale = 1.51f;
    public const float MinReadingCardScale = 1.40f;
    public const float ReadingCardEdgeMargin = 8f;
    public const float ReadingCardCostBadgeOverhang = 20f;

    /// <summary>Touch-sized corner pile scale (80 * 1.6 = 128 units = 44.4 pt on iPhone 11 Pro).</summary>
    public const float PileTargetScale = 1.6f;

    /// <summary>Touch-sized End Turn button scale (220x90 * 1.42 = 312x128 units = 44.4 pt tall on iPhone 11 Pro).</summary>
    public const float EndTurnTargetScale = 1.42f;

    /// <summary>Horizontal margin kept between the End Turn button's visual right edge and the canvas edge.</summary>
    public const float HudEdgeMargin = 16f;

    /// <summary>Default portrait Home-indicator safe bottom inset (34 pt on Face ID iPhones).</summary>
    public const float DefaultSafeBottomInset = 98f;
    public const float PileBottomMarginAboveSafe = 4f;
    public const float PileSideEdgeMargin = 48f;

    /// <summary>How far the energy cost badge reaches past a card's left edge, in card units (measured).</summary>
    public const float CostBadgeOverhang = 28f;

    /// <summary>The gap kept between every hand card and the canvas's side edges.</summary>
    public const float HandEdgeMargin = 12f;

    public const float RelicBandTopGap = 14f;
    public const float RelicRowHeight = 88f;
    public const int RelicRowSpacing = 6;
    public const float RelicBandBottomGap = 8f;
    public const int RelicsPerRow = 11;
    public const float MaxRelicBandHeight = RelicBandTopGap + 2f * RelicRowHeight + RelicRowSpacing + RelicBandBottomGap;

    public static bool UseBottomRow(float canvasHeight) => canvasHeight < 2100f;

    public static float ExtraBottomLift(float safeBottomInset) =>
        Math.Max(0f, safeBottomInset - DefaultSafeBottomInset);

    public static int RelicRowCount(int relicCount, int maxPerRow = RelicsPerRow)
    {
        if (relicCount <= 0)
            return 0;
        int perRow = Math.Max(1, maxPerRow);
        return relicCount > perRow ? 2 : 1;
    }

    public static float ComputeRelicBandHeight(int relicCount, int maxPerRow = RelicsPerRow)
    {
        int rows = RelicRowCount(relicCount, maxPerRow);
        if (rows == 0)
            return RelicBandTopGap;
        return RelicBandTopGap + rows * RelicRowHeight + (rows - 1) * RelicRowSpacing + RelicBandBottomGap;
    }

    public static float ComputeFrontFeetY(float hudTopY, bool compact) =>
        hudTopY - (compact ? 122f : 138f);

    public static readonly (float R, float G, float B, float A) PlayableHighlightRgba = (0f, 244f / 255f, 252f / 255f, 0.98f);
    public static readonly (float R, float G, float B, float A) UnaffordableCostRgba = (1f, 82f / 255f, 82f / 255f, 1f);

    public static bool IsUncommittedCardHold(
        bool inCardPlay,
        bool hasDraggedHolder,
        int draggedHolderIndex,
        bool cardPlayQueuedForDeletion) =>
        inCardPlay && hasDraggedHolder && draggedHolderIndex >= 0 && !cardPlayQueuedForDeletion;

    public static int EffectiveCardCount(int activeHoldersInHand, bool inUncommittedCardPlay) =>
        Math.Max(0, activeHoldersInHand) + (inUncommittedCardPlay ? 1 : 0);

    public static bool UsesTwoCardRows(int effectiveCardCount) => effectiveCardCount > 5;

    /// <summary>
    /// Whether the game overwrote a hand card's animation target since the last portrait pass, so its position, scale,
    /// and rotation must be restored before applying the portrait slot target.
    /// </summary>
    public static bool WasHandCardRetargeted(
        bool hasRecord,
        ulong recordFrame,
        ulong currentFrame,
        float recordTargetX,
        float recordTargetY,
        float recordTargetScaleX,
        float recordTargetAngle,
        float currentTargetX,
        float currentTargetY,
        float currentTargetScaleX,
        float currentTargetAngle)
    {
        if (!hasRecord)
            return false;

        if (currentFrame < recordFrame || currentFrame - recordFrame > 1UL)
            return false;

        float dx = currentTargetX - recordTargetX;
        float dy = currentTargetY - recordTargetY;
        return (dx * dx + dy * dy) > 0.25f ||
               MathF.Abs(currentTargetScaleX - recordTargetScaleX) > 0.002f ||
               MathF.Abs(currentTargetAngle - recordTargetAngle) > 0.05f;
    }

    /// <summary>
    /// Clamps a position that moved past <paramref name="targetX"/>/<paramref name="targetY"/> along the direction from
    /// <paramref name="prevX"/>/<paramref name="prevY"/> (preventing single-frame overshoot when a slow frame pushes
    /// linear lerp weight above 1).
    /// </summary>
    public static (float X, float Y) ClampOvershootTowardTarget(
        float prevX,
        float prevY,
        float curX,
        float curY,
        float targetX,
        float targetY)
    {
        float toTargetX = targetX - prevX;
        float toTargetY = targetY - prevY;
        if (toTargetX * toTargetX + toTargetY * toTargetY <= 0.25f)
            return (curX, curY);

        float pastX = curX - targetX;
        float pastY = curY - targetY;
        return pastX * toTargetX + pastY * toTargetY > 0f ? (targetX, targetY) : (curX, curY);
    }

    public static float ClampScalarOvershoot(float prev, float cur, float target, float epsilon)
    {
        float toTarget = target - prev;
        if (MathF.Abs(toTarget) <= epsilon)
            return cur;
        return (cur - target) * toTarget > 0f ? target : cur;
    }

    /// <summary>
    /// The slot of the card at <paramref name="indexInHand"/> while the card that was at <paramref name="heldIndex"/> is held
    /// (-1: none): the held card's slot stays empty, so the cards after it keep their places.
    /// </summary>
    public static int SlotIndexBesideHeldCard(int indexInHand, int heldIndex) =>
        heldIndex >= 0 && indexInHand >= heldIndex ? indexInHand + 1 : indexInHand;

    public static HandRowSplit SplitHandRows(int cardCount, bool? forceTwoRows = null)
    {
        int clamped = Math.Max(0, cardCount);
        bool twoRows = forceTwoRows ?? (clamped > 5);
        if (!twoRows || clamped <= 1)
            return new HandRowSplit(false, 0, clamped);
        int back = (clamped + 1) / 2;
        int front = clamped - back;
        return new HandRowSplit(true, back, front);
    }

    /// <summary>
    /// Half the width a hand card takes on the canvas, rotation and cost badge included: the card is centred on its holder,
    /// so a card at <c>540 + x</c> fits when <c>|x| + HandSlotHalfExtent</c> stays inside the canvas.
    /// </summary>
    public static float HandSlotHalfExtent(float scale, float angleDegrees)
    {
        float radians = MathF.Abs(angleDegrees) * MathF.PI / 180f;
        float rotated = CardDefaultWidth * 0.5f * MathF.Cos(radians) + CardDefaultHeight * 0.5f * MathF.Sin(radians);
        return scale * (rotated + CostBadgeOverhang);
    }

    /// <summary>The farthest a card's centre may sit from the canvas centre and still keep the edge margin on both sides.</summary>
    public static float MaxHandCenterOffset(float scale, float angleDegrees, float canvasWidth = SafeAreaCanvas.PortraitWidth) =>
        Math.Max(0f, canvasWidth * 0.5f - HandEdgeMargin - HandSlotHalfExtent(scale, angleDegrees));

    public static PortraitCardSlot ComputeHandCardSlot(
        int count,
        int index,
        int focusedIndex,
        bool playable,
        bool handDisabled,
        bool? forceTwoRows = null,
        float extraBottomLift = 0f,
        float canvasWidth = SafeAreaCanvas.PortraitWidth,
        float canvasHeight = SafeAreaCanvas.MaxPortraitHeight)
    {
        float lift = Math.Max(0f, extraBottomLift);
        bool bottomRow = UseBottomRow(canvasHeight);
        if (count <= 0)
            return new PortraitCardSlot(0f, -448f - lift, SingleRowCardScale, 0f, 0);

        int safeIndex = Math.Clamp(index, 0, count - 1);
        HandRowSplit split = SplitHandRows(count, forceTwoRows);

        if (!split.TwoRows)
        {
            float t = count <= 1 ? 0f : (safeIndex - (count - 1) * 0.5f) / ((count - 1) * 0.5f);
            float maxHalfSpan = Math.Min(
                (count - 1) * 145f,
                MaxHandCenterOffset(SingleRowCardScale, SingleRowOuterAngleDegrees, canvasWidth));
            float x = t * maxHalfSpan;
            float y = (playable ? -468f : -448f) + t * t * 16f - lift;
            if (bottomRow) y -= playable ? 18f : 28f;
            float scale = SingleRowCardScale;
            float angle = t * SingleRowOuterAngleDegrees;

            if (focusedIndex >= 0 && focusedIndex < count)
            {
                // Only the focused card moves: a touch focuses the card it lands on, and pushing the others aside would make the whole
                // hand bounce under a finger.
                if (focusedIndex == safeIndex)
                {
                    angle = 0f;
                    scale = 1.05f;
                    y = -504f - (handDisabled ? 100f : 0f) - lift;
                }
            }

            float limit = MaxHandCenterOffset(scale, angle, canvasWidth);
            return new PortraitCardSlot(Math.Clamp(x, -limit, limit), y, scale, angle, 0);
        }

        int rowIndex = safeIndex < split.BackRowCount ? 0 : 1;
        int col = rowIndex == 0 ? safeIndex : safeIndex - split.BackRowCount;
        int rowCount = rowIndex == 0 ? split.BackRowCount : split.FrontRowCount;

        float rowT = rowCount <= 1 ? 0f : (col - (rowCount - 1) * 0.5f) / ((rowCount - 1) * 0.5f);
        float rowHalfSpan = Math.Min((rowCount - 1) * 124f, MaxHandCenterOffset(TwoRowCardScale, 4.2f, canvasWidth));
        float rowX = rowT * rowHalfSpan;
        float back = bottomRow ? -622f : -698f;
        float front = bottomRow ? -456f : -422f;
        float baseY = (rowIndex == 0 ? back : front) - lift;
        float rowY = baseY + rowT * rowT * 16f;
        float rowScale = TwoRowCardScale;
        float rowAngle = rowT * 4.2f;

        if (focusedIndex == safeIndex)
        {
            rowAngle = 0f;
            rowScale = 1.04f;
            rowY = baseY - 46f - (handDisabled ? 100f : 0f);
        }

        float rowLimit = MaxHandCenterOffset(rowScale, rowAngle, canvasWidth);
        return new PortraitCardSlot(Math.Clamp(rowX, -rowLimit, rowLimit), rowY, rowScale, rowAngle, rowIndex);
    }

    public static PortraitCardSlot ComputePortraitReadingCardSlot(
        float raisedLocalX,
        float stageTopY,
        float hudTopY,
        float canvasHeight,
        IReadOnlyList<UiRect> avoid,
        float canvasWidth = SafeAreaCanvas.PortraitWidth,
        IReadOnlyList<UiRect>? readouts = null,
        float shortEdgePoints = LandscapeLayoutMath.PhoneBaselineShortEdgePoints,
        int rulesFontSize = 21)
    {
        float ch = Math.Max(canvasHeight, SafeAreaCanvas.MinPortraitHeight);
        float minTop = stageTopY;
        float maxBottom = Math.Max(minTop + 120f, hudTopY);
        if (UseBottomRow(ch))
            maxBottom = Math.Max(maxBottom, Math.Min(minTop + ReadingCardScale * CardDefaultHeight, ch - 490f));
        var area = new UiRect(ReadingCardEdgeMargin, minTop, canvasWidth - 2f * ReadingCardEdgeMargin, maxBottom - minTop);
        float points = shortEdgePoints > 0f ? shortEdgePoints : LandscapeLayoutMath.PhoneBaselineShortEdgePoints;
        float readableScale = LandscapeLayoutMath.MinReadableFontPoints * canvasWidth / (rulesFontSize * points);
        return PlaceReadingCard(raisedLocalX, canvasWidth, ch, area, ReadingCardScale, avoid, readouts, readableScale);
    }

    internal static PortraitCardSlot PlaceReadingCard(
        float raisedLocalX,
        float canvasWidth,
        float canvasHeight,
        UiRect area,
        float targetScale,
        IReadOnlyList<UiRect> intents,
        IReadOnlyList<UiRect>? readouts,
        float readableScale = ReadingCardScale)
    {
        float center = canvasWidth * 0.5f;
        float maxScale = Math.Min(targetScale, area.Height / CardDefaultHeight);
        float minScale = Math.Min(maxScale, MinReadingCardScale);
        float compactFloor = UseBottomRow(canvasHeight) ? Math.Clamp(readableScale, 1f, MinReadingCardScale) : MinReadingCardScale;
        int steps = compactFloor < minScale ? 6 : 3;
        IReadOnlyList<UiRect> all = readouts is { Count: > 0 } ? [.. intents, .. readouts] : intents;
        PortraitCardSlot fallback = default;
        float leastCovered = float.PositiveInfinity;
        for (int step = 0; step <= steps; step++)
        {
            float scale = step <= 3 ? Lerp(maxScale, minScale, step / 3f) : Lerp(minScale, compactFloor, (step - 3) / 3f);
            if (float.IsFinite(leastCovered) && scale < readableScale) break;
            var (x, bottom, intentsClear, covered) = ReadingCardPosition(center + raisedLocalX, area, scale, all, intents.Count);
            var slot = new PortraitCardSlot(x - center, bottom - CardDefaultHeight * scale * 0.5f - canvasHeight, scale, 0f, 0);
            if (intentsClear && covered == 0f) return slot;
            if (step == 0) fallback = slot;
            if (intentsClear && covered < leastCovered)
            {
                leastCovered = covered;
                fallback = slot;
            }
            if (maxScale == minScale && steps == 3) break;
        }
        return fallback;
    }

    public static float TargetedAttackLift(float upwardDrag) => Math.Clamp(upwardDrag * 0.5f, 0f, 60f);

    private static (float X, float Bottom, bool IntentsClear, float CoveredReadouts) ReadingCardPosition(
        float proposedX,
        UiRect area,
        float scale,
        IReadOnlyList<UiRect> avoid,
        int intentCount)
    {
        const float gap = 6f;
        float minTop = area.Y, maxBottom = area.Bottom;
        float cardH = CardDefaultHeight * scale;
        float leftHalf = (CardDefaultWidth * 0.5f + ReadingCardCostBadgeOverhang) * scale;
        float rightHalf = CardDefaultWidth * 0.5f * scale;
        float minX = area.X + leftHalf;
        float maxX = Math.Max(minX, area.Right - rightHalf);
        float wantedX = Math.Clamp(proposedX, minX, maxX);

        (float Intents, float Readouts, float Distance) Score(float cx, float bottom)
        {
            var card = new UiRect(cx - leftHalf, bottom - cardH, leftHalf + rightHalf, cardH);
            float intents = 0f, readouts = 0f;
            for (int i = 0; i < avoid.Count; i++)
            {
                float overlap = card.IntersectionArea(avoid[i]);
                if (i < intentCount) intents += overlap;
                else readouts += overlap;
            }
            return (intents, readouts, Math.Abs(cx - wantedX) + 4f * Math.Abs(maxBottom - bottom));
        }

        float bestX = wantedX;
        float bestBottom = maxBottom;
        var best = Score(wantedX, maxBottom);
        if (best.Intents == 0f && best.Readouts == 0f) return (bestX, bestBottom, true, 0f);

        var xCandidates = new List<float>(avoid.Count * 2 + 3) { wantedX, minX, maxX };
        var bCandidates = new List<float>(avoid.Count * 2 + 2) { maxBottom, minTop + cardH };
        for (int i = 0; i < avoid.Count; i++)
        {
            UiRect r = avoid[i];
            float leftOf = r.X - gap - rightHalf;
            if (leftOf >= minX && leftOf <= maxX) xCandidates.Add(leftOf);
            float rightOf = r.Right + gap + leftHalf;
            if (rightOf >= minX && rightOf <= maxX) xCandidates.Add(rightOf);

            float above = r.Y - gap;
            if (above - cardH >= minTop && above <= maxBottom) bCandidates.Add(above);
            float below = r.Bottom + gap + cardH;
            if (below - cardH >= minTop && below <= maxBottom) bCandidates.Add(below);
        }

        foreach (float b in bCandidates)
        {
            if (b - cardH < minTop - 0.5f || b > maxBottom + 0.5f) continue;
            foreach (float cx in xCandidates)
            {
                var score = Score(cx, b);
                if (score.CompareTo(best) >= 0) continue;
                best = score;
                bestX = cx;
                bestBottom = b;
            }
        }
        return (bestX, bestBottom, best.Intents == 0f, best.Readouts);
    }

    public static PortraitHudLayout ComputeHudLayout(
        float canvasHeight,
        bool hasStarCounter = false,
        float safeBottomInset = 0f,
        float canvasWidth = SafeAreaCanvas.PortraitWidth)
    {
        float ch = Math.Max(canvasHeight, SafeAreaCanvas.MinPortraitHeight);
        float extraLift = ExtraBottomLift(safeBottomInset);
        bool bottomRow = UseBottomRow(ch);
        bool narrow = bottomRow && canvasWidth < 1260f;
        // Reserve both rows even while the hand is short so drawing or playing a card cannot move the targets.
        float hudTopY = ch - (bottomRow ? 840f : 1036f) - extraLift;
        float bottomClearance = Math.Max(safeBottomInset, DefaultSafeBottomInset) + PileBottomMarginAboveSafe;
        float pileVisHalf = 40f * PileTargetScale;
        float pileY = ch - bottomClearance - 40f - pileVisHalf;
        float margin = narrow ? 8f : PileSideEdgeMargin;
        float drawShowX = margin + pileVisHalf - 40f;
        float discardShowX = canvasWidth - margin - pileVisHalf - 40f;

        float controlsTop = bottomRow ? ch - bottomClearance - 144f : hudTopY;
        float side = bottomRow ? margin + 2f * pileVisHalf : 0f;
        float endTurnShowX = canvasWidth - side - HudEdgeMargin - 110f * (1f + EndTurnTargetScale);

        return new PortraitHudLayout(
            HudTopY: hudTopY,
            EnergyContainerX: side + (narrow ? 6f : 36f),
            EnergyContainerY: controlsTop + 8f,
            EnergyScale: narrow ? 1f : 1.12f,
            StarX: side + (narrow ? 114f : 152f),
            StarY: controlsTop + 12f,
            StarScale: 0.88f,
            ExhaustShowX: side + (narrow ? (hasStarCounter ? 225f : 166f) : (hasStarCounter ? 292f : 198f)),
            ExhaustShowY: controlsTop + 28f,
            ExhaustHideX: -180f,
            ExhaustScale: PileTargetScale,
            EndTurnShowX: endTurnShowX,
            EndTurnShowY: controlsTop + 27f,
            EndTurnHideX: canvasWidth + 50f,
            EndTurnScale: EndTurnTargetScale,
            DrawShowX: drawShowX,
            DrawShowY: pileY,
            DrawHideX: -160f,
            DrawHideY: ch + 40f,
            DiscardShowX: discardShowX,
            DiscardShowY: pileY,
            DiscardHideX: canvasWidth + 80f,
            DiscardHideY: ch + 40f,
            PileScale: PileTargetScale);
    }

    public static PortraitCreatureSlot[] ComputeAllyStageSlots(
        int playerCount,
        int petCount,
        bool hasOrbs,
        float stageTopY,
        float hudTopY,
        bool compact)
    {
        int pCount = Math.Max(0, playerCount);
        int pets = Math.Max(0, petCount);
        var slots = new PortraitCreatureSlot[pCount + pets];
        if (slots.Length == 0)
            return slots;

        float frontFeetY = ComputeFrontFeetY(hudTopY, compact);
        float upperFeetY = Math.Max(stageTopY + 320f, frontFeetY - (compact ? 210f : 250f));

        if (pCount == 1 && pets == 0)
        {
            // The lone player stays near the left edge, so the enemies get the rest of the width.
            float feetY = frontFeetY - (hasOrbs ? 10f : 20f);
            slots[0] = new PortraitCreatureSlot(LonePlayerX, feetY, compact ? 1.00f : 1.16f, 1);
            return slots;
        }

        if (pCount == 1 && pets >= 1)
        {
            // Stack hero upper-left and pets (such as Osty) below-right inside the left ally column (X <= 395).
            slots[0] = new PortraitCreatureSlot(154f, upperFeetY, compact ? 0.92f : 1.02f, 0);
            for (int i = 0; i < pets; i++)
            {
                float petX = i == 0 ? 326f : Math.Max(126f, 326f - i * 165f);
                float petY = frontFeetY + 4f + (i > 1 ? -110f : 0f);
                slots[1 + i] = new PortraitCreatureSlot(petX, petY, i == 0 ? (compact ? 0.88f : 0.98f) : 0.82f, 1);
            }
            return slots;
        }

        // Co-op multi-player + optional pets in 2-column left stagger.
        int total = slots.Length;
        int backCount = total / 2;
        int frontCount = total - backCount;
        for (int i = 0; i < total; i++)
        {
            bool back = i < backCount;
            int col = back ? i : i - backCount;
            int rowLen = back ? backCount : frontCount;
            float t = rowLen <= 1 ? 0.5f : (float)col / (rowLen - 1);
            float minX = back ? 140f : 160f;
            float maxX = back ? 330f : 350f;
            float x = rowLen <= 1 ? (minX + maxX) * 0.5f : Lerp(minX, maxX, t);
            float y = back ? upperFeetY : frontFeetY;
            slots[i] = new PortraitCreatureSlot(x, y, compact ? 0.84f : 0.94f, back ? 0 : 1);
        }

        return slots;
    }

    public static PortraitCreatureSlot[] ComputeEnemyStageSlots(
        int enemyCount,
        float stageTopY,
        float hudTopY,
        bool compact)
    {
        int count = Math.Max(0, enemyCount);
        var slots = new PortraitCreatureSlot[count];
        if (count == 0)
            return slots;

        float frontFeetY = ComputeFrontFeetY(hudTopY, compact);

        if (count == 1)
        {
            slots[0] = new PortraitCreatureSlot(755f, frontFeetY - 12f, compact ? 1.18f : 1.38f, 1);
            return slots;
        }

        if (count == 2)
        {
            float rearFeetY = Math.Max(stageTopY + 310f, frontFeetY - (compact ? 170f : 240f));
            slots[0] = new PortraitCreatureSlot(590f, frontFeetY - 4f, compact ? 1.06f : 1.24f, 1);
            slots[1] = new PortraitCreatureSlot(900f, rearFeetY, compact ? 1.00f : 1.18f, 0);
            return slots;
        }

        if (count == 3)
        {
            slots[0] = new PortraitCreatureSlot(525f, frontFeetY, compact ? 1.00f : 1.16f, 1);
            float rearFeetY = HighestMiddleFeetY(frontFeetY, stageTopY, compact);
            slots[1] = new PortraitCreatureSlot(740f, rearFeetY, compact ? 0.96f : 1.12f, 0);
            slots[2] = new PortraitCreatureSlot(935f, frontFeetY - 14f, compact ? 1.00f : 1.16f, 1);
            return slots;
        }

        // A rear bar can sit above the front attacks or below them. Avoid the gap between those positions.
        float lift = frontFeetY - (stageTopY + 300f);
        float backFeetY = frontFeetY - Math.Min(lift, lift >= 350f ? 418f : 174f);
        if (count == 4)
        {
            float frontScale = compact ? 0.96f : 1.10f;
            float backScale = compact ? 0.92f : 1.06f;
            slots[0] = new PortraitCreatureSlot(505f, frontFeetY, frontScale, 1);
            slots[1] = new PortraitCreatureSlot(645f, backFeetY, backScale, 0);
            slots[2] = new PortraitCreatureSlot(815f, frontFeetY, frontScale, 1);
            slots[3] = new PortraitCreatureSlot(945f, backFeetY, backScale, 0);
            return slots;
        }

        if (count == 5)
        {
            float frontScale = compact ? 0.90f : 1.04f;
            float backScale = compact ? 0.86f : 1.00f;
            slots[0] = new PortraitCreatureSlot(490f, frontFeetY, frontScale, 1);
            slots[1] = new PortraitCreatureSlot(602f, backFeetY, backScale, 0);
            slots[2] = new PortraitCreatureSlot(715f, frontFeetY, frontScale, 1);
            slots[3] = new PortraitCreatureSlot(828f, backFeetY, backScale, 0);
            slots[4] = new PortraitCreatureSlot(940f, frontFeetY, frontScale, 1);
            return slots;
        }

        // 6+ enemies: strictly left-to-right alternating front/back stagger matching desktop PositionEnemies parity.
        float largeFrontScale = compact ? 0.90f : 1.04f;
        float largeBackScale = compact ? 0.86f : 1.00f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / (count - 1);
            float x = Lerp(490f, 955f, t);
            bool front = (i % 2) == 0;
            slots[i] = new PortraitCreatureSlot(
                x,
                front ? frontFeetY : backFeetY,
                front ? largeFrontScale : largeBackScale,
                front ? 1 : 0);
        }

        return slots;
    }

    private static float HighestMiddleFeetY(float frontFeetY, float stageTopY, bool compact)
    {
        // With two full relic rows, leave room for the rear powers above the front order badges.
        float top = Math.Clamp(frontFeetY - 110f, stageTopY + 236f, stageTopY + 265f);
        return Math.Max(top, frontFeetY - (compact ? 275f : 405f));
    }

    private static float MiddleOfThreeMinLift(bool compact) => compact ? 170f : 240f;

    /// <summary>How far below an enemy's feet its health bar reaches.</summary>
    public const float HealthBarDrop = 40f;

    /// <summary>
    /// Where the middle of three enemies stands: its health bar just above the intents over the taller of the two in front
    /// (whose heads are at <paramref name="frontHeadTopY"/>), no lower than the back of two enemies and no higher than
    /// <see cref="ComputeEnemyStageSlots"/> puts it. Behind short enemies it stays near the floor; behind tall ones it
    /// keeps clear of their intents.
    /// </summary>
    public static float GroundedMiddleFeetY(float frontFeetY, float frontHeadTopY, float stageTopY, float intentBandHeight, bool compact)
    {
        float clear = frontHeadTopY - intentBandHeight - HealthBarDrop;
        float feetY = Math.Min(clear, frontFeetY - MiddleOfThreeMinLift(compact));
        return Math.Max(HighestMiddleFeetY(frontFeetY, stageTopY, compact), feetY);
    }

    /// <summary>
    /// Synchronizes portrait enemy slot assignments from living enemies and their captured desktop X positions.
    /// Initial layouts (or full replacements with no survivors) sort stably by <c>DesktopX</c> ascending.
    /// Dead enemies leave <c>0</c> holes so survivors stay in place; newly summoned enemies reuse freed holes
    /// before appending so survivors keep their slot indices and front/back depth.
    /// </summary>
    public static ulong[] SyncEnemySlots(
        IReadOnlyList<ulong> existingSlots,
        IReadOnlyList<EnemyDesktopEntry> currentEnemies)
    {
        if (currentEnemies.Count == 0)
            return Array.Empty<ulong>();

        var desktopXById = new Dictionary<ulong, float>(currentEnemies.Count);
        var uniqueCurrent = new List<(EnemyDesktopEntry Entry, int Order)>(currentEnemies.Count);
        for (int i = 0; i < currentEnemies.Count; i++)
        {
            EnemyDesktopEntry entry = currentEnemies[i];
            if (entry.Id == 0 || !desktopXById.TryAdd(entry.Id, entry.DesktopX))
                continue;
            uniqueCurrent.Add((entry, i));
        }

        if (uniqueCurrent.Count == 0)
            return Array.Empty<ulong>();

        var result = new List<ulong>(Math.Max(existingSlots.Count, uniqueCurrent.Count));
        var survivorIds = new HashSet<ulong>();
        var holes = new List<int>();
        for (int i = 0; i < existingSlots.Count; i++)
        {
            ulong id = existingSlots[i];
            if (id != 0 && desktopXById.ContainsKey(id) && survivorIds.Add(id))
            {
                result.Add(id);
            }
            else
            {
                result.Add(0);
                holes.Add(i);
            }
        }

        if (survivorIds.Count == 0)
        {
            uniqueCurrent.Sort(CompareDesktopEntries);
            var fresh = new ulong[uniqueCurrent.Count];
            for (int i = 0; i < uniqueCurrent.Count; i++)
                fresh[i] = uniqueCurrent[i].Entry.Id;
            return fresh;
        }

        var summons = new List<(EnemyDesktopEntry Entry, int Order)>();
        for (int i = 0; i < uniqueCurrent.Count; i++)
        {
            if (!survivorIds.Contains(uniqueCurrent[i].Entry.Id))
                summons.Add(uniqueCurrent[i]);
        }

        if (summons.Count == 0)
            return result.ToArray();

        summons.Sort(CompareDesktopEntries);
        int minHolePos = 0;
        for (int s = 0; s < summons.Count; s++)
        {
            EnemyDesktopEntry summon = summons[s].Entry;
            int holesLeft = holes.Count - minHolePos;
            int summonsLeft = summons.Count - s;
            if (holesLeft <= 0)
            {
                result.Add(summon.Id);
                continue;
            }

            int chosenHolePos;
            if (holesLeft <= summonsLeft)
            {
                chosenHolePos = minHolePos;
            }
            else
            {
                int maxHolePos = holes.Count - summonsLeft;
                chosenHolePos = FindBestHolePos(result, holes, minHolePos, maxHolePos, desktopXById, summon.DesktopX);
            }

            result[holes[chosenHolePos]] = summon.Id;
            minHolePos = chosenHolePos + 1;
        }

        return result.ToArray();
    }

    private static int CompareDesktopEntries(
        (EnemyDesktopEntry Entry, int Order) a,
        (EnemyDesktopEntry Entry, int Order) b)
    {
        int cmp = a.Entry.DesktopX.CompareTo(b.Entry.DesktopX);
        return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
    }

    private static int FindBestHolePos(
        List<ulong> slots,
        List<int> holes,
        int minHolePos,
        int maxHolePos,
        Dictionary<ulong, float> desktopXById,
        float summonDesktopX)
    {
        int bestPos = minHolePos;
        int bestInversions = int.MaxValue;
        for (int h = minHolePos; h <= maxHolePos; h++)
        {
            int slotIndex = holes[h];
            int inversions = 0;
            for (int j = 0; j < slots.Count; j++)
            {
                ulong otherId = slots[j];
                if (otherId == 0 || !desktopXById.TryGetValue(otherId, out float otherX))
                    continue;
                if (j < slotIndex && otherX > summonDesktopX)
                    inversions++;
                else if (j > slotIndex && otherX < summonDesktopX)
                    inversions++;
            }

            if (inversions < bestInversions)
            {
                bestInversions = inversions;
                bestPos = h;
            }
        }
        return bestPos;
    }

    /// <summary>Where a lone player stands (its feet), in canvas units from the left edge.</summary>
    public const float LonePlayerX = 160f;

    /// <summary>Default portrait orb manager scale inside an ally creature.</summary>
    public const float PortraitOrbMaxScale = 0.68f;

    /// <summary>Minimum portrait orb manager scale used when an ally holds many orb slots in a narrow column.</summary>
    public const float PortraitOrbMinScale = 0.50f;

    /// <summary>Visual half-width of a single orb (outline, reticle and glow) in orb-local units.</summary>
    public const float OrbVisualHalfWidth = 44f;

    /// <summary>Horizontal margin kept between the outermost orb visual edge and the portrait canvas side edges.</summary>
    public const float OrbEdgeMargin = 24f;

    /// <summary>How far a creature's Block shield reaches left of its health bar left edge, in canvas units.</summary>
    public const float BlockShieldLeftOverhang = 34f;

    /// <summary>
    /// Computes portrait orb manager scale and creature-local X position so every orb slot stays inside
    /// <c>[minCanvasX, maxCanvasX]</c>, preventing the leftmost orb from clipping off the left edge.
    /// </summary>
    public static PortraitOrbLayout ComputeOrbManagerLayout(
        int orbCapacity,
        bool isLocal,
        float creatureCanvasX,
        float creatureScale,
        float desktopOrbLocalX,
        float minCanvasX = OrbEdgeMargin,
        float maxCanvasX = 460f)
    {
        float safeCreatureScale = Math.Max(0.05f, creatureScale);
        if (orbCapacity <= 0)
            return new PortraitOrbLayout(PortraitOrbMaxScale, desktopOrbLocalX);

        // Matches NOrbManager.TweenLayout: radius lerps 225..300 across 3..10 slots (* 0.75 for non-local allies),
        // with slot 0 rightmost at -150 deg (+cos 30) and the last slot leftmost at -25 deg (-cos 25).
        float radius = (225f + 75f * ((orbCapacity - 3f) / 7f)) * (isLocal ? 1f : 0.75f);
        float rightCenterX = 0.8660254f * radius;
        float leftCenterX = orbCapacity == 1 ? rightCenterX : -0.9063078f * radius;
        float orbHalf = OrbVisualHalfWidth * (isLocal ? 1f : 0.85f);
        float arcLeft = leftCenterX - orbHalf;
        float arcRight = rightCenterX + orbHalf;
        float arcSpan = Math.Max(1f, arcRight - arcLeft);

        float bandMin = Math.Max(OrbEdgeMargin, minCanvasX);
        float bandMax = Math.Max(bandMin + 120f, Math.Min(SafeAreaCanvas.PortraitWidth - OrbEdgeMargin, maxCanvasX));
        float availCanvas = bandMax - bandMin;

        float orbScale = Math.Clamp(availCanvas / (arcSpan * safeCreatureScale), PortraitOrbMinScale, PortraitOrbMaxScale);
        float minLocalX = (bandMin - creatureCanvasX) / safeCreatureScale - arcLeft * orbScale;
        float maxLocalX = (bandMax - creatureCanvasX) / safeCreatureScale - arcRight * orbScale;
        float localX = minLocalX <= maxLocalX
            ? Math.Clamp(desktopOrbLocalX, minLocalX, maxLocalX)
            : (minLocalX + maxLocalX) * 0.5f;
        return new PortraitOrbLayout(orbScale, localX);
    }

    /// <summary>The right end of the enemies' stage: their hit boxes end here.</summary>
    public const float EnemyStageRight = 1072f;

    /// <summary>
    /// The least horizontal gap between a lone player's hit box and the nearest enemy's in portrait, so the two sides do not
    /// touch while a group of enemies still has the width to stay large.
    /// </summary>
    public const float PlayerEnemyGap = 120f;

    /// <summary>
    /// Where the enemies' hit boxes may start: a full gap right of the player's hit box, and half a gap right of every
    /// other ally's (pets and other players), never left of <paramref name="minimum"/>. Whole units, so the layout holds
    /// still from frame to frame.
    /// </summary>
    public static float EnemyStageLeft(float playersHitRight, float alliesHitRight, float minimum) =>
        MathF.Round(Math.Max(minimum, Math.Max(playersHitRight + PlayerEnemyGap, alliesHitRight + PlayerEnemyGap * 0.5f)));

    /// <summary>
    /// How much a group of enemies is drawn smaller and nearer the right edge (<see cref="SqueezeEnemySlot"/>) so the
    /// leftmost hit box starts at <paramref name="enemyLeft"/>: 1 when it already does.
    /// </summary>
    public static float EnemyGroupSqueeze(float leftmostHitLeft, float enemyLeft)
    {
        if (leftmostHitLeft >= enemyLeft || EnemyStageRight - leftmostHitLeft < 1f)
            return 1f;
        return Math.Clamp((EnemyStageRight - enemyLeft) / (EnemyStageRight - leftmostHitLeft), 0.5f, 1f);
    }

    /// <summary>
    /// An enemy's slot drawn <paramref name="k"/> times as large and <paramref name="k"/> times as far from the stage's
    /// right end: with its size limits scaled by the same factor, every hit box edge moves to that end by
    /// <paramref name="k"/>, so the group keeps its arrangement.
    /// </summary>
    public static PortraitCreatureSlot SqueezeEnemySlot(PortraitCreatureSlot slot, float k) =>
        k >= 1f ? slot : slot with { CanvasX = EnemyStageRight - (EnemyStageRight - slot.CanvasX) * k, BaseScale = slot.BaseScale * k };

    /// <summary>
    /// How tall a short creature is drawn at most by <see cref="FitCreatureScale"/>'s growth: about the player's height, so
    /// small critters keep their size against the player while filling more of the stage.
    /// </summary>
    public static float CreatureGrowHeight(bool compact) => compact ? 260f : 300f;

    /// <summary>
    /// How tall short enemies grow in a group with a back row standing <paramref name="backRowLift"/> above the front (four
    /// or more): a front enemy's intents must stay under the back row's health bars, and one in the back is not drawn
    /// larger than the same creature in front.
    /// </summary>
    public static float GrowHeightUnderBackRow(float backRowLift, float intentBandHeight, bool compact) =>
        Math.Min(CreatureGrowHeight(compact), backRowLift - intentBandHeight - HealthBarDrop);

    /// <summary>The most a short creature grows past its slot's scale.</summary>
    public const float MaxCreatureGrow = 1.30f;

    /// <summary>
    /// The slot's scale, grown for a creature drawn shorter than <paramref name="growToHeight"/> (toward that height, by at
    /// most <see cref="MaxCreatureGrow"/>), then held inside the allowed box. A creature already that tall keeps the slot's
    /// scale, so large enemies and bosses do not grow, and a taller creature is never drawn shorter than a shorter one.
    /// </summary>
    public static float FitCreatureScale(
        float baseScale,
        float boundsWidth,
        float boundsHeight,
        float maxAllowedWidth,
        float maxAllowedHeight,
        float growToHeight = 0f)
    {
        float scale = baseScale;
        if (growToHeight > 0f && boundsHeight > 1f)
            scale = Math.Max(baseScale, Math.Min(growToHeight / boundsHeight, baseScale * MaxCreatureGrow));
        if (boundsWidth > 1f && maxAllowedWidth > 1f)
            scale = Math.Min(scale, maxAllowedWidth / boundsWidth);
        if (boundsHeight > 1f && maxAllowedHeight > 1f)
            scale = Math.Min(scale, maxAllowedHeight / boundsHeight);
        return Math.Clamp(scale, 0.45f, 1.50f);
    }

    /// <summary>
    /// Adjusts clamped enemy visual centre X positions so living enemies stay strictly left-to-right
    /// (<c>centers[i] &gt;= centers[i - 1] + minStep</c> where space allows) while staying within each enemy's
    /// <c>[minCenters[i], maxCenters[i]]</c> hit-box bounds.
    /// </summary>
    public static void EnforceMonotonicCenters(
        Span<float> centers,
        ReadOnlySpan<float> minCenters,
        ReadOnlySpan<float> maxCenters,
        float minStep = 40f)
    {
        int n = centers.Length;
        if (n <= 1)
            return;

        float step = Math.Max(1f, minStep);

        for (int i = n - 1; i >= 1; i--)
        {
            float maxLeft = centers[i] - step;
            if (centers[i - 1] > maxLeft)
                centers[i - 1] = Math.Max(minCenters[i - 1], maxLeft);
        }

        for (int i = 1; i < n; i++)
        {
            float minRight = centers[i - 1] + step;
            if (centers[i] < minRight)
                centers[i] = Math.Min(maxCenters[i], minRight);
        }

        bool strictlyOrdered = true;
        for (int i = 1; i < n; i++)
        {
            if (centers[i] <= centers[i - 1])
            {
                strictlyOrdered = false;
                break;
            }
        }

        if (!strictlyOrdered)
        {
            float lo = minCenters[0];
            float hi = Math.Max(lo + (n - 1), maxCenters[n - 1]);
            for (int i = 0; i < n; i++)
                centers[i] = Lerp(lo, hi, (float)i / (n - 1));
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
