using System;
using System.Collections.Generic;
using System.Linq;

namespace STS2Mobile.Platform;

public readonly record struct LandscapeSafeBounds(
    float Left,
    float Top,
    float Right,
    float Bottom,
    float CanvasWidth,
    float CanvasHeight,
    float ShortEdgePoints = LandscapeLayoutMath.PhoneBaselineShortEdgePoints)
{
    public float Width => Math.Max(0f, Right - Left);
    public float Height => Math.Max(0f, Bottom - Top);
    public float CenterX => Left + Width * 0.5f;
    public float CenterY => Top + Height * 0.5f;
    public float EffectiveUnitsPerPoint => CanvasHeight / Math.Max(200f, ShortEdgePoints > 0f ? ShortEdgePoints : LandscapeLayoutMath.PhoneBaselineShortEdgePoints);
    public float TouchTarget => MathF.Ceiling(LandscapeLayoutMath.MinTargetPoints * EffectiveUnitsPerPoint);
    public float ReadableFontUnits => MathF.Ceiling(LandscapeLayoutMath.MinReadableFontPoints * EffectiveUnitsPerPoint);
    public float PhoneScaleFactor => LandscapeLayoutMath.PhoneScaleFactorFor(ShortEdgePoints);
    public bool IsDesktopSized => ShortEdgePoints >= LandscapeLayoutMath.DesktopShortEdgePoints;
}

/// <summary>
/// How a landscape event page's text block is fitted above the safe bottom: the column widened into the free space on its
/// right (and the gap above the options dropped), the description's font size, and, when even the smallest readable size
/// does not fit, the height of a description that scrolls (0 while it grows to its text).
/// </summary>
public readonly record struct EventTextFit(bool Wide, int FontSize, float ScrollHeight)
{
    public bool Scrolls => ScrollHeight > 0f;
}

public readonly record struct LandscapeCombatHudLayout(
    float DrawShowX,
    float DrawShowY,
    float DrawHideX,
    float DrawHideY,
    float DiscardShowX,
    float DiscardShowY,
    float DiscardHideX,
    float DiscardHideY,
    float ExhaustShowX,
    float ExhaustShowY,
    float ExhaustHideX,
    float PileScale,
    float EnergyX,
    float EnergyY,
    float EnergyScale,
    float StarX,
    float StarY,
    float StarScale,
    float FoolX,
    float FoolY,
    float EndTurnShowX,
    float EndTurnShowY,
    float EndTurnHideX,
    float EndTurnScale,
    UiRect EndTurnTarget,
    float PingShowX,
    float PingShowY,
    float PingHideX,
    float HandLeft,
    float HandRight,
    float HandBottomY);

public readonly record struct LandscapeTopBarMetrics(
    float BarHeight,
    float BgBottom,
    float LeftOffset,
    float RightInset,
    float RightWidth,
    float ButtonWidth,
    float PotionSlotSize,
    float PotionPictureScale,
    float RelicTopY,
    float RelicSize,
    float RelicLeftOffset,
    float RelicRightInset);

public readonly record struct LandscapeMapLegendMetrics(
    float PillX,
    float PillY,
    float PillWidth,
    float PillHeight,
    float DrawerX,
    float DrawerY,
    float DrawerScale);

public readonly record struct LandscapeShopMetrics(
    float Scale,
    float VisualTop,
    float PivotX,
    float PivotY,
    float OffsetLeft,
    float OffsetRight,
    float BackButtonX,
    float BackButtonY);

public readonly record struct LandscapeShopBuyDock(
    UiRect BuyRect,
    UiRect? DetailRect);

public readonly record struct LandscapeChooseCardMetrics(
    float RowScale,
    float RowOffsetX,
    float RowOffsetY,
    float BannerLift,
    float ButtonRowCentreXOffset,
    float ButtonRowCentreYOffset,
    float ButtonRowWidth);

public readonly record struct LandscapeGridMetrics(
    float Scale,
    float Left,
    float Top,
    float VirtualWidth,
    float VirtualHeight,
    float ScrollInsetLeft,
    float ScrollInsetRight,
    float SortRowTop,
    float SortRowHeight);

public readonly record struct LandscapeMainMenuMetrics(
    float LogoOffsetX,
    float LogoOffsetY,
    float ButtonsOffsetLeft,
    float ButtonsOffsetRight,
    float ButtonsOffsetTop,
    float ButtonsOffsetBottom,
    float RowHeight,
    int FontSize);

public readonly record struct LandscapeCharSelectMetrics(
    float CharButtonsScale,
    float CharRowBottomY,
    float CharRowTopY,
    float AscensionBottomY,
    float AscensionTopY,
    float InfoPanelX,
    float InfoPanelY,
    float InfoPanelScale,
    float CornerButtonBottomY);

public readonly record struct LandscapeCornerButtonPlacement(
    float ShowX,
    float ShowY,
    float HideX);

public readonly record struct LandscapeSettingsMetrics(
    float Scale,
    float TabsTop,
    float TabsHeight,
    float TabsLeft,
    float TabsWidth,
    float RowsTop,
    float RowsBottomInset,
    float PanelLeft,
    float PanelWidth,
    float ScrollbarLeft);

public readonly record struct LandscapeModeSubmenuMetrics(
    float Scale,
    float OffsetDeltaX,
    float OffsetDeltaY,
    float VisualLeft,
    float VisualTop,
    float VisualRight,
    float VisualBottom);

/// <summary>
/// A loot row grown by <paramref name="Grow"/> in both directions, so its picture keeps its proportions: its size and
/// label font in the panel's own units, and how much wider the panel gets to hold it.
/// </summary>
public readonly record struct LandscapeRewardRows(float Grow, float RowWidth, float RowHeight, int FontSize, float ExtraWidth);

public readonly record struct LandscapeRewardsMetrics(
    float Scale,
    float OffsetTop,
    float OffsetBottom,
    float BannerTop,
    float PanelBottom);

public readonly record struct HitPadGrowth(float Left, float Top, float Right, float Bottom);

public readonly record struct LocalRect(float Left, float Top, float Right, float Bottom);

public readonly record struct ControlTransformStep(
    float PosX,
    float PosY,
    float PivotX,
    float PivotY,
    float ScaleX,
    float ScaleY);

/// <summary>
/// Pure landscape phone geometry helpers for Safe Area and Full Screen canvases.
/// Kept free of engine types so layout invariants can be verified directly on the host.
/// </summary>
public static class LandscapeLayoutMath
{
    public const float PhoneBaselineShortEdgePoints = 375f;
    public const float DesktopShortEdgePoints = 550f;
    public const float UnitsPerPoint = 1080f / PhoneBaselineShortEdgePoints;
    public const float MinTargetPoints = 44f;
    public const float MinReadableFontPoints = 11f;
    public const float MinTarget = 127f;
    public const float MinReadableFontUnits = 32f;
    public const float MinBottomClearance = 44f;
    /// <summary>Standard iOS landscape Home-indicator inset (~20 pt on a 375 pt / 1080 canvas).</summary>
    public const float LandscapeHomeIndicatorInset = 58f;

    public const float CardWidth = PortraitCombatMath.CardDefaultWidth;
    public const float CardHeight = PortraitCombatMath.CardDefaultHeight;

    public const float TopBarHeight = 92f;
    public const float TopBarBgBottom = 100f;
    public const float TopBarGroupGap = 30f;
    public const float RelicSize = 74f;
    public const float RelicGap = 4f;
    public const float RelicPitch = RelicSize + RelicGap;
    public const float RelicBandBottom = MinTarget + RelicPitch;

    public const float PileButtonSize = 80f;
    public const float PileScale = 1.18f;
    public const float EndTurnWidth = 220f;
    public const float EndTurnHeight = 90f;
    public const float EndTurnScale = 1.075f;
    public const float EnergySize = 128f;
    public const float StarSize = 128f;
    public const float EnergyScale = 1.0f;
    public const float StarScale = 0.96f;

    public const float MapLegendPillWidth = 176f;
    public const float MapLegendPillHeight = 80f;
    public const float MapLegendMaxScale = 1.24f;
    public const float MapPointScale = 1.12f;
    public static float MapLegendBottom(LandscapeSafeBounds safe) =>
        safe.Bottom - Math.Max(120f, safe.TouchTarget + 28f);

