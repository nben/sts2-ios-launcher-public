using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Portrait screens share the space below the notch. The route, modifiers and relics can each add rows.
/// </summary>
internal static class PortraitBands
{
    /// <summary>One point of an iPhone 11 Pro in canvas units.</summary>
    public const float UnitsPerPoint = 1080f / 375f;

    /// <summary>The smallest side a touch target should have: 44 points.</summary>
    public const float MinTarget = 127f;

    /// <summary>The top bar's own row: character, health, gold, then map, deck and settings.</summary>
    public const float TopBarRowHeight = 108f;

    /// <summary>The potion row under the top bar's row.</summary>
    public const float PotionRowHeight = 140f;

    public const float BaseHeight = TopBarRowHeight + PotionRowHeight;

    public static float TopBarHeight => BaseHeight + PortraitLayout.RunInfoHeight;

    /// <summary>The relic strip at its tallest (two rows), used when the relic bar has not been found.</summary>
    public const float RelicBandHeight = PortraitCombatMath.MaxRelicBandHeight;

    /// <summary>Below the safe cap, where a screen starts that reserves the tallest relic strip.</summary>
    public static float RunContentTop => TopBarHeight + RelicBandHeight;

    /// <summary>Below the safe cap, where a screen starts given the active portrait relic strip height.</summary>
    public static float RunContentTopForRelics(float relicBandHeight) => TopBarHeight + relicBandHeight;
}
