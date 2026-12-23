using System;
using System.Collections.Generic;

namespace STS2Mobile.Platform;

public readonly record struct MapScrollRange(float Min, float Max);

public readonly record struct GridSlot(float CenterX, float CenterY);

public readonly record struct PortraitRewardLayout(
    float CardScale,
    float GapX,
    float GapY,
    float BlockCentreY,
    float AlternativesTopY);

public readonly record struct PortraitShopLayout(
    float Scale,
    float RequiredRugHeight,
    float ContentVisualBottom,
    float DetailHeight,
    int Columns,
    float Pitch,
    float FirstRowY,
    float SecondRowY,
    float SmallItemY,
    float ColorlessY)
{
    public float CardX(int index) => (index % Columns - (Columns - 1) * 0.5f) * Pitch;
}

public readonly record struct PortraitGridFooterLayout(
    float ViewUpgradesBottomMargin,
    float BottomTextBottomMargin,
    float BottomTextLeft,
    float BottomTextRight);

public readonly record struct PortraitRestSiteTwoRowLayout(
    float Scale,
    float ContainerWidth,
    float ContainerHeight,
    float VisualHeight,
    IReadOnlyList<GridSlot> Positions);

/// <summary>
/// Pure layout math for portrait between-fight screens: the Spire Map's scroll range and centring, the card reward
/// grid and its scale, the shop's scale and rug, and the fit scale used to keep desktop panels inside the 1080-wide
/// portrait canvas.
/// </summary>
public static class PortraitBetweenMath
{
    /// <summary>Desktop design height of the map scene's canvas; its points are laid out around the canvas centre.</summary>
    public const float DesktopCanvasHeight = 1080f;

    /// <summary>
    /// How far the map container may scroll in portrait so the boss medallion can be brought just under the top bar and the
    /// starting point just above the bottom edge. <paramref name="bossTop"/> and <paramref name="startBottom"/> are in the map
    /// container's own coordinates, so a point shows at <c>scroll + local</c>. When the whole map fits in the band, both ends
    /// collapse to the scroll that centres it.
    /// </summary>
    public static MapScrollRange MapScrollRange(float bossTop, float startBottom, float visibleTop, float visibleBottom)
    {
        float max = visibleTop - bossTop;
        float min = visibleBottom - startBottom;
        if (min > max)
        {
            float mid = (min + max) / 2f;
            return new MapScrollRange(mid, mid);
        }
        return new MapScrollRange(min, max);
    }

    /// <summary>The scroll the game would aim for, clamped into the portrait range.</summary>
    public static float ClampMapScroll(float scroll, MapScrollRange range) => Math.Clamp(scroll, range.Min, range.Max);

    /// <summary>The most the map is ever moved sideways to centre it; the background is widened by this much on both sides.</summary>
    public const float MaxMapCentreShift = 120f;

    /// <summary>
    /// How far right the map must move so its room points sit centred in the canvas. The game lays the columns out left of
    /// centre, leaving room for the legend panel on the right; in portrait the legend is a button, and the left column would
    /// touch or pass the screen edge. <paramref name="pointsLeft"/> and <paramref name="pointsRight"/> are the outer edges
    /// of the room points in the map container's own coordinates.
    /// </summary>
    public static float MapCentreShift(float pointsLeft, float pointsRight, float canvasWidth) =>
        Math.Clamp((canvasWidth - (pointsLeft + pointsRight)) / 2f, -MaxMapCentreShift, MaxMapCentreShift);

    /// <summary>
    /// How far the desktop map background (anchored to the top) must move down so it stays behind points that are laid out
    /// around the taller portrait canvas centre.
    /// </summary>
    public static float MapBackgroundShift(float canvasHeight) => (canvasHeight - DesktopCanvasHeight) / 2f;

    /// <summary>
    /// Centres of card reward slots in portrait: one row for one or two cards, 2 + 1 for three (the third centred below),
    /// 2 x 2 for four, and rows of two beyond that. Slots are given relative to the centre of the whole block.
    /// </summary>
    public static IReadOnlyList<GridSlot> RewardSlots(int count, float cardWidth, float cardHeight, float gapX, float gapY)
    {
        var slots = new List<GridSlot>(Math.Max(count, 0));
        if (count <= 0) return slots;
        int rows = count <= 2 ? 1 : (count + 1) / 2;
        float stepX = cardWidth + gapX;
        float stepY = cardHeight + gapY;
        float firstY = -(rows - 1) * stepY / 2f;
        for (int i = 0; i < count; i++)
        {
            int row = count <= 2 ? 0 : i / 2;
            int inRow = count <= 2 ? count : Math.Min(2, count - row * 2);
            int col = count <= 2 ? i : i % 2;
            float rowStartX = -(inRow - 1) * stepX / 2f;
            slots.Add(new GridSlot(rowStartX + col * stepX, firstY + row * stepY));
        }
        return slots;
    }

