namespace STS2Mobile.Platform;

/// <summary>How the game's landscape canvas fits a phone screen with a notch or Dynamic Island.</summary>
public enum ScreenFit
{
    /// <summary>Letterboxed inside the horizontal safe area with black side bars clear of the notch, Dynamic Island and corners.</summary>
    SafeArea = 0,
    /// <summary>Edge-to-edge across the full display, ignoring horizontal safe-area insets.</summary>
    FullScreen = 1,
}
