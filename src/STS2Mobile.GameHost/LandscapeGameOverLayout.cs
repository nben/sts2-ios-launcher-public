using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// The game over screen on a landscape phone. Its buttons are 260 x 58 units (20 pt) with 9.7 pt labels, its death quote is
/// one 8.3 pt line as wide as its text, and its run summary is drawn at 8.3 pt. The buttons get 44 pt touch areas and 11 pt
/// labels, the quote reads at 11 pt and wraps inside the safe width, and the summary grows into the band between the quote
/// and the buttons, up to the scale at which its text reads at 11 pt when the band is tall enough.
/// </summary>
internal sealed class LandscapeGameOverLayout
{
    private static readonly string[] ButtonNames = ["ContinueButton", "LeaderboardButton", "MainMenuButton", "ViewRunButton"];
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const float QuoteMargin = 60f;
    private const float SummaryGap = 12f;
    private const float SummaryMaxScale = 1.4f;

    private readonly HashSet<ulong> _screens = new();
    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, TextServer.AutowrapMode> _wrapModes = new();
    private readonly Dictionary<ulong, float> _centreYs = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _labelFonts = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _richFonts = new();
    private readonly Dictionary<ulong, (int Min, int Max)> _fontLimits = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();

    public bool Track(Node node)
    {
        if (node is not Control control || control.GetType().FullName != PortraitOverlayLayout.GameOverTypeName) return false;
        _screens.Add(control.GetInstanceId());
        return true;
    }

    public void Apply(Window root) => OnProcessFrame(root);

    public void OnProcessFrame(Window root)
    {
        if (_screens.Count == 0) return;
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        foreach (ulong id in _screens)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree())
                Layout(screen, safe);
    }

    private void Layout(Control screen, LandscapeSafeBounds safe)
    {
        float buttonsTop = safe.Bottom;
        foreach (string name in ButtonNames)
        {
            if (screen.GetNodeOrNull<Control>("%" + name) is not { } button) continue;
            LandscapeSafeArea.EnsureReadableText(button, _labelFonts, _richFonts, _fontLimits);
            if (button.IsVisibleInTree())
                LandscapeSafeArea.EnsureHitPad(button, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            if (ShowTop(button) is { } top) buttonsTop = Math.Min(buttonsTop, top);
        }

        if (screen.FindChild("DeathQuoteLabel", recursive: true, owned: false) is RichTextLabel quote)
            WrapQuote(quote, safe);

        PortraitOverlayLayout.FitGameOverSummary(screen, safe.Right - safe.Left - 2f * QuoteMargin, buttonsTop - SummaryGap,
            SummaryMaxScale, SummaryGap, _centreYs, c => Capture(c));
    }

    /// <summary>Where a button's top edge sits on the canvas once it has slid to the place the game shows it.</summary>
    private static float? ShowTop(Control button)
    {
        if (button.GetParent() is not Control parent ||
            button.GetType().GetField("_showPosition", InstAll)?.GetValue(button) is not Vector2 show) return null;
        return (parent.GetGlobalTransformWithCanvas() * show).Y;
    }

    private void WrapQuote(RichTextLabel quote, LandscapeSafeBounds safe)
    {
        Capture(quote);
        _wrapModes.TryAdd(quote.GetInstanceId(), quote.AutowrapMode);
        LandscapeSafeArea.SetRichFontSize(quote, LandscapeSafeArea.ReadableFontSize(quote), _richFonts);
        float parentScale = quote.GetParent() is Control p ? Math.Max(p.GetGlobalTransformWithCanvas().Scale.X, 0.01f) : 1f;
        float halfSafe = Math.Min(safe.CanvasWidth / 2f - safe.Left, safe.Right - safe.CanvasWidth / 2f);
        float half = (halfSafe - QuoteMargin) / parentScale;
        if (quote.AutowrapMode != TextServer.AutowrapMode.WordSmart) quote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        if (Math.Abs(quote.OffsetLeft + half) > 0.5f) quote.OffsetLeft = -half;
        if (Math.Abs(quote.OffsetRight - half) > 0.5f) quote.OffsetRight = half;
    }

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontLimits(_fontLimits);
        LandscapeSafeArea.RestoreFontSizes(_labelFonts);
        LandscapeSafeArea.RestoreRichFontSizes(_richFonts);
        foreach ((ulong id, TextServer.AutowrapMode mode) in _wrapModes)
            if (GodotObject.InstanceFromId(id) is RichTextLabel quote && GodotObject.IsInstanceValid(quote))
                quote.AutowrapMode = mode;
        _wrapModes.Clear();
        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();
        _centreYs.Clear();
    }

    public void Detach()
    {
        Restore();
        _screens.Clear();
    }

    public void PruneDead()
    {
        _screens.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (ulong id in _centreYs.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _centreYs.Remove(id);
        foreach (ulong id in _wrapModes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _wrapModes.Remove(id);
        foreach (ulong id in _labelFonts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _labelFonts.Remove(id);
        foreach (ulong id in _richFonts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _richFonts.Remove(id);
        foreach (ulong id in _fontLimits.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            _fontLimits.Remove(id);
    }

    private void Capture(Control control)
    {
        if (!_snapshots.ContainsKey(control.GetInstanceId()))
            _snapshots[control.GetInstanceId()] = new PortraitControlSnapshot(control, captureVisible: false);
    }
}