    /// <summary>
    /// Pivot height for a panel the game slides to a fixed <paramref name="openY"/>, so that scaled by <paramref name="scale"/> its
    /// content starting at <paramref name="contentTop"/> (panel-local) shows at <paramref name="visualTop"/> on screen. A control
    /// draws local y at <c>position.y + pivot + (y - pivot) * scale</c>.
    /// </summary>
    public static float PivotForVisualTop(float openY, float contentTop, float visualTop, float scale)
    {
        if (Math.Abs(1f - scale) < 0.0001f) return 0f;
        return (visualTop - openY - contentTop * scale) / (1f - scale);
    }

    /// <summary>Scale that fits a desktop panel of <paramref name="contentWidth"/> inside <paramref name="availableWidth"/>, never above 1.</summary>
    public static float FitScale(float contentWidth, float availableWidth, float maxScale = 1f)
    {
        if (contentWidth <= 0f || availableWidth <= 0f) return maxScale;
        return Math.Min(maxScale, availableWidth / contentWidth);
    }

    /// <summary>
    /// Computes portrait card reward framing so an enlarged selected card (1.25x hover scale plus outline)
    /// stays clear of neighboring cards, screen edges, the banner, and the bottom Skip/Choose row, while
    /// reserving a tooltip band between the cards and Skip/Choose when height allows.
    /// </summary>
    public static PortraitRewardLayout ComputePortraitRewardLayout(
        int count,
        float canvasWidth,
        float canvasHeight,
        float bannerBottom,
        float safeBottom,
        float altHeight = 127f,
        float cardWidth = 300f,
        float cardHeight = 422f)
    {
        int rows = count <= 2 ? 1 : (count + 1) / 2;
        int cols = count <= 1 ? 1 : 2;
        float altsTop = RewardAlternativesTop(canvasHeight, safeBottom, altHeight);

        float gapX = cols >= 2 ? 96f : 0f;
        float gapY = rows >= 2 ? 82f : 0f;
        float sideMargin = 86f;
        float topGap = 76f;
        float bottomGap = 68f;

        float availableHeight = Math.Max(200f, altsTop - bannerBottom);
        float tipBandReserve = rows >= 2
            ? Math.Clamp(availableHeight - 920f, 0f, 340f)
            : Math.Clamp(availableHeight - 700f, 0f, 340f);

        float usableCardsHeight = Math.Max(200f, availableHeight - topGap - bottomGap - tipBandReserve - (rows - 1) * gapY);
        float maxScaleByHeight = usableCardsHeight / (rows * cardHeight);
        float maxScaleByWidth = (canvasWidth - 2f * sideMargin - (cols - 1) * gapX) / (cols * cardWidth);
        float maxScale = count <= 2 ? 1.24f : 0.98f;
        float cardScale = Math.Clamp(Math.Min(maxScale, Math.Min(maxScaleByHeight, maxScaleByWidth)), 0.55f, maxScale);

        float blockHeight = rows * cardHeight * cardScale + (rows - 1) * gapY;
        float blockTop = bannerBottom + topGap;
        // When a generated card cannot fit below all four offers, leave a column between them for the preview.
        if (count == 4 && altsTop - blockTop - blockHeight < 390f)
        {
            float selectedWidth = (cardWidth + 24f) * 1.25f * cardScale;
            gapX = Math.Clamp(canvasWidth - cardWidth * cardScale - selectedWidth - 48f, gapX, 540f);
        }
        float maxBlockTop = Math.Max(blockTop, altsTop - bottomGap - blockHeight);
        if (rows == 1)
        {
            float spare = Math.Max(0f, altsTop - bottomGap - tipBandReserve - blockHeight - blockTop);
            blockTop = Math.Min(maxBlockTop, blockTop + spare * 0.35f);
        }
        else
        {
            blockTop = Math.Min(blockTop, maxBlockTop);
        }

        return new PortraitRewardLayout(cardScale, gapX, gapY, blockTop + blockHeight * 0.5f, altsTop);
    }

