namespace STS2Mobile.Platform;

/// <summary>
/// The game's canvas on the phone, kept clear of the notch or the Dynamic Island and the rounded corners. The game's patched
/// window handlers (<c>NGlobalUi.OnWindowChange</c> and <c>NMainMenu.OnWindowChange</c>) call <see cref="Layout"/> in place of
/// their own automatic aspect ratio, which would stretch the canvas over the whole 19.5:9 screen, so the island and the corners
/// would cover whatever the game anchors to its left and right edges.
/// <para>
/// Safe Area centres the landscape canvas between two margins as wide as the larger inset.
/// Full Screen extends the background across the display and keeps controls inside the safe edges.
/// </para>
/// </summary>
public static unsafe class SafeAreaCanvas
{
    // Godot's Window.ContentScaleAspectEnum, whose underlying type is long.
    public const long Keep = 1, KeepWidth = 2, KeepHeight = 3, Expand = 4;

    public const int PortraitWidth = 1080, MinPortraitHeight = 1920, MaxPortraitHeight = 2600;

    // The game's own canvas sizes for its automatic aspect ratio (NGlobalUi.OnWindowChange).
    private const int BaseWidth = 1680, BaseHeight = 1080, WidestWidth = 2580, TallestHeight = 1260;
    private const float WidestRatio = 2.3888888f, NarrowestRatio = 1.3333334f;

    private static readonly delegate* unmanaged<int, void> ScreenFitSetFunction = (delegate* unmanaged<int, void>)NativeExports.Find("sts2_screen_fit_set");
    private static readonly delegate* unmanaged<double> SideInsetFunction = (delegate* unmanaged<double>)NativeExports.Find("sts2_screen_side_inset");
    private static readonly delegate* unmanaged<double> TopInsetFunction = (delegate* unmanaged<double>)NativeExports.Find("sts2_screen_top_inset");
    private static readonly delegate* unmanaged<double> ShortEdgePointsFunction = (delegate* unmanaged<double>)NativeExports.Find("sts2_screen_short_edge_points");
    private static readonly delegate* unmanaged<byte*> SafeAreaStateFunction = (delegate* unmanaged<byte*>)NativeExports.Find("sts2_safe_area_state");
    private static volatile bool _portrait;
    private static volatile int _screenFit = (int)ScreenFit.SafeArea;

    /// <summary>Whether the game is currently using its portrait canvas rather than its default landscape canvas.</summary>
    public static bool IsPortrait => _portrait;

    public static void SetPortrait(bool portrait) => _portrait = portrait;

    /// <summary>Whether landscape letterboxes inside the safe area or stretches edge-to-edge across the display.</summary>
    public static ScreenFit ScreenFit => (ScreenFit)_screenFit;

    public static void SetScreenFit(ScreenFit fit)
    {
        bool full = fit == ScreenFit.FullScreen;
        _screenFit = (int)(full ? ScreenFit.FullScreen : ScreenFit.SafeArea);
        if (ScreenFitSetFunction != null) ScreenFitSetFunction(full ? 1 : 0);
    }

    /// <summary>Short edge of the fitted game window in UIKit points, or 0 outside iOS.</summary>
    public static double ShortEdgePoints() => ShortEdgePointsFunction != null ? ShortEdgePointsFunction() : 0;

    /// <summary>
    /// The larger of the left and right safe-area insets as a fraction of the screen's width, from <c>native/orientation_guard.mm</c>.
    /// 0 off the phone, in portrait, and on a screen with no notch or island.
    /// </summary>
    public static double SideInset() => SideInsetFunction != null ? SideInsetFunction() : 0;

    /// <summary>
    /// The top safe-area inset in portrait as a fraction of the screen's height, from <c>native/orientation_guard.mm</c>.
    /// 0 off the phone, in landscape, and on a screen with no top inset.
    /// </summary>
    public static double TopInset() => TopInsetFunction != null ? TopInsetFunction() : 0;