    public const float LandscapeTipScale = 1.10f;

    public static float PhoneScaleFactorFor(float shortEdgePoints)
    {
        if (shortEdgePoints <= 0f) return 1f;
        return Math.Clamp(
            (DesktopShortEdgePoints - shortEdgePoints) / (DesktopShortEdgePoints - PhoneBaselineShortEdgePoints),
            0f,
            1f);
    }

    public static float ScaleForPhone(float desktopValue, float phoneValue, float phoneScaleFactor) =>
        desktopValue + (phoneValue - desktopValue) * Math.Clamp(phoneScaleFactor, 0f, 1f);

    public static int ScaleForPhone(int desktopValue, int phoneValue, float phoneScaleFactor) =>
        (int)MathF.Round(ScaleForPhone((float)desktopValue, (float)phoneValue, phoneScaleFactor));

    public static float MapPointScaleFor(LandscapeSafeBounds safe) =>
        ScaleForPhone(1.0f, MapPointScale, safe.PhoneScaleFactor);

    public static float ReadingCardScaleFor(LandscapeSafeBounds safe) =>
        ScaleForPhone(1.12f, ReadingCardScale, safe.PhoneScaleFactor);

    public static LandscapeSafeBounds ComputeSafeBounds(
        float canvasWidth,
        float canvasHeight,
        float displaySafeLeft,
        float displaySafeTop,
        float displaySafeRight,
        float displaySafeBottom,
        double sideInsetFraction,
        ScreenFit fit,
        float shortEdgePoints = 0f)
    {
        float cw = Math.Max(1f, canvasWidth);
        float ch = Math.Max(1f, canvasHeight);
        float fullScreenSide = fit == ScreenFit.FullScreen && sideInsetFraction > 0 && sideInsetFraction < 0.45
            ? MathF.Ceiling(cw * (float)sideInsetFraction)
            : 0f;

        // A camera on just one edge leaves the opposite edge usable. Only fall back to both sides while the
        // display is still reporting portrait insets.
        if (Math.Max(displaySafeLeft, cw - displaySafeRight) >= fullScreenSide - 1f) fullScreenSide = 0f;
        float safeLeft = Math.Clamp(Math.Max(displaySafeLeft, fullScreenSide), 0f, cw * 0.4f);
        float safeRight = Math.Clamp(Math.Min(displaySafeRight, cw - fullScreenSide), cw * 0.6f, cw);

        // After programmatic portrait-to-landscape rotation, iOS can leave UIView.safeAreaInsets
        // frozen at portrait values (top=44 pt notch, bottom=34 pt), creating a phantom top inset
        // and an overly high bottom edge in landscape. Detect that unrotated portrait report and
        // substitute the true landscape top (0) and Home-indicator clearance.
        bool unrotatedPortraitInsets = cw > ch && displaySafeTop > ch * 0.06f;
        float safeTop = unrotatedPortraitInsets
            ? 0f
            : Math.Clamp(displaySafeTop, 0f, ch * 0.25f);
        float safeBottom = unrotatedPortraitInsets
            ? ch - LandscapeHomeIndicatorInset
            : Math.Clamp(displaySafeBottom, ch * 0.65f, ch);

        // Keep interactive controls clear of the bottom Home indicator even when the display reports zero inset.
        float bottom = Math.Min(safeBottom, ch - MinBottomClearance);
        float resolvedShortEdge = shortEdgePoints > 0f ? shortEdgePoints : PhoneBaselineShortEdgePoints;

        return new LandscapeSafeBounds(safeLeft, safeTop, safeRight, bottom, cw, ch, resolvedShortEdge);
    }

    public static HitPadGrowth ComputeHitPadGrowth(
        float localWidth,
        float localHeight,
        float scaleX,
        float scaleY,
        float minCanvasWidth,
        float minCanvasHeight,
        float canvasTopY,
        bool clampTopToZero,
        float topLimit = 0f,
        float bottomLimit = float.PositiveInfinity)
    {
        if (scaleX < 0.01f || scaleY < 0.01f)
            return new HitPadGrowth(0f, 0f, 0f, 0f);
        float extraX = Math.Max(0f, minCanvasWidth / scaleX - localWidth);
        float extraY = Math.Max(0f, minCanvasHeight / scaleY - localHeight);
        float growLeft = extraX * 0.5f;
        float growRight = extraX * 0.5f;
        float growTop = extraY * 0.5f;
        float growBottom = extraY * 0.5f;
        if (clampTopToZero && extraY > 0f)
        {
            float maxTop = Math.Max(0f, (canvasTopY - topLimit) / scaleY);
            if (growTop > maxTop)
            {
                growTop = maxTop;
                growBottom = extraY - growTop;
            }
        }
        float maxBottom = Math.Max(0f, (bottomLimit - canvasTopY) / scaleY - localHeight);
        if (growBottom > maxBottom)
        {
            growBottom = maxBottom;
            growTop = extraY - growBottom;
        }
        return new HitPadGrowth(growLeft, growTop, growRight, growBottom);
    }

    public static bool TryMapRectToDescendantSpace(
        LocalRect targetRect,
        ReadOnlySpan<ControlTransformStep> steps,
        out LocalRect descendantRect)
    {
        float x0 = targetRect.Left;
        float y0 = targetRect.Top;
        float x1 = targetRect.Right;
        float y1 = targetRect.Bottom;
        for (int i = 0; i < steps.Length; i++)
        {
            ControlTransformStep s = steps[i];
            if (MathF.Abs(s.ScaleX) < 0.01f || MathF.Abs(s.ScaleY) < 0.01f)
            {
                descendantRect = default;
                return false;
            }
            x0 = (x0 - s.PosX - s.PivotX) / s.ScaleX + s.PivotX;
            x1 = (x1 - s.PosX - s.PivotX) / s.ScaleX + s.PivotX;
            y0 = (y0 - s.PosY - s.PivotY) / s.ScaleY + s.PivotY;
            y1 = (y1 - s.PosY - s.PivotY) / s.ScaleY + s.PivotY;
        }
        descendantRect = new LocalRect(
            Math.Min(x0, x1),
            Math.Min(y0, y1),
            Math.Max(x0, x1),
            Math.Max(y0, y1));
        return true;
    }

    public static LandscapeTopBarMetrics ComputeTopBar(LandscapeSafeBounds safe, int potionCount, bool hasTimer)
    {
        float p = safe.PhoneScaleFactor;
        float barHeight = MathF.Round(ScaleForPhone(84f, TopBarHeight, p));
        float bgBottom = MathF.Round(barHeight + 8f);
        float leftPad = safe.Left + 10f;
        float rightInset = (safe.CanvasWidth - safe.Right) + 10f;
        float buttonWidth = MathF.Round(ScaleForPhone(80f, 102f, p));
        float rightWidth = 3f * buttonWidth + 8f + (hasTimer ? 132f : 0f);
        int slots = Math.Clamp(potionCount, 1, 6);
        float phoneSlot = slots <= 3 ? 84f : slots == 4 ? 78f : 72f;
        float slotSize = MathF.Round(ScaleForPhone(60f, phoneSlot, p));
        float pictureScale = (slotSize / 60f) * 0.90f;
        float relicTopY = Math.Max(barHeight + 20f, Math.Min(safe.TouchTarget - 4f, TopBarBgBottom + 23f));
        float relicSize = MathF.Round(ScaleForPhone(68f, RelicSize, p));

        return new LandscapeTopBarMetrics(
            BarHeight: barHeight,
            BgBottom: bgBottom,
            LeftOffset: leftPad,
            RightInset: rightInset,
            RightWidth: rightWidth,
            ButtonWidth: buttonWidth,
            PotionSlotSize: slotSize,
            PotionPictureScale: pictureScale,
            RelicTopY: relicTopY,
            RelicSize: relicSize,
            RelicLeftOffset: safe.Left + 16f,
            RelicRightInset: (safe.CanvasWidth - safe.Right) + 16f);
    }