    public static float RewardAlternativesTop(float canvasHeight, float safeBottom, float height) =>
        canvasHeight - PhoneActionPlacement.BottomSafeLimit(canvasHeight, safeBottom, extraMargin: 36f, minFloor: 144f) - height;

    public const float ShopDockHeight = 290f;

    /// <summary>Row centres are relative to the panel's middle and top. The rug continues below the last price to the canvas edge.</summary>
    public static PortraitShopLayout ComputePortraitShopLayout(
        float canvasWidth,
        float canvasHeight,
        float visualTop,
        float safeBottom,
        float sideMargin,
        float contentTop)
    {
        // A card is 300 by 422, with its price 278 below its centre. The game's selection tween grows it from 0.65 to 0.8.
        int columns = canvasHeight <= SafeAreaCanvas.MinPortraitHeight + 1f ? 4 : 3;
        const float pitch = 240f;
        float rowWidth = columns * pitch + 16f;
        float first = contentTop + 180f;
        float second = first + 378f;
        float small = second + 300f;
        float colorless = columns == 4 ? second : small + 276f;
        float contentHeight = Math.Max(small + 96f, colorless + 278f * 0.8f) - contentTop;
        float detailHeight = MathF.Floor(Math.Clamp(safeBottom - visualTop - contentHeight * 0.95f - 40f, ShopDockHeight, 400f));
        float margin = detailHeight + 40f;
        float byWidth = (canvasWidth - 2f * sideMargin) / rowWidth;
        float byHeight = (safeBottom - margin - visualTop) / contentHeight;
        float scale = Math.Max(0.5f, Math.Min(byWidth, byHeight));
        // At exactly 1 the pivot cannot move the open panel below the relic strip.
        if (Math.Abs(1f - scale) < 0.001f) scale = 0.999f;
        float rugHeight = contentTop + Math.Max(contentHeight, (canvasHeight - visualTop) / scale);
        return new PortraitShopLayout(scale, rugHeight, visualTop + contentHeight * scale, detailHeight,
            columns, pitch, first, second, small, colorless);
    }

    /// <summary>
    /// Computes portrait card-grid footer placement so the View Upgrades toggle clears the Home indicator
    /// without colliding with the Back button above it, and the bottom prompt/count stays legible and
    /// clear of the Home indicator, View Upgrades, Peek, Back, and Confirm controls.
    /// </summary>
    public static PortraitGridFooterLayout ComputePortraitGridFooter(
        float canvasWidth,
        float canvasHeight,
        float safeBottom,
        bool hasViewUpgrades,
        bool hasPeek,
        bool hasLeftButton,
        bool hasRightButton,
        float minTarget = 127f)
    {
        float bottomInset = Math.Max(0f, canvasHeight - safeBottom);
        float viewUpgradesBottom = Math.Max(70f, bottomInset + 10f);
        if (hasViewUpgrades)
        {
            float promptBottom = viewUpgradesBottom + minTarget + 16f;
            float left = hasLeftButton ? 176f : 24f;
            float right = hasRightButton ? canvasWidth - 176f : canvasWidth - 24f;
            return new PortraitGridFooterLayout(viewUpgradesBottom, promptBottom, left, Math.Max(left + 200f, right));
        }

        float bottomTextBottom = Math.Max(64f, bottomInset + 16f);
        float promptLeft = hasPeek ? 180f : 24f;
        float promptRight = canvasWidth - 24f;
        return new PortraitGridFooterLayout(viewUpgradesBottom, bottomTextBottom, promptLeft, Math.Max(promptLeft + 200f, promptRight));
    }

    /// <summary>
    /// Extra local height added to the portrait Rewards panel and its mask so 5-6 reward rows show unclipped
    /// while staying clear of the Proceed button and the Home indicator.
    /// </summary>
    public static float ComputePortraitRewardsExtraHeight(
        float canvasHeight,
        float safeBottom,
        float scale = 1.5f,
        float baseHeight = 640f,
        float topOffsetFromCentre = -304f,
        float pivotY = 400f,
        float proceedReserve = 360f,
        float maxExtra = 140f)
    {
        if (scale <= 0.01f) return 0f;
        float centreY = canvasHeight * 0.5f;
        float pivotScreenY = centreY + topOffsetFromCentre + pivotY;
        float bottomLimit = Math.Min(canvasHeight - proceedReserve, safeBottom - 16f);
        float maxAllowed = (bottomLimit - pivotScreenY) / scale - (baseHeight - pivotY);
        return Math.Clamp(maxAllowed, 0f, maxExtra);
    }

