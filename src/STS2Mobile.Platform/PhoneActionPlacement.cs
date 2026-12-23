using System;
using System.Collections.Generic;

namespace STS2Mobile.Platform;

/// <summary>Axis-aligned rectangle in canvas units for pure host-testable UI placement.</summary>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public float CenterX => X + Width * 0.5f;
    public float CenterY => Y + Height * 0.5f;

    public bool Intersects(UiRect other) =>
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;

    public float IntersectionArea(UiRect other)
    {
        float dx = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        float dy = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return dx > 0f && dy > 0f ? dx * dy : 0f;
    }

    public UiRect ClampInside(UiRect bounds)
    {
        float maxX = Math.Max(bounds.X, bounds.Right - Width);
        float maxY = Math.Max(bounds.Y, bounds.Bottom - Height);
        return new UiRect(Math.Clamp(X, bounds.X, maxX), Math.Clamp(Y, bounds.Y, maxY), Width, Height);
    }

    public UiRect Grow(float margin) =>
        new(X - margin, Y - margin, Width + 2f * margin, Height + 2f * margin);
}

public readonly record struct PlacedTip(UiRect Rect, float Scale);

public readonly record struct PortraitShopDock(UiRect Buy, UiRect Detail);

/// <summary>
/// Placement math for touch UI, testable without the engine: the portrait shop's Buy bar and details,
/// hover tips, and clearance above the iOS Home indicator.
/// </summary>
public static class PhoneActionPlacement
{
    /// <summary>
    /// Places the portrait shop's Buy bar and the space beside it for an item's details in one band over the shop: along the
    /// bottom of <paramref name="safeArea"/>, or at <paramref name="shopTop"/> when the <paramref name="selected"/> item
    /// reaches into the bottom band. The Buy bar takes the band's right end, at its bottom or top edge, and the details the
    /// rest, starting right of <paramref name="backButton"/> when that is in the band.
    /// </summary>
    public static PortraitShopDock PlacePortraitShopDock(
        float buyWidth,
        float buyHeight,
        float bandHeight,
        UiRect safeArea,
        float shopTop,
        UiRect selected,
        UiRect? backButton,
        float gap = 14f)
    {
        float w = Math.Min(buyWidth, Math.Max(1f, safeArea.Width));
        float h = Math.Min(buyHeight, Math.Max(1f, safeArea.Height));
        float bandH = Math.Clamp(bandHeight, h, Math.Max(h, safeArea.Height));
        float bottomTop = safeArea.Bottom - bandH;
        bool atTop = selected.Bottom + gap > bottomTop;
        var band = new UiRect(safeArea.X, atTop ? Math.Clamp(shopTop, safeArea.Y, bottomTop) : bottomTop, safeArea.Width, bandH);

        var buy = new UiRect(Math.Max(safeArea.X, band.Right - w), atTop ? band.Y : band.Bottom - h, w, h);
        float left = backButton is { } back && back.Intersects(band) ? Math.Max(band.X, back.Right + gap) : band.X;
        var detail = new UiRect(left, band.Y, Math.Max(1f, buy.X - gap - left), bandH);
        return new PortraitShopDock(buy, detail);
    }

    public static UiRect? FindCombatTipSpace(UiRect area, UiRect owner, IReadOnlyList<UiRect> avoid,
        float width, float height, float minScale, float maxScale)
    {
        if (width < 1f || height < 1f) return null;
        // A clear column can slide left and up until each edge meets the screen or a readout.
        UiRect[] blocked = [owner, .. avoid];
        float best = minScale;
        UiRect? space = null;
        for (int row = -1; row < blocked.Length; row++)
        {
            float y = row < 0 ? area.Y : blocked[row].Bottom + 1f;
            if (y < area.Y || y + height * best > area.Bottom) continue;
            for (int col = -1; col < blocked.Length; col++)
            {
                float x = col < 0 ? area.X : blocked[col].Right + 1f;
                if (x < area.X || x + width * best > area.Right) continue;
                float scale = Math.Min(maxScale, Math.Min((area.Right - x) / width, (area.Bottom - y) / height));
                foreach (UiRect part in blocked)
                {
                    if (part.Right <= x || part.Bottom <= y) continue;
                    float limit = Math.Max((part.X - x - 1f) / width, (part.Y - y - 1f) / height);
                    scale = Math.Min(scale, limit);
                    if (scale < best) break;
                }
                if (scale < best || (space != null && scale <= best + 0.005f)) continue;
                best = scale;
                space = new UiRect(x, y, width * best, height * best);
                if (best >= maxScale) return space;
            }
        }
        return space;
    }