    public static LandscapeCombatHudLayout ComputeCombatHud(LandscapeSafeBounds safe, bool hasStarCounter)
    {
        float p = safe.PhoneScaleFactor;
        float pileScale = ScaleForPhone(1.0f, PileScale, p);
        float endTurnScale = ScaleForPhone(1.0f, EndTurnScale, p);
        float energyScale = EnergyScale;
        float starScale = ScaleForPhone(1.0f, StarScale, p);

        // Piles scale around their (40, 40) pivot inside an 80x80 box: visual overhang on each side is 40 * (pileScale - 1).
        float pileHalf = PileButtonSize * 0.5f;
        float pileVisualHalf = pileHalf * pileScale;
        float edgeMargin = 18f;

        float drawCenterX = safe.Left + edgeMargin + pileVisualHalf;
        float drawCenterY = safe.Bottom - 6f - pileVisualHalf;
        float drawShowX = drawCenterX - pileHalf;
        float drawShowY = drawCenterY - pileHalf;

        float discardCenterX = safe.Right - edgeMargin - pileVisualHalf;
        float discardCenterY = drawCenterY;
        float discardShowX = discardCenterX - pileHalf;
        float discardShowY = discardCenterY - pileHalf;

        // End Turn scales around its (110, 45) pivot inside a 220x90 box.
        float endHalfW = EndTurnWidth * 0.5f;
        float endHalfH = EndTurnHeight * 0.5f;
        float endTargetScale = ScaleForPhone(1f, 1.15f, p);
        float endSlotHalfW = endHalfW * endTargetScale;
        float endSlotHalfH = endHalfH * endTargetScale;
        float endCenterX = safe.Right - edgeMargin - endSlotHalfW;
        float endCenterY = drawCenterY - pileVisualHalf - 16f - endSlotHalfH;
        float endShowX = endCenterX - endHalfW;
        float endShowY = endCenterY - endHalfH;
        float endLeftEdge = endCenterX - endSlotHalfW;
        float targetHeight = Math.Max(safe.TouchTarget, 2f * endSlotHalfH);

        float exhaustCenterX = discardCenterX;
        float exhaustCenterY = endCenterY - endSlotHalfH - 18f - pileVisualHalf;
        float exhaustShowX = exhaustCenterX - pileHalf;
        float exhaustShowY = exhaustCenterY - pileHalf;

        float energyHalf = EnergySize * 0.5f;
        float energyVisHalf = energyHalf * energyScale;
        float energyCenterX = safe.Left + edgeMargin + energyVisHalf + 4f;
        float energyCenterY = drawCenterY - pileVisualHalf - 16f - energyVisHalf;
        float energyX = energyCenterX - energyHalf;
        float energyY = energyCenterY - energyHalf;

        float starSize = StarSize * starScale;
        float starX = energyCenterX + energyVisHalf + 8f;
        float starY = energyCenterY - starSize * 0.5f;

        float foolX = safe.Left + edgeMargin;
        float foolY = Math.Max(RelicBandBottom + 16f, energyCenterY - energyVisHalf - 160f);

        float pingShowX = safe.Right - edgeMargin - 150f;
        float pingShowY = Math.Max(RelicBandBottom + 16f, exhaustCenterY - pileVisualHalf - 34f - 70f);

        // Hand spans between the bottom-left and bottom-right corner piles, with extra clearance from Energy/EndTurn.
        float countersRight = hasStarCounter ? starX + starSize : energyCenterX + energyVisHalf;
        float handLeft = Math.Max(drawCenterX + pileVisualHalf + 26f, countersRight + (hasStarCounter ? 10f : 18f));
        float handRight = Math.Min(discardCenterX - pileVisualHalf - 26f, endLeftEdge - 14f);
        if (handRight - handLeft < 720f)
        {
            handLeft = safe.Left + 180f;
            handRight = safe.Right - 180f;
        }

        return new LandscapeCombatHudLayout(
            DrawShowX: drawShowX,
            DrawShowY: drawShowY,
            DrawHideX: -180f,
            DrawHideY: safe.CanvasHeight + 60f,
            DiscardShowX: discardShowX,
            DiscardShowY: discardShowY,
            DiscardHideX: safe.CanvasWidth + 120f,
            DiscardHideY: safe.CanvasHeight + 60f,
            ExhaustShowX: exhaustShowX,
            ExhaustShowY: exhaustShowY,
            ExhaustHideX: safe.CanvasWidth + 120f,
            PileScale: pileScale,
            EnergyX: energyX,
            EnergyY: energyY,
            EnergyScale: energyScale,
            StarX: starX,
            StarY: starY,
            StarScale: starScale,
            FoolX: foolX,
            FoolY: foolY,
            EndTurnShowX: endShowX,
            EndTurnShowY: endShowY,
            EndTurnHideX: safe.CanvasWidth + 120f,
            EndTurnScale: endTurnScale,
            EndTurnTarget: new UiRect(endLeftEdge, endCenterY - targetHeight * 0.5f, 2f * endSlotHalfW, targetHeight),
            PingShowX: pingShowX,
            PingShowY: pingShowY,
            PingHideX: safe.CanvasWidth + 120f,
            HandLeft: handLeft,
            HandRight: handRight,
            HandBottomY: safe.Bottom - 2f);
    }

    private const float EventTextBottomMargin = 20f;

    /// <summary>The smallest description size an event page shrinks to (11 points) before its description scrolls instead.</summary>
    public const int EventDescriptionMinFontSize = 32;

    /// <summary>The shortest a scrolling description gets: about four lines at its smallest size.</summary>
    public const float EventDescriptionMinScrollHeight = 160f;

    public static float ComputeEventTextOffsetTop(
        float initialOffsetTop,
        float originY,
        float scaleY,
        float contentHeight,
        float topBand,
        float safeBottom,
        float maxLift = 260f)
    {
        float sy = Math.Max(0.01f, MathF.Abs(scaleY));
        float minTop = (topBand + 14f - originY) / sy;
        float baseTop = Math.Max(initialOffsetTop, minTop);
        float baseBottom = originY + baseTop * sy + contentHeight * sy;
        float overflow = Math.Max(0f, baseBottom - (safeBottom - EventTextBottomMargin));
        float lift = Math.Min(overflow / sy, maxLift);
        return Math.Max(minTop, baseTop - lift);
    }

    /// <summary>How far, in the text block's own units, its bottom reaches past the safe bottom's margin at <paramref name="offsetTop"/>.</summary>
    public static float ComputeEventTextOverflow(float originY, float scaleY, float offsetTop, float contentHeight, float safeBottom)
    {
        float sy = Math.Max(0.01f, MathF.Abs(scaleY));
        float bottom = originY + (offsetTop + contentHeight) * sy;
        return Math.Max(0f, bottom - (safeBottom - EventTextBottomMargin)) / sy;
    }

    /// <summary>
    /// One step toward fitting an event page that still overflows: widen the column first, then shrink the description two
    /// units at a time down to <see cref="EventDescriptionMinFontSize"/>, then let it scroll in the height that is left, so the
    /// option rows always stay whole at full size. A page that fits keeps its fit, and so does a wide page that passes the
    /// margin by no more than the margin itself (<paramref name="overflow"/> is in the text block's units, drawn at
    /// <paramref name="scaleY"/>), rather than shrinking or scrolling for a few points of text.
    /// </summary>
    public static EventTextFit NextEventTextFit(EventTextFit fit, float overflow, float descriptionHeight, float scaleY = 1f)
    {
        if (overflow <= 0.5f) return fit;
        if (!fit.Wide) return fit with { Wide = true };
        if (!fit.Scrolls && overflow * Math.Abs(scaleY) <= EventTextBottomMargin) return fit;
        if (!fit.Scrolls && fit.FontSize > EventDescriptionMinFontSize)
            return fit with { FontSize = Math.Max(EventDescriptionMinFontSize, fit.FontSize - 2) };
        float height = (fit.Scrolls ? fit.ScrollHeight : descriptionHeight) - overflow;
        return fit with { ScrollHeight = Math.Max(EventDescriptionMinScrollHeight, MathF.Floor(height)) };
    }

    public static float LandscapeHandCardScale(int count) => count switch
    {
        <= 5 => 0.82f,
        6 => 0.80f,
        7 => 0.78f,
        8 => 0.76f,
        9 => 0.74f,
        _ => 0.72f,
    };