    /// <summary>
    /// Computes a 2-row Rest Site layout for 4+ choices so buttons stay large and tappable on a 1080-wide canvas
    /// without shrinking below touch size. Returned positions are top-left corners inside ChoicesContainer.
    /// </summary>
    public static PortraitRestSiteTwoRowLayout ComputeRestSiteTwoRowLayout(
        int count,
        float canvasWidth,
        float buttonWidth = 247f,
        float buttonHeight = 163f,
        float labelExtra = 32f,
        float maxScale = 1.25f)
    {
        int topCount = (count + 1) / 2;
        int bottomCount = Math.Max(0, count - topCount);
        float gapX = topCount <= 2 ? 80f : 56f;
        float gapY = labelExtra + 28f;
        float rowWidth = topCount * buttonWidth + Math.Max(0, topCount - 1) * gapX;
        float scale = Math.Clamp((canvasWidth - 48f) / Math.Max(1f, rowWidth), 0.7f, maxScale);
        float rowStepY = buttonHeight + gapY;
        float containerHeight = rowStepY + buttonHeight;
        float visualHeight = (containerHeight + labelExtra) * scale;

        var positions = new List<GridSlot>(Math.Max(0, count));
        for (int i = 0; i < topCount; i++)
            positions.Add(new GridSlot(i * (buttonWidth + gapX), 0f));

        float bottomRowWidth = bottomCount * buttonWidth + Math.Max(0, bottomCount - 1) * gapX;
        float bottomStartX = (rowWidth - bottomRowWidth) * 0.5f;
        for (int i = 0; i < bottomCount; i++)
            positions.Add(new GridSlot(bottomStartX + i * (buttonWidth + gapX), rowStepY));

        return new PortraitRestSiteTwoRowLayout(scale, rowWidth, containerHeight, visualHeight, positions);
    }

    /// <summary>
    /// Computes portrait Choose-a-Bundle framing (2-over-1 for 3 packs) so fanned cards stay inside the 1080-wide
    /// canvas between the lifted banner and Skip button above the Home indicator.
    /// </summary>
    public static PortraitRewardLayout ComputePortraitBundleLayout(
        int count,
        float canvasWidth,
        float canvasHeight,
        float bannerBottom,
        float safeBottom,
        float altHeight = 127f,
        float bundleWidth = 400f,
        float bundleHeight = 560f)
    {
        int rows = count <= 2 ? 1 : (count + 1) / 2;
        int cols = count <= 1 ? 1 : 2;
        float bottomPadding = PhoneActionPlacement.BottomSafeLimit(canvasHeight, safeBottom, extraMargin: 36f, minFloor: 144f);
        float skipTop = canvasHeight - bottomPadding - altHeight;

        float gapX = cols >= 2 ? 64f : 0f;
        float gapY = rows >= 2 ? 56f : 0f;
        const float sideMargin = 48f;
        const float topGap = 36f;
        const float bottomGap = 40f;

        float availableHeight = Math.Max(300f, skipTop - bannerBottom);
        float usableHeight = Math.Max(200f, availableHeight - topGap - bottomGap - (rows - 1) * gapY);
        float byHeight = usableHeight / (rows * bundleHeight);
        float byWidth = (canvasWidth - 2f * sideMargin - (cols - 1) * gapX) / (cols * bundleWidth);
        float maxScale = count <= 2 ? 1.15f : 1.08f;
        float scale = Math.Clamp(Math.Min(maxScale, Math.Min(byHeight, byWidth)), 0.55f, maxScale);

        float blockHeight = rows * bundleHeight * scale + (rows - 1) * gapY;
        float spare = Math.Max(0f, availableHeight - topGap - bottomGap - blockHeight);
        float blockTop = bannerBottom + topGap + spare * 0.5f;
        return new PortraitRewardLayout(scale, gapX, gapY, blockTop + blockHeight * 0.5f, skipTop);
    }
}