    /// <summary>
    /// Places a hover tip column inside <paramref name="safeArea"/> while avoiding <paramref name="owner"/>
    /// and every rectangle in <paramref name="avoidRects"/>. When <paramref name="preferredDocks"/> are supplied,
    /// a zero-overlap dock placement at or above <paramref name="minScale"/> is chosen first.
    /// </summary>
    public static PlacedTip PlaceTipAvoiding(
        UiRect desktop,
        UiRect? owner,
        float baseWidth,
        float baseHeight,
        float maxScale,
        float minScale,
        UiRect safeArea,
        IReadOnlyList<UiRect> avoidRects,
        IReadOnlyList<UiRect>? preferredDocks = null,
        float margin = 10f,
        float gap = 10f)
    {
        float bw = Math.Max(1f, baseWidth);
        float bh = Math.Max(1f, baseHeight);
        var inner = new UiRect(
            safeArea.X + margin,
            safeArea.Y + margin,
            Math.Max(1f, safeArea.Width - 2f * margin),
            Math.Max(1f, safeArea.Height - 2f * margin));

        float OverlapPenalty(UiRect rect)
        {
            float penalty = 0f;
            if (owner is { } ow) penalty += rect.IntersectionArea(ow) * 3f;
            for (int i = 0; i < avoidRects.Count; i++)
                penalty += rect.IntersectionArea(avoidRects[i]) * 5f;
            return penalty;
        }

        if (preferredDocks != null && preferredDocks.Count > 0)
        {
            PlacedTip? bestDock = null;
            float bestDockScale = -1f;
            float anchorX = owner?.CenterX ?? inner.CenterX;

            for (int i = 0; i < preferredDocks.Count; i++)
            {
                UiRect dock = Intersect(preferredDocks[i], inner);
                if (dock.Width < 40f || dock.Height < 40f) continue;

                float fitScale = Math.Min(maxScale, Math.Min(dock.Width / bw, dock.Height / bh));
                if (fitScale < minScale) continue;

                float dw = bw * fitScale;
                float dh = bh * fitScale;
                float dx = Math.Clamp(anchorX - dw * 0.5f, dock.X, Math.Max(dock.X, dock.Right - dw));
                float dy = dock.Y + Math.Max(0f, (dock.Height - dh) * 0.5f);
                var cand = new UiRect(dx, dy, dw, dh);
                if (OverlapPenalty(cand) <= 0.5f && fitScale > bestDockScale + 0.005f)
                {
                    bestDock = new PlacedTip(cand, fitScale);
                    bestDockScale = fitScale;
                }
            }

            if (bestDock is { } chosenDock)
                return chosenDock;
        }

        float fullScale = Math.Min(maxScale, inner.Width / bw);
        fullScale = Math.Min(fullScale, Math.Max(minScale, inner.Height / bh));
        float w = bw * fullScale;
        float h = bh * fullScale;

        var candidates = new List<PlacedTip>(17);
        void AddCandidate(float x, float y, float cw, float ch, float cs)
        {
            var rect = new UiRect(x, y, cw, ch).ClampInside(inner);
            candidates.Add(new PlacedTip(rect, cs));
        }

        float baseX = desktop.X;
        float baseY = desktop.Y;
        if (owner is { } o)
        {
            if (desktop.Right <= o.CenterX) baseX = desktop.Right - w;
            if (desktop.Bottom <= o.Y + 1f) baseY = desktop.Bottom - h;
            AddCandidate(baseX, baseY, w, h, fullScale);
            // Below owner (centred, left-aligned, and flush-left), then above, right, and left.
            AddCandidate(o.CenterX - w * 0.5f, o.Bottom + gap, w, h, fullScale);
            AddCandidate(o.X, o.Bottom + gap, w, h, fullScale);
            AddCandidate(inner.X, o.Bottom + gap, w, h, fullScale);
            AddCandidate(o.CenterX - w * 0.5f, o.Y - gap - h, w, h, fullScale);
            AddCandidate(o.X, o.Y - gap - h, w, h, fullScale);
            AddCandidate(o.Right + gap, o.Y, w, h, fullScale);
            AddCandidate(o.Right + gap, o.CenterY - h * 0.5f, w, h, fullScale);
            AddCandidate(o.X - gap - w, o.Y, w, h, fullScale);
            AddCandidate(o.X - gap - w, o.CenterY - h * 0.5f, w, h, fullScale);

            // Try shrinking vertically into the room below or above owner when full scale would collide.
            float roomBelow = inner.Bottom - (o.Bottom + gap);
            if (roomBelow >= bh * minScale && roomBelow < h)
            {
                float s = Math.Min(fullScale, roomBelow / bh);
                AddCandidate(o.CenterX - bw * s * 0.5f, o.Bottom + gap, bw * s, bh * s, s);
            }
            float roomAbove = (o.Y - gap) - inner.Y;
            if (roomAbove >= bh * minScale && roomAbove < h)
            {
                float s = Math.Min(fullScale, roomAbove / bh);
                AddCandidate(o.CenterX - bw * s * 0.5f, o.Y - gap - bh * s, bw * s, bh * s, s);
            }
        }
        else
        {
            AddCandidate(baseX, baseY, w, h, fullScale);
        }

        AddCandidate(inner.CenterX - w * 0.5f, inner.Bottom - h, w, h, fullScale);
        AddCandidate(inner.X, inner.Bottom - h, w, h, fullScale);
        AddCandidate(inner.CenterX - w * 0.5f, inner.Y, w, h, fullScale);
        AddCandidate(inner.X, inner.Y, w, h, fullScale);
        AddCandidate(inner.Right - w, inner.Y, w, h, fullScale);

        PlacedTip best = candidates[0];
        float bestScore = float.PositiveInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            PlacedTip cand = candidates[i];
            float overlap = OverlapPenalty(cand.Rect);
            float scaleCost = Math.Max(0f, fullScale - cand.Scale) * 2000f;
            float score = overlap + scaleCost + i * 20f;
            if (score < bestScore)
            {
                bestScore = score;
                best = cand;
            }
        }