    public static float LandscapeHandCardScale(int count, LandscapeSafeBounds safe)
    {
        float phone = LandscapeHandCardScale(count);
        return ScaleForPhone(Math.Min(0.74f, phone), phone, safe.PhoneScaleFactor);
    }

    /// <summary>
    /// The part of a resting card that shows above the bottom edge while the hand is tucked: the cost, title, art and type
    /// line. The rules text stays below the edge until a tap raises the card.
    /// </summary>
    public const float TuckedVisibleFraction = 0.6f;

    /// <summary>Distance between neighbouring tucked cards as a share of a card's width, so the hand overlaps like a fan.</summary>
    public const float TuckedPitchFraction = 0.84f;

    /// <summary>
    /// Computes a single-row fanned hand slot in <c>CardHolderContainer</c>-local coordinates (container origin at the
    /// bottom-centre of the canvas). A tucked hand sinks below the bottom edge so only the top of each card shows; an
    /// untucked hand (choosing cards from the hand) keeps every card above the Home indicator. The focused card stands
    /// upright and whole above the Home indicator in both cases.
    /// </summary>
    public static PortraitCardSlot ComputeHandCardSlot(
        int count,
        int index,
        int focusedIndex,
        bool playable,
        bool handDisabled,
        bool tucked,
        LandscapeSafeBounds safe,
        float handLeft,
        float handRight,
        float handBottomY)
    {
        if (count <= 0)
            return new PortraitCardSlot(0f, -(safe.CanvasHeight - handBottomY) - CardHeight * 0.36f, LandscapeHandCardScale(1), 0f, 0);

        int safeIndex = Math.Clamp(index, 0, count - 1);
        float scale = LandscapeHandCardScale(count, safe);
        float maxAngle = tucked ? TuckedAngle(count) : count <= 1 ? 0f : count <= 5 ? 3.5f : 4.5f;
        float t = count <= 1 ? 0f : (safeIndex - (count - 1) * 0.5f) / ((count - 1) * 0.5f);
        float angle = t * maxAngle;

        float halfW = PortraitCombatMath.HandSlotHalfExtent(scale, maxAngle);
        float minCenterX = handLeft + halfW;
        float maxCenterX = handRight - halfW;
        float usableHalfSpan = Math.Max(0f, (maxCenterX - minCenterX) * 0.5f);
        float bandCenterX = (minCenterX + maxCenterX) * 0.5f;
        float containerOriginX = safe.CanvasWidth * 0.5f;

        float desiredPitch = tucked ? CardWidth * scale * TuckedPitchFraction : CardWidth * scale + 10f;
        float halfSpan = Math.Min(usableHalfSpan, (count - 1) * desiredPitch * 0.5f);
        float slack = usableHalfSpan - halfSpan;
        bandCenterX += Math.Clamp(safe.CenterX - bandCenterX, -slack, slack);
        float x = (bandCenterX - containerOriginX) + t * halfSpan;

        // Account for card height + slight rotation so the lowest corner of outer cards stays above handBottomY.
        float rad = maxAngle * MathF.PI / 180f;
        float rotatedHalfH = scale * (CardHeight * 0.5f * MathF.Cos(rad) + CardWidth * 0.5f * MathF.Sin(rad));
        float archDrop = tucked ? TuckedArch(count, safe) : count <= 1 ? 0f : 8f;
        float bottomFromCanvasEnd = safe.CanvasHeight - handBottomY;
        float wholeLocalY = -(bottomFromCanvasEnd + rotatedHalfH + archDrop);
        float restLocalY = tucked ? CardHeight * scale * 0.5f - TuckedHeight(count, scale, safe) - archDrop : wholeLocalY;
        float baseLocalY = restLocalY + t * t * archDrop;
        float y = playable ? baseLocalY - 6f : baseLocalY;

        if (focusedIndex == safeIndex)
        {
            angle = 0f;
            scale = Math.Min(1f, scale + 0.16f);
            float focusedHalfH = CardHeight * 0.5f * scale;
            y = Math.Min(wholeLocalY + t * t * archDrop - 48f, -(bottomFromCanvasEnd + focusedHalfH + 12f)) - (handDisabled ? 60f : 0f);
        }

        float focusedHalfW = PortraitCombatMath.HandSlotHalfExtent(scale, angle);
        float clampMinX = (safe.Left + 12f + focusedHalfW) - containerOriginX;
        float clampMaxX = (safe.Right - 12f - focusedHalfW) - containerOriginX;
        x = Math.Clamp(x, clampMinX, clampMaxX);

        return new PortraitCardSlot(x, y, scale, angle, 0);
    }

    private static float TuckedArch(int count, LandscapeSafeBounds safe)
    {
        if (count <= 1) return 0f;
        float drop = count <= 5 ? 18f + (count - 2) * 6f : Math.Min(46f, 36f + (count - 5) * 3.5f);
        return ScaleForPhone(18f, drop, safe.PhoneScaleFactor);
    }

    private static float TuckedAngle(int count) => count <= 1 ? 0f : count <= 5 ? 5f : 7f;

    private static float TuckedHeight(int count, float scale, LandscapeSafeBounds safe)
    {
        // Both ends of a tilted card's top edge must leave room for a tap above the Home indicator.
        float angle = TuckedAngle(count) * MathF.PI / 180f;
        float drop = 0.5f * scale * (CardWidth * MathF.Sin(angle) + CardHeight * (1f - MathF.Cos(angle)));
        return Math.Max(CardHeight * scale * TuckedVisibleFraction, safe.CanvasHeight - safe.Bottom + safe.TouchTarget + drop);
    }

    /// <summary>Baseline scale of a card raised by a tap on a 375 pt display.</summary>
    public const float ReadingCardScale = PortraitCombatMath.ReadingCardScale;

    public static PortraitCardSlot ComputeReadingCardSlot(
        int count, float raisedLocalX, LandscapeSafeBounds safe, IReadOnlyList<UiRect> avoid,
        IReadOnlyList<UiRect>? readouts = null)
    {
        float handScale = LandscapeHandCardScale(Math.Max(1, count), safe);
        float stripTop = safe.CanvasHeight - (TuckedHeight(count, handScale, safe) + TuckedArch(count, safe) + 6f);
        float top = Math.Max(safe.Top, TopBarBgBottom) + 8f;
        var area = new UiRect(safe.Left + 16f, top, safe.Width - 32f, stripTop - 8f - top);
        return PortraitCombatMath.PlaceReadingCard(raisedLocalX, safe.CanvasWidth, safe.CanvasHeight,
            area, ReadingCardScaleFor(safe), avoid, readouts);
    }

    /// <summary>
    /// Computes how far up to lift the combat stage creatures so their HP bars clear the raised hand
    /// without pushing the highest visible enemy intent into the top bar and relic strip.
    /// </summary>
    public static float ComputeCombatStageLift(float highestIntentTopY, float relicsBottomY, float desiredLift = 92f)
    {
        if (desiredLift <= 0f) return 0f;
        float headroom = highestIntentTopY - (relicsBottomY + 18f);
        if (headroom <= 0f) return 0f;
        return Math.Clamp(headroom, 0f, desiredLift);
    }

    /// <summary>
    /// Computes the stage lift needed so the lowest visible ally or enemy health bar clears the top
    /// of the resting hand by <paramref name="hpClearance"/>, capped so the highest visible intent stays below the
    /// relic strip. When the bars sit more than <paramref name="restingGap"/> above the hand, the stage comes down
    /// toward it instead (a negative lift), by at most <paramref name="maxDrop"/>.
    /// </summary>
    public static float ComputeCombatStageLiftForHand(
        float lowestHealthBarBottomY,
        float handTopY,
        float highestIntentTopY,
        float relicsBottomY,
        float hpClearance = 24f,
        float maxLift = 210f,
        float restingGap = 0f,
        float maxDrop = 0f)
    {
        float needed = lowestHealthBarBottomY - (handTopY - hpClearance);
        if (needed <= 0f) return -Math.Clamp(handTopY - restingGap - lowestHealthBarBottomY, 0f, maxDrop);
        float clampedNeed = Math.Min(needed, maxLift);
        return ComputeCombatStageLift(highestIntentTopY, relicsBottomY, clampedNeed);
    }

