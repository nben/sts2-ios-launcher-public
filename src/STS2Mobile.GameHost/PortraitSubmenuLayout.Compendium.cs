using System;
using System.Collections.Generic;
using Godot;

namespace STS2Mobile.GameHost;

internal static partial class PortraitSubmenuLayout
{
    public const string CompendiumTypeName = Ns + "MainMenu.NCompendiumSubmenu";

    /// <summary>
    /// The compendium at 796, drawn at 1.36 on a 1080-wide portrait canvas, so each illustrated card keeps
    /// its own proportions while its wrapped description reads above 11 points and its title around 13 points.
    /// </summary>
    public const float CompendiumDesignWidth = 796f;

    private const float CompendiumCardWidth = 368f;
    private const float CompendiumCardHeight = 490f;
    private const float CompendiumBottomWidth = 280f;
    private const float CompendiumBottomHeight = 200f;
    private const float CompendiumColumnGap = 20f;
    private const float CompendiumRowGap = 20f;
    private const float CompendiumBottomGap = 24f;
    private const float CompendiumBackClearance = 20f;
    private const int CompendiumDescriptionMaxFontSize = 25;

    private static readonly string[] CompendiumTopButtons =
    [
        "CardLibraryButton",
        "RelicCollectionButton",
        "PotionLabButton",
        "BestiaryButton",
    ];

    private static readonly string[] CompendiumBottomButtons =
    [
        "LeaderboardsButton",
        "AchievementsButton",
        "StatisticsButton",
        "RunHistoryButton",
    ];

    /// <summary>
    /// Stacks the visible illustrated compendium categories in rows of two (two over one when three are
    /// visible) and places Character Stats (with Run History if visible) on its own centred row above Back.
    /// Buttons move out of their horizontal box containers with <see cref="MoveKept"/> so landscape restores
    /// the original desktop layout.
    /// </summary>
    private static void LayoutCompendium(Control screen, float w, float h, Action<Control> capture)
    {
        Control? margin = screen.GetNodeOrNull<Control>("MarginContainer");
        Control? topRow = margin?.GetNodeOrNull<Control>("VBoxContainer/TopRow");
        Control? bottomRow = margin?.GetNodeOrNull<Control>("VBoxContainer/BottomRow");

        if (margin != null)
        {
            capture(margin);
            if (margin.CustomMinimumSize != Vector2.Zero) margin.CustomMinimumSize = Vector2.Zero;
            Fill(margin, w, h, capture);
        }

        List<Control> topCards = CollectVisibleButtons(screen, topRow, CompendiumTopButtons);
        List<Control> bottomButtons = CollectVisibleButtons(screen, bottomRow, CompendiumBottomButtons);
        if (topCards.Count == 0 && bottomButtons.Count == 0) return;

        int topRows = topCards.Count == 0 ? 0 : (topCards.Count + 1) / 2;
        bool hasBottom = bottomButtons.Count > 0;
        float backTop = BackButtonTop(screen, h - CornerButtonsTop);
        float usableBottom = backTop - CompendiumBackClearance;
        float hud = PortraitLayout.VisibleRunHeight(screen.GetWindow()) / screen.GetGlobalTransformWithCanvas().Scale.Y;

        float rowGap = CompendiumRowGap;
        float bottomGap = CompendiumBottomGap;
        float bottomHeight = hasBottom ? CompendiumBottomHeight : 0f;
        float totalGaps = Math.Max(0, topRows - 1) * rowGap + (topRows > 0 && hasBottom ? bottomGap : 0f);
        float available = usableBottom - hud - 16f;
        float cardHeight = topRows > 0
            ? Math.Clamp((available - bottomHeight - totalGaps) / topRows, 320f, CompendiumCardHeight)
            : CompendiumCardHeight;
        float cardsHeight = topRows * cardHeight;
        float overflow = cardsHeight + bottomHeight + totalGaps - available;
        if (overflow > 0f && totalGaps > 0f)
        {
            float scale = Math.Clamp((totalGaps - overflow) / totalGaps, 0.35f, 1f);
            rowGap *= scale;
            bottomGap *= scale;
        }
        float totalHeight = cardsHeight + bottomHeight + Math.Max(0, topRows - 1) * rowGap + (topRows > 0 && hasBottom ? bottomGap : 0f);
        float y = hud + Math.Max(12f, (usableBottom - hud - totalHeight) / 2f);

        int insertIndex = margin != null ? margin.GetIndex() + 1 : 0;
        for (int row = 0; row < topRows; row++)
        {
            int start = row * 2;
            int count = Math.Min(2, topCards.Count - start);
            float rowWidth = count * CompendiumCardWidth + Math.Max(0, count - 1) * CompendiumColumnGap;
            float startX = (w - rowWidth) / 2f;
            for (int col = 0; col < count; col++)
            {
                Control card = topCards[start + col];
                capture(card);
                MoveKept(card, screen, insertIndex++);
                if (hud > 0f || cardHeight < CompendiumCardHeight) FitCompendiumArt(card, cardHeight, capture);
                Place(card, startX + col * (CompendiumCardWidth + CompendiumColumnGap), y, CompendiumCardWidth, cardHeight, capture);
                LayoutCompendiumDescription(card, cardHeight, capture);
            }
            y += cardHeight + rowGap;
        }

        if (hasBottom)
        {
            if (topRows > 0) y = y - rowGap + bottomGap;
            float rowWidth = bottomButtons.Count * CompendiumBottomWidth + Math.Max(0, bottomButtons.Count - 1) * CompendiumBottomGap;
            float startX = (w - rowWidth) / 2f;
            for (int i = 0; i < bottomButtons.Count; i++)
            {
                Control button = bottomButtons[i];
                capture(button);
                MoveKept(button, screen, insertIndex++);
                Place(button, startX + i * (CompendiumBottomWidth + CompendiumBottomGap), y, CompendiumBottomWidth, CompendiumBottomHeight, capture);
            }
        }
    }