        return best;
    }

    private static UiRect Intersect(UiRect a, UiRect b)
    {
        float x1 = Math.Max(a.X, b.X);
        float y1 = Math.Max(a.Y, b.Y);
        float x2 = Math.Min(a.Right, b.Right);
        float y2 = Math.Min(a.Bottom, b.Bottom);
        return x2 > x1 && y2 > y1 ? new UiRect(x1, y1, x2 - x1, y2 - y1) : new UiRect(x1, y1, 0f, 0f);
    }

    /// <summary>
    /// Ensures a bottom button row stays clear of the iOS Home indicator by reserving at least
    /// <paramref name="extraMargin"/> above <paramref name="safeBottom"/>.
    /// </summary>
    public static float BottomSafeLimit(float canvasHeight, float safeBottom, float extraMargin, float minFloor) =>
        Math.Max(minFloor, Math.Max(0f, canvasHeight - safeBottom) + extraMargin);

    /// <summary>Formats the localized shop confirmation button text for the current game language.</summary>
    public static string FormatShopBuyLabel(int cost, bool affordable, string? language)
    {
        if (string.Equals(language, "jpn", StringComparison.OrdinalIgnoreCase))
        {
            return cost > 0
                ? (affordable ? $"購入 {cost}ゴールド" : $"{cost}ゴールド必要")
                : "購入";
        }
        return cost > 0
            ? (affordable ? $"Buy  {cost} Gold" : $"Need {cost} Gold")
            : "Buy";
    }
}