    /// <summary>
    /// How far to slide the enemies left, and then lift the stage further, so every enemy health bar and intent
    /// (<paramref name="enemyParts"/>, placed as they will be drawn before any slide) keeps <paramref name="clearance"/> from
    /// End Turn and stays inside the right edge. The slide stops where the left-most part would come within <paramref name="allyGap"/> of
    /// <paramref name="allyRight"/>; the lift covers what the slide cannot.
    /// </summary>
    public static (float Shift, float ExtraLift) ComputeStageClearOfEndTurn(
        IReadOnlyList<UiRect> enemyParts, UiRect endTurn, float allyRight, float clearance, float allyGap, float safeRight)
    {
        if (enemyParts.Count == 0) return (0f, 0f);
        float keepRight = endTurn.X - clearance;
        float keepBottom = endTurn.Y - clearance;
        float wanted = enemyParts.Where(p => p.Bottom > keepBottom).Select(p => p.Right - keepRight).DefaultIfEmpty(0f).Max();
        wanted = Math.Max(wanted, enemyParts.Max(p => p.Right) - safeRight + clearance);
        float room = enemyParts.Min(p => p.X) - (allyRight + allyGap);
        float shift = Math.Clamp(wanted, 0f, Math.Max(0f, room));
        float lift = enemyParts.Where(p => p.Right - shift > keepRight).Select(p => p.Bottom - keepBottom).DefaultIfEmpty(0f).Max();
        return (shift, Math.Max(0f, lift));
    }

    public static LandscapeMapLegendMetrics ComputeMapLegend(
        LandscapeSafeBounds safe,
        float topBarHeight,
        float legendWidth,
        float legendHeight)
    {
        float p = safe.PhoneScaleFactor;
        float pillWidth = MathF.Round(ScaleForPhone(148f, MapLegendPillWidth, p));
        float pillHeight = MathF.Round(ScaleForPhone(64f, MapLegendPillHeight, p));
        float maxScale = ScaleForPhone(1.0f, MapLegendMaxScale, p);
        float pillX = safe.Right - pillWidth - 18f;
        float pad = Math.Max(0f, (safe.TouchTarget - pillHeight) * 0.5f);
        float pillY = Math.Max(safe.Top, topBarHeight) + 8f + pad;

        float legendBottom = MapLegendBottom(safe);
        float drawerY = pillY + pillHeight + pad + 6f;
        float availableHeight = Math.Max(120f, legendBottom - drawerY);
        float availableWidth = Math.Max(120f, safe.Width * 0.36f);
        float scale = maxScale;
        if (legendHeight > 1f) scale = Math.Min(scale, availableHeight / legendHeight);
        if (legendWidth > 1f) scale = Math.Min(scale, availableWidth / legendWidth);
        scale = Math.Clamp(scale, 0.9f, maxScale);

        float scaledW = legendWidth * scale;
        float drawerX = Math.Clamp(safe.Right - scaledW - 16f, safe.Left + 12f, safe.Right - scaledW - 8f);

        return new LandscapeMapLegendMetrics(pillX, pillY, pillWidth, pillHeight, drawerX, drawerY, scale);
    }

    /// <summary>
    /// The Legend rows' height in the drawer's own units: taller than the game's rows by as much as the free height under the
    /// open drawer allows, up to one touch target on screen.
    /// </summary>
    public static float ComputeMapLegendRowHeight(
        LandscapeMapLegendMetrics legend,
        float legendHeight,
        float rowHeight,
        int rows,
        float legendBottomLimit,
        float touchTarget = MinTarget)
    {
        if (rows <= 0 || legend.DrawerScale < 0.01f) return rowHeight;
        float spare = Math.Max(0f, legendBottomLimit - 10f - (legend.DrawerY + legendHeight * legend.DrawerScale));
        float grown = rowHeight + spare / legend.DrawerScale / rows;
        return Math.Clamp(grown, rowHeight, Math.Max(rowHeight, touchTarget / legend.DrawerScale));
    }

    /// <summary>
    /// Maximum non-overlapping square hit-pad half-extent for a map node at <paramref name="centre"/>,
    /// capped at <paramref name="targetSize"/>/2, never reaching past halfway to any neighbour or into any obstacle.
    /// </summary>
    public static float ComputeMapNodeHitHalf(
        (float X, float Y) centre,
        IReadOnlyList<(float X, float Y)> allRoomCentres,
        int selfIndex,
        IReadOnlyList<(float Left, float Top, float Right, float Bottom)> obstacles,
        float targetSize = MinTarget)
    {
        float half = targetSize * 0.5f;
        for (int j = 0; j < allRoomCentres.Count; j++)
        {
            if (j == selfIndex) continue;
            float dx = MathF.Abs(allRoomCentres[j].X - centre.X);
            float dy = MathF.Abs(allRoomCentres[j].Y - centre.Y);
            half = Math.Min(half, Math.Max(dx, dy) * 0.5f);
        }
        for (int k = 0; k < obstacles.Count; k++)
        {
            var o = obstacles[k];
            float gap = Math.Max(
                Math.Max(o.Left - centre.X, centre.X - o.Right),
                Math.Max(o.Top - centre.Y, centre.Y - o.Bottom));
            half = Math.Min(half, gap);
        }
        return Math.Max(0f, half);
    }

    public static float ShopDetailColumnWidth(float safeWidth)
    {
        // The game's 359-unit tip contains 22-unit rules. Both insets come out of this column.
        const float minimum = 36f + 359f * MinReadableFontUnits / 22f;
        return Math.Clamp(safeWidth * 0.28f, minimum, 570f);
    }

    public static float ShopDetailColumnWidth(LandscapeSafeBounds safe) =>
        safe.IsDesktopSized ? 0f : ShopDetailColumnWidth(safe.Width);

    public static LandscapeShopBuyDock ComputeShopBuyDock(
        float safeLeft,
        float safeTop,
        float safeWidth,
        float safeBottom,
        float buttonWidth,
        float buttonHeight,
        float? backTopY,
        bool hasCardDetail,
        float topBand = RelicBandBottom)
    {
        float x = safeLeft + 16f;
        float columnWidth = Math.Max(180f, ShopDetailColumnWidth(safeWidth) - 36f);
        float clampedWidth = Math.Min(buttonWidth, columnWidth);
        float top = Math.Max(safeTop + 12f, topBand + 12f);
        float bottom = Math.Min(safeBottom, (backTopY ?? safeBottom) - 24f);
        float buyY = Math.Max(top, bottom - buttonHeight);
        UiRect? detail = hasCardDetail ? new UiRect(x, top, columnWidth, Math.Max(1f, buyY - top - 12f)) : null;
        return new LandscapeShopBuyDock(new UiRect(x, buyY, clampedWidth, buttonHeight), detail);
    }

    public static LandscapeShopMetrics ComputeShopLayout(
        LandscapeSafeBounds safe,
        float panelWidth,
        float contentLeft,
        float contentRight,
        float contentTop,
        float contentHeight,
        float openY,
        float topBand)
    {
        float contentWidth = Math.Max(1f, contentRight - contentLeft);
        float detailReserve = ShopDetailColumnWidth(safe);
        float availW = Math.Max(1f, safe.Width - detailReserve - 24f);
        float visualTop = Math.Max(safe.Top + topBand + 8f, topBand + 8f);
        float availH = Math.Max(300f, safe.Bottom - visualTop - 12f);

        float maxScale = ScaleForPhone(1.0f, 1.12f, safe.PhoneScaleFactor);
        float scale = Math.Min(maxScale, Math.Min(availW / contentWidth, availH / Math.Max(1f, contentHeight)));
        float contentCenterX = (contentLeft + contentRight) * 0.5f;
        float targetCenterX = safe.Left + detailReserve + availW * 0.5f;
        float canvasCenterX = safe.CanvasWidth * 0.5f;
        float shiftX = targetCenterX - canvasCenterX;
        float offsetLeft = shiftX - contentCenterX;
        float offsetRight = offsetLeft + panelWidth;
        float pivotY = PortraitBetweenMath.PivotForVisualTop(openY, contentTop, visualTop, scale);

        float backX = safe.Left + 24f;
        float backY = safe.Bottom - 116f;

        return new LandscapeShopMetrics(scale, visualTop, contentCenterX, pivotY, offsetLeft, offsetRight, backX, backY);
    }