    /// <summary>Compact summary of UIKit window, root view, scene and screen safe-area geometry, or null off the phone.</summary>
    public static string? DebugState() =>
        SafeAreaStateFunction == null ? null : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)SafeAreaStateFunction());

    /// <summary>The canvas for a window of this many pixels: the aspect mode to set, and the canvas size through the out values.</summary>
    public static long Layout(int windowWidth, int windowHeight, out int canvasWidth, out int canvasHeight) =>
        _portrait
            ? ChoosePortrait(windowWidth, windowHeight, out canvasWidth, out canvasHeight)
            : Choose(windowWidth, windowHeight, SideInset(), ScreenFit, out canvasWidth, out canvasHeight);

    /// <summary><see cref="Choose(int, int, double, out int, out int)"/> applying the chosen landscape <see cref="ScreenFit"/>.</summary>
    public static long Choose(int windowWidth, int windowHeight, double sideInset, ScreenFit fit, out int canvasWidth, out int canvasHeight)
    {
        if (fit != ScreenFit.FullScreen)
        {
            long safeAspect = Choose(windowWidth, windowHeight, sideInset, out canvasWidth, out canvasHeight);
            // Keep the full 1680x1260 safe canvas intact instead of cropping width when an inset window is narrower than 4:3.
            return safeAspect == KeepHeight ? Keep : safeAspect;
        }

        long aspect = Choose(windowWidth, windowHeight, 0, out canvasWidth, out canvasHeight);
        // The camera takes part of the game's minimum width on a narrow landscape display without expanding height past TallestHeight.
        if (aspect == Expand && sideInset is > 0 and < 0.5 && windowWidth > windowHeight && windowHeight > 0)
        {
            double shape = (double)windowWidth / windowHeight;
            int required = (int)Math.Ceiling(BaseWidth / (1 - sideInset));
            int maxWidth = Math.Max(BaseWidth, (int)Math.Floor(TallestHeight * shape));
            if (BaseHeight * shape < required) canvasWidth = Math.Min(required, maxWidth);
        }
        return aspect;
    }

    /// <summary>
    /// Godot expands the portrait canvas beyond 1080 units across on displays shorter than 16:9.
    /// Taking the longer side as the height also works while iOS is rotating the window.
    /// </summary>
    public static long ChoosePortrait(int windowWidth, int windowHeight, out int canvasWidth, out int canvasHeight)
    {
        canvasWidth = PortraitWidth;
        if (windowWidth <= 0 || windowHeight <= 0)
        {
            canvasHeight = 2340;
            return Expand;
        }
        int narrow = Math.Min(windowWidth, windowHeight);
        int tall = Math.Max(windowWidth, windowHeight);
        canvasHeight = Math.Clamp((int)Math.Round((double)PortraitWidth * tall / narrow), MinPortraitHeight, MaxPortraitHeight);
        return Expand;
    }

    /// <summary>
    /// <see cref="Layout"/> for a given side inset. With none it is the game's own rule, unchanged. With one, the canvas has the shape
    /// of the screen less both insets, at the game's height of 1080 and no wider than its widest layout (21:9), and is letterboxed.
    /// </summary>
    public static long Choose(int windowWidth, int windowHeight, double sideInset, out int canvasWidth, out int canvasHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0 || !(sideInset > 0) || sideInset >= 0.5)
        {
            float shape = windowHeight > 0 ? (float)windowWidth / windowHeight : 0;
            if (shape > WidestRatio)
            {
                (canvasWidth, canvasHeight) = (WidestWidth, BaseHeight);
                return KeepWidth;
            }
            if (shape < NarrowestRatio)
            {
                (canvasWidth, canvasHeight) = (BaseWidth, TallestHeight);
                return KeepHeight;
            }
            (canvasWidth, canvasHeight) = (BaseWidth, BaseHeight);
            return Expand;
        }
        double ratio = windowWidth * (1 - 2 * sideInset) / windowHeight;
        if (ratio >= (double)BaseWidth / BaseHeight)
        {
            // Rounded down, so the letterboxed canvas is never wider than the safe area.
            (canvasWidth, canvasHeight) = (Math.Min((int)Math.Floor(BaseHeight * ratio), WidestWidth), BaseHeight);
        }
        else
        {
            (canvasWidth, canvasHeight) = (BaseWidth, (int)Math.Ceiling(BaseWidth / ratio));
        }
        return Keep;
    }
}