    private static List<Control> CollectVisibleButtons(Control screen, Control? container, string[] names)
    {
        var visible = new List<Control>(names.Length);
        foreach (string name in names)
        {
            Control? button = container?.GetNodeOrNull<Control>(name) ?? screen.GetNodeOrNull<Control>(name);
            if (button != null && button.Visible) visible.Add(button);
        }
        return visible;
    }

    private static void FitCompendiumArt(Control card, float height, Action<Control> capture)
    {
        card.CustomMinimumSize = new Vector2(CompendiumCardWidth, height);
        card.PivotOffset = card.CustomMinimumSize * 0.5f;
        if (card.GetNodeOrNull<Control>("BgPanel") is { } background)
        {
            Place(background, 0f, 0f, CompendiumCardWidth, CompendiumCardHeight, capture);
            background.PivotOffset = Vector2.Zero;
            background.Scale = new Vector2(1f, height / CompendiumCardHeight);
        }
        Place(card.GetNodeOrNull<Control>("Title"), 20f, 18f, CompendiumCardWidth - 52f, 53f, capture);
        if (card.GetNodeOrNull<Control>("SubmenuPortrait") is { } portrait)
            Fit(portrait, 252f, 192f, 209f);
        else
        {
            if (card.GetNodeOrNull<Control>("Icon") is { } icon) Fit(icon, 262f, 198f, 198f);
            if (card.GetNodeOrNull<Control>("Lock") is { } locked) Fit(locked, 262f, 198f, 198f);
        }

        void Fit(Control art, float width, float artHeight, float frameBottom)
        {
            float scale = Math.Min(1f, (height - 286f) / frameBottom);
            Place(art, (CompendiumCardWidth - width * scale) / 2f, 78f, width, artHeight, capture);
            art.PivotOffset = Vector2.Zero;
            art.Scale = Vector2.One * scale;
        }
    }

    private static void LayoutCompendiumDescription(Control card, float height, Action<Control> capture)
    {
        if (card.GetNodeOrNull<Control>("Description") is not { } desc) return;
        bool fontChanged = desc.Get("MaxFontSize").AsInt32() != CompendiumDescriptionMaxFontSize;
        SetKept(desc, "MaxFontSize", CompendiumDescriptionMaxFontSize);
        Place(desc, 28f, height - 200f, CompendiumCardWidth - 68f, 166f, capture);
        if (fontChanged)
        {
            desc.Set("_needsResize", true);
            desc.Call("AdjustFontSize");
        }
    }
}