    /// <summary>The game's loot row: 402 by 86 units with 24-unit text.</summary>
    public const float RewardRowWidth = 402f;
    public const float RewardRowHeight = 86f;
    public const int RewardRowFontSize = 24;

    /// <summary>
    /// The loot rows at the panel's scale: each row grows until it is a touch target tall on screen, and never shrinks below
    /// the game's size.
    /// </summary>
    public static LandscapeRewardRows ComputeRewardRows(float panelScale, float touchTarget = MinTarget)
    {
        float grow = panelScale > 0.01f ? Math.Max(1f, touchTarget / (RewardRowHeight * panelScale)) : 1f;
        float width = MathF.Ceiling(RewardRowWidth * grow);
        return new LandscapeRewardRows(
            grow, width, MathF.Ceiling(RewardRowHeight * grow), (int)MathF.Ceiling(RewardRowFontSize * grow), width - RewardRowWidth);
    }

    public static float ComputeRewardsScale(LandscapeSafeBounds safe, float panelWidth, float panelHeight, float topBand)
    {
        float availH = Math.Max(200f, safe.Bottom - topBand - 24f);
        float availW = Math.Max(300f, safe.Width - 260f);
        float maxScale = ScaleForPhone(1.0f, 1.18f, safe.PhoneScaleFactor);
        float byH = panelHeight > 1f ? availH / panelHeight : maxScale;
        float byW = panelWidth > 1f ? availW / panelWidth : maxScale;
        return Math.Clamp(Math.Min(byH, byW), 1.0f, maxScale);
    }

    /// <summary>
    /// Computes the scale and vertical offsets for the landscape loot panel so the banner clears
    /// <paramref name="topBand"/> and the panel bottom clears <see cref="LandscapeSafeBounds.Bottom"/>.
    /// </summary>
    public static LandscapeRewardsMetrics ComputeRewardsLayout(
        LandscapeSafeBounds safe,
        float panelWidth,
        float panelHeight,
        float bannerTopOverhang,
        float initialOffsetTop,
        float initialOffsetBottom,
        float topBand)
    {
        float overhang = Math.Max(0f, bannerTopOverhang);
        float visualHeight = Math.Max(1f, panelHeight) + overhang;
        float scale = ComputeRewardsScale(safe, Math.Max(652f, panelWidth), Math.Max(650f, visualHeight), topBand);

        float halfH = panelHeight * 0.5f * scale;
        float topExtent = (panelHeight * 0.5f + overhang) * scale;
        float minCenterY = topBand + 12f + topExtent;
        float maxCenterY = safe.Bottom - 12f - halfH;
        float desiredCenterY = minCenterY <= maxCenterY
            ? Math.Clamp(safe.CanvasHeight * 0.5f, minCenterY, maxCenterY)
            : (minCenterY + maxCenterY) * 0.5f;

        float baseCenterY = safe.CanvasHeight * 0.5f + (initialOffsetTop + initialOffsetBottom) * 0.5f;
        float deltaY = desiredCenterY - baseCenterY;
        return new LandscapeRewardsMetrics(
            Scale: scale,
            OffsetTop: initialOffsetTop + deltaY,
            OffsetBottom: initialOffsetBottom + deltaY,
            BannerTop: desiredCenterY - topExtent,
            PanelBottom: desiredCenterY + halfH);
    }

    /// <summary>
    /// Computes the vertical lift for an ancient event's clipped content box so its full height
    /// clears the Home indicator without shrinking the box below the game's recorded height.
    /// </summary>
    public static float ComputeAncientContentLift(float boxTopY, float fullBoxHeight, float safeBottom, float margin = 10f) =>
        Math.Max(0f, (boxTopY + fullBoxHeight) - (safeBottom - margin));

    /// <summary>
    /// Computes the local Y position of an ancient event's content column so its full height sits
    /// inside both the clipped box and <paramref name="safeBottom"/>.
    /// </summary>
    public static float ComputeAncientContentTargetY(
        float boxHeight,
        float boxTopY,
        float contentHeight,
        float safeBottom,
        float margin = 10f)
    {
        float visibleBottom = Math.Min(boxHeight, (safeBottom - margin) - boxTopY);
        return visibleBottom - contentHeight;
    }

    /// <summary>Cards across a landscape card grid (deck, piles, choosing cards).</summary>
    public const int CardGridColumns = 6;

    /// <summary>The game's card grid column pitch at scale 1, in grid units.</summary>
    public const float CardGridColumnPitch = 270f;

    public static LandscapeGridMetrics ComputeCardGrid(
        LandscapeSafeBounds safe,
        float topBand,
        float footerHeight,
        bool hasSorting = false)
    {
        const float sortRowTop = 86f;
        const float sortRowHeight = 68f;
        const float scrollInsetLeft = 16f;
        const float scrollInsetRight = 52f;
        // Reserve room on the left for the Back button so row 2 cards never sit underneath it.
        float left = safe.Left + 188f;
        float width = Math.Max(400f, safe.Right - 24f - left);
        // The game fits as many columns as the scroll width holds; aim half a column past the target so a small
        // difference in the game's spacing cannot add or drop one.
        float virtualWidth = CardGridColumnPitch * (CardGridColumns + 0.5f) + scrollInsetLeft + scrollInsetRight;
        float maxScale = ScaleForPhone(1.0f, 1.12f, safe.PhoneScaleFactor);
        float scale = Math.Clamp(width / virtualWidth, 0.78f, maxScale);
        // Deck view places SortingOptions at local y=86 inside ScrollContainer; start the grid so
        // SortingOptions lands right below the active relic rows.
        float relicClearTop = Math.Max(RelicBandBottom, topBand);
        float top = hasSorting
            ? Math.Max(2f, relicClearTop - sortRowTop * scale)
            : Math.Max(safe.Top + 4f, topBand + 4f);
        float height = Math.Max(300f, safe.Bottom - footerHeight - top);
        return new LandscapeGridMetrics(
            Scale: scale,
            Left: left,
            Top: top,
            VirtualWidth: width / scale,
            VirtualHeight: height / scale,
            ScrollInsetLeft: scrollInsetLeft,
            ScrollInsetRight: scrollInsetRight,
            SortRowTop: sortRowTop,
            SortRowHeight: sortRowHeight);
    }

    public const float SettingsSideMargin = 224f;

    public static LandscapeSettingsMetrics ComputeSettings(LandscapeSafeBounds safe, bool inRun)
    {
        float p = safe.PhoneScaleFactor;
        float scale = ScaleForPhone(1.0f, 1.14f, p);
        float tabsHeight = MathF.Round(ScaleForPhone(72f, 82f, p));
        float tabsTop = inRun ? TopBarHeight + 18f : safe.Top + 34f;
        float tabsWidth = Math.Min(1260f, safe.Width - 64f);
        float tabsLeft = safe.CenterX - tabsWidth * 0.5f;
        float rowsTop = tabsTop + tabsHeight + 18f;
        float rowsBottomInset = Math.Max(28f, safe.CanvasHeight - safe.Bottom + 16f);

        float maxDrawnWidth = Math.Min(1500f, safe.Width - SettingsSideMargin * 2f);
        float panelWidth = Math.Max(680f, maxDrawnWidth / scale);
        float drawnWidth = panelWidth * scale;
        float panelLeft = safe.CenterX - drawnWidth * 0.5f;
        float scrollbarLeft = panelLeft + drawnWidth + 12f;

        return new LandscapeSettingsMetrics(
            Scale: scale,
            TabsTop: tabsTop,
            TabsHeight: tabsHeight,
            TabsLeft: tabsLeft,
            TabsWidth: tabsWidth,
            RowsTop: rowsTop,
            RowsBottomInset: rowsBottomInset,
            PanelLeft: panelLeft,
            PanelWidth: panelWidth,
            ScrollbarLeft: scrollbarLeft);
    }

    public static (float Scale, float PanelLeft, float PanelWidth) ComputeInputSettingsLayout(
        LandscapeSafeBounds safe,
        float rawPanelWidth)
    {
        float inputW = Math.Max(rawPanelWidth, 1100f);
        float fit = Math.Clamp((safe.Width - SettingsSideMargin * 2f) / inputW, 0.5f, 1.15f);
        float drawnW = inputW * fit;
        float panelLeft = safe.CenterX - drawnW * 0.5f;
        return (fit, panelLeft, inputW);
    }

    public static float ComputePauseScale(LandscapeSafeBounds safe, int buttonCount, float buttonHeight = 80f, float separation = 10f)
    {
        int count = Math.Max(1, buttonCount);
        float rawHeight = count * buttonHeight + Math.Max(0, count - 1) * separation;
        float availHeight = Math.Max(240f, safe.Bottom - (TopBarHeight + 140f) - 24f);
        float maxScale = ScaleForPhone(1.0f, 1.18f, safe.PhoneScaleFactor);
        return Math.Clamp(availHeight / rawHeight, 0.9f, maxScale);
    }

    public static LandscapeChooseCardMetrics ComputeChooseCardLayout(
        LandscapeSafeBounds safe,
        int cardCount,
        float screenCenterX,
        float screenCenterY,
        bool peekVisible)
    {
        const float sideMargin = 32f;
        const float choiceBannerBottomOffset = 172f;
        const float choiceHolderScale = 0.8f;
        const float choiceCardSpacing = 340f;
        float maxCardVisualScale = ScaleForPhone(1.0f, 1.16f, safe.PhoneScaleFactor);
        const float peekWidth = 128f;

        float availW = Math.Max(300f, safe.Width - 2f * sideMargin);
        float bannerBottomDesktop = screenCenterY - choiceBannerBottomOffset;
        float targetBannerBottom = TopBarHeight + 132f;
        float bannerLift = Math.Max(0f, bannerBottomDesktop - targetBannerBottom);
        float cardsTop = (bannerBottomDesktop - bannerLift) + 22f;

        float buttonsBottom = safe.Bottom - 16f;
        float buttonBandHeight = safe.TouchTarget;
        float buttonsTop = buttonsBottom - buttonBandHeight;
        float buttonsCentreY = buttonsTop + buttonBandHeight * 0.5f;
        float availH = Math.Max(220f, buttonsTop - 22f - cardsTop);

        int count = Math.Max(1, cardCount);
        float baseRowW = (count - 1) * choiceCardSpacing + 328f * choiceHolderScale;
        float baseCardH = 450f * choiceHolderScale;
        float maxRowScale = maxCardVisualScale / choiceHolderScale;
        float rowScale = Math.Clamp(Math.Min(maxRowScale, Math.Min(availW / baseRowW, availH / baseCardH)), 0.7f, maxRowScale);

        float rowCentreY = (cardsTop + (buttonsTop - 22f)) * 0.5f;
        float rowOffsetX = safe.CenterX - screenCenterX;
        float rowOffsetY = rowCentreY - screenCenterY;

        float buttonRowWidth = Math.Max(300f, safe.Width - 48f);
        if (peekVisible)
        {
            float leftLimit = safe.Left + 24f + peekWidth + 24f;
            float rightLimit = safe.Right - 24f;
            float halfRoom = Math.Min(safe.CenterX - leftLimit, rightLimit - safe.CenterX);
            buttonRowWidth = Math.Max(300f, Math.Min(buttonRowWidth, halfRoom * 2f));
        }

        return new LandscapeChooseCardMetrics(
            RowScale: rowScale,
            RowOffsetX: rowOffsetX,
            RowOffsetY: rowOffsetY,
            BannerLift: bannerLift,
            ButtonRowCentreXOffset: safe.CenterX - screenCenterX,
            ButtonRowCentreYOffset: buttonsCentreY - screenCenterY,
            ButtonRowWidth: buttonRowWidth);
    }

    public static float ComputeVerticalPopupScale(
        LandscapeSafeBounds safe,
        float width,
        float height,
        float parentScale = 1f)
    {
        float maxOnScreen = ScaleForPhone(1.0f, 1.32f, safe.PhoneScaleFactor);
        float onScreen = Math.Min(
            maxOnScreen,
            Math.Min((safe.Width - 72f) / Math.Max(1f, width), (safe.Height - 48f) / Math.Max(1f, height)));
        return Math.Max(0.5f, onScreen / Math.Max(0.01f, parentScale));
    }

    public static float ComputePotionPopupScale(
        float buttonHeight,
        float parentScaleY,
        float touchTarget = MinTarget,
        float phoneScaleFactor = 1f)
    {
        float maxScale = ScaleForPhone(1.0f, 1.24f, phoneScaleFactor);
        return Math.Clamp(touchTarget / (Math.Max(1f, buttonHeight) * Math.Max(0.01f, parentScaleY)), 1f, maxScale);
    }

    /// <summary>
    /// Computes the two-column landscape Main Menu geometry: the logo shifts slightly down and left
    /// while the menu button column centers vertically to the right of the logo, clear of the Spire
    /// tower on the far right. Returned offsets are relative to the canvas center anchor (0.5, 0.5).
    /// </summary>
    public static LandscapeMainMenuMetrics ComputeMainMenuLayout(LandscapeSafeBounds safe, int visibleCount)
    {
        float p = safe.PhoneScaleFactor;
        int count = Math.Max(1, visibleCount);
        float topBand = Math.Max(safe.Top + 84f, 84f);
        float bottomBand = safe.Bottom - 24f;
        float availH = Math.Max(240f, bottomBand - topBand);
        float maxRowH = ScaleForPhone(56f, 92f, p);
        float rowH = Math.Clamp(availH / count, 64f, maxRowH);
        int fontSize = rowH >= 80f ? 36 : 32;
        float totalH = count * rowH;

        float canvasCenterX = safe.CanvasWidth * 0.5f;
        float canvasCenterY = safe.CanvasHeight * 0.5f;
        float bandCenterY = (topBand + bottomBand) * 0.5f;

        const float menuWidth = 420f;
        // Place the button column between the shifted logo (left half) and the Spire tower (right quarter).
        float desiredMenuCenterX = Math.Clamp(safe.CenterX + 185f, safe.Left + 920f, safe.Right - menuWidth * 0.5f - 28f);
        float menuLeft = desiredMenuCenterX - menuWidth * 0.5f;
        float menuTop = Math.Clamp(bandCenterY - totalH * 0.5f, topBand, bottomBand - totalH);

        // Shift the desktop logo slightly down and left so it balances the vertically centered menu column.
        float logoOffsetX = -Math.Min(260f, Math.Max(160f, (safe.Width - 1500f) * 0.45f));
        float logoOffsetY = 140f;

        return new LandscapeMainMenuMetrics(
            LogoOffsetX: logoOffsetX,
            LogoOffsetY: logoOffsetY,
            ButtonsOffsetLeft: menuLeft - canvasCenterX,
            ButtonsOffsetRight: menuLeft + menuWidth - canvasCenterX,
            ButtonsOffsetTop: menuTop - canvasCenterY,
            ButtonsOffsetBottom: menuTop + totalH - canvasCenterY,
            RowHeight: rowH,
            FontSize: fontSize);
    }

    /// <summary>
    /// Computes the proportional scale and center shift for the Singleplayer and Multiplayer Host mode card strip.
    /// Places cards beside the left Back button when width allows, or centered above bottom-left Back when narrow.
    /// </summary>
    public static LandscapeModeSubmenuMetrics ComputeModeSubmenuLayout(
        LandscapeSafeBounds safe,
        float contentWidth,
        float contentHeight,
        float leftReserve = 220f,
        float rightMargin = 36f,
        float verticalMargin = 36f)
    {
        float rawW = Math.Max(1f, contentWidth);
        float rawH = Math.Max(1f, contentHeight);
        float maxScale = ScaleForPhone(1.0f, 1.14f, safe.PhoneScaleFactor);

        float minLeft = safe.Left + leftReserve;
        float availW = Math.Max(1f, safe.Right - rightMargin - minLeft);
        float availH = Math.Max(1f, safe.Height - 2f * verticalMargin);
        float scaleBeside = Math.Min(Math.Min(availW / rawW, availH / rawH), maxScale);

        float topY = safe.Top + verticalMargin;
        float backTopLimit = safe.Bottom - 132f;
        float availAboveW = Math.Max(1f, safe.Width - 2f * rightMargin);
        float availAboveH = Math.Max(1f, backTopLimit - topY);
        float scaleAbove = Math.Min(Math.Min(availAboveW / rawW, availAboveH / rawH), maxScale);

        bool useAboveBack = availW < rawW && scaleAbove > scaleBeside + 0.01f;
        float scale = useAboveBack ? scaleAbove : scaleBeside;
        float drawnW = rawW * scale;
        float drawnH = rawH * scale;
        float targetCenterX = useAboveBack
            ? safe.CenterX
            : Math.Clamp(safe.CenterX, minLeft + drawnW * 0.5f, minLeft + drawnW * 0.5f + Math.Max(0f, availW - drawnW));
        float targetCenterY = useAboveBack ? (topY + backTopLimit) * 0.5f : safe.CenterY;

        return new LandscapeModeSubmenuMetrics(
            Scale: scale,
            OffsetDeltaX: targetCenterX - safe.CanvasWidth * 0.5f,
            OffsetDeltaY: targetCenterY - safe.CanvasHeight * 0.5f,
            VisualLeft: targetCenterX - drawnW * 0.5f,
            VisualTop: targetCenterY - drawnH * 0.5f,
            VisualRight: targetCenterX + drawnW * 0.5f,
            VisualBottom: targetCenterY + drawnH * 0.5f);
    }

    /// <summary>
    /// Computes non-overlapping vertical bands for Landscape Character Select: character buttons anchored
    /// near safe.Bottom, AscensionPanel above them, and InfoPanel in the upper-left clamped so
    /// it never overlaps AscensionPanel.
    /// </summary>
    public static LandscapeCharSelectMetrics ComputeCharacterSelectLayout(
        LandscapeSafeBounds safe,
        float rawCharRowWidth,
        float rawCharRowHeight,
        float rawAscensionHeight,
        float rawInfoHeight,
        bool ascensionVisible)
    {
        float p = safe.PhoneScaleFactor;
        float maxCharScale = ScaleForPhone(1.0f, 1.24f, p);
        float maxCharW = Math.Max(400f, safe.Width - 520f);
        float charScale = rawCharRowWidth > 1f
            ? Math.Clamp(maxCharW / rawCharRowWidth, 0.90f, maxCharScale)
            : maxCharScale;
        float charHeight = (rawCharRowHeight > 1f ? rawCharRowHeight : 154f) * charScale;
        float charBottom = safe.Bottom - 16f;
        float charTop = charBottom - charHeight;

        float ascH = rawAscensionHeight > 1f ? rawAscensionHeight : 118f;
        float ascBottom = charTop - 16f;
        float ascTop = ascBottom - ascH;

        float infoX = safe.Left + 44f;
        float infoY = Math.Max(safe.Top + 44f, 48f);
        float infoLimitBottom = ascensionVisible ? ascTop - 20f : charTop - 24f;
        float infoAvailH = Math.Max(220f, infoLimitBottom - infoY);
        float baseInfoH = rawInfoHeight > 1f ? rawInfoHeight : 400f;
        float infoScale = Math.Clamp(infoAvailH / baseInfoH, 0.85f, ScaleForPhone(1.0f, 1.06f, p));

        return new LandscapeCharSelectMetrics(
            CharButtonsScale: charScale,
            CharRowBottomY: charBottom,
            CharRowTopY: charTop,
            AscensionBottomY: ascBottom,
            AscensionTopY: ascTop,
            InfoPanelX: infoX,
            InfoPanelY: infoY,
            InfoPanelScale: infoScale,
            CornerButtonBottomY: safe.Bottom - 18f);
    }

    public static LandscapeCornerButtonPlacement ComputeCornerButtonPlacement(
        float gameShowX,
        float gameShowY,
        float gameHideX,
        float buttonHeight,
        bool rightEdge,
        LandscapeSafeBounds safe,
        float? targetBottomY = null)
    {
        float showX = rightEdge
            ? gameShowX - (safe.CanvasWidth - safe.Right)
            : gameShowX + safe.Left;
        float height = Math.Max(1f, buttonHeight);
        float maxShowY = safe.Bottom - 12f - height;
        float showY = targetBottomY is { } bottomY
            ? Math.Min(bottomY - height, maxShowY)
            : Math.Min(gameShowY, maxShowY);
        float hideOffsetX = gameHideX - gameShowX;
        // Keep disabled buttons off the physical canvas when Full Screen shifts ShowX inward.
        float hideX = rightEdge
            ? Math.Max(gameHideX, showX + hideOffsetX)
            : Math.Min(gameHideX, showX + hideOffsetX);
        return new LandscapeCornerButtonPlacement(showX, showY, hideX);
    }

    /// <summary>
    /// Chooses the best horizontal/vertical placement for a landscape hover tip inside <paramref name="safe"/>
    /// that avoids <paramref name="owner"/> and any visible combat intent rectangles.
    /// </summary>
    public static UiRect PlaceHoverTip(
        UiRect desktop,
        UiRect? owner,
        float width,
        float height,
        LandscapeSafeBounds safe,
        IReadOnlyList<UiRect> avoidRects,
        float margin = 12f,
        float gap = 10f)
    {
        float minX = safe.Left + margin;
        float maxX = Math.Max(minX, safe.Right - margin - width);
        float minY = safe.Top + margin;
        float maxY = Math.Max(minY, safe.Bottom - margin - height);

        float ClampX(float x) => Math.Clamp(x, minX, maxX);
        float ClampY(float y) => Math.Clamp(y, minY, maxY);

        var candidates = new List<UiRect>(6);
        float baseX = desktop.X;
        float baseY = desktop.Y;
        if (owner is { } o)
        {
            if (desktop.Right <= o.CenterX) baseX = desktop.Right - width;
            if (desktop.Bottom <= o.Y + 1f) baseY = desktop.Bottom - height;
            candidates.Add(new UiRect(ClampX(baseX), ClampY(baseY), width, height));
            // Try left of owner, right of owner, above owner, below owner.
            candidates.Add(new UiRect(ClampX(o.X - gap - width), ClampY(o.CenterY - height * 0.5f), width, height));
            candidates.Add(new UiRect(ClampX(o.Right + gap), ClampY(o.CenterY - height * 0.5f), width, height));
            candidates.Add(new UiRect(ClampX(o.CenterX - width * 0.5f), ClampY(o.Y - gap - height), width, height));
            candidates.Add(new UiRect(ClampX(o.CenterX - width * 0.5f), ClampY(o.Bottom + gap), width, height));
        }
        else
        {
            candidates.Add(new UiRect(ClampX(baseX), ClampY(baseY), width, height));
        }

        // Safe fallbacks: far-left at desktop Y, top of left detail column below relics, and top-right below relics.
        candidates.Add(new UiRect(minX, ClampY(baseY), width, height));
        float belowRelicsY = ClampY(RelicBandBottom + 12f);
        candidates.Add(new UiRect(minX, belowRelicsY, width, height));
        candidates.Add(new UiRect(maxX, belowRelicsY, width, height));

        UiRect best = candidates[0];
        float bestPenalty = float.MaxValue;
        for (int i = 0; i < candidates.Count; i++)
        {
            UiRect c = candidates[i];
            float penalty = i * 25f;
            if (owner is { } ow) penalty += IntersectionArea(c, ow) * 2.5f;
            for (int a = 0; a < avoidRects.Count; a++)
                penalty += IntersectionArea(c, avoidRects[a]) * 5.0f;
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = c;
            }
        }
        return best;
    }

    private static float IntersectionArea(UiRect a, UiRect b)
    {
        float x1 = Math.Max(a.X, b.X);
        float y1 = Math.Max(a.Y, b.Y);
        float x2 = Math.Min(a.Right, b.Right);
        float y2 = Math.Min(a.Bottom, b.Bottom);
        return x2 > x1 && y2 > y1 ? (x2 - x1) * (y2 - y1) : 0f;
    }
}
