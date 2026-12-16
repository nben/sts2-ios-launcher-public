using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// The archive screens off the main menu on a landscape phone: the Compendium and its screens, Stats, Run History, Profile,
/// Patch Notes, the Timeline and its unlock screens. Each screen is kept inside the safe bounds (clear of the notch in Full
/// Screen and of the Home indicator), its text is raised to 11 pt (cards excepted: a card is read by touching it), and its
/// lone small buttons get 44 pt touch areas. The card library's sidebar is drawn larger and scrolls.
/// </summary>
internal sealed partial class LandscapeArchiveLayout
{
    private const string Ns = "MegaCrit.Sts2.Core.Nodes.Screens.";
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // Screens drawn over the main menu's backdrop: the whole screen moves inside the safe bounds.
    private static readonly HashSet<string> InsetScreens = new(StringComparer.Ordinal)
    {
        PortraitSubmenuLayout.CompendiumTypeName,
        PortraitSubmenuLayout.CardLibraryTypeName,
        Ns + "RelicCollection.NRelicCollection",
        Ns + "PotionLab.NPotionLab",
        PortraitSubmenuLayout.BestiaryTypeName,
        PortraitSubmenuLayout.StatsTypeName,
        PortraitSubmenuLayout.RunHistoryTypeName,
        PortraitSubmenuLayout.ProfileTypeName,
        PortraitSubmenuLayout.PatchNotesTypeName,
    };

    // The timeline paints its own sky to the screen's edges, so only its back button moves; its unlock screens are centred.
    private static readonly HashSet<string> TimelineScreens = new(StringComparer.Ordinal)
    {
        PortraitSubmenuLayout.TimelineTypeName,
        Ns + "Timeline.UnlockScreens.NUnlockCardsScreen",
        Ns + "Timeline.UnlockScreens.NUnlockRelicsScreen",
        Ns + "Timeline.UnlockScreens.NUnlockPotionsScreen",
        Ns + "Timeline.UnlockScreens.NUnlockMiscScreen",
        Ns + "Timeline.UnlockScreens.NUnlockCharacterScreen",
    };

    // Buttons that stand apart from others, so a 44 pt touch area takes nothing from a neighbour.
    private static readonly HashSet<string> PaddedButtons = new(StringComparer.Ordinal)
    {
        "NShareButton", "NBestiaryModeButton", "NPatchNotesButton", "NDeleteProfileButton", "NUnlockConfirmButton",
        "NAcknowledgeButton", "NSettingsTab",
    };

    private const string TimelineTutorialTypeName = Ns + "Timeline.NTimelineTutorial";
    // The first-visit tutorial's Proceed button comes to rest 58 units tall with its bottom on the top of the timeline's
    // 40-unit "Epochs are waiting" line, which then reads as part of the button. The line moves above the button, 12 units
    // clear, while the tutorial is open.
    private const float ReminderLiftOverTutorial = 40f + 58f + 12f;

    // The compendium's descriptions are drawn at 8.3 points; 1.33 makes them 11.
    private const float CompendiumScale = 1.33f;

    // Text is checked when a screen is shown and every half second while it is, as its content fills in.
    private const int TextPassFrames = 30;

    private readonly HashSet<ulong> _screens = new();
    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _fontSizes = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _richFontSizes = new();
    private readonly Dictionary<ulong, (int Min, int Max)> _fontLimits = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Separation)> _separations = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    // The back buttons' places as the game set them (show, hide) and as moved here.
    private readonly Dictionary<ulong, (Vector2 GameShow, Vector2 GameHide, Vector2 Show)> _backButtons = new();
    private readonly Dictionary<ulong, int> _shownFrames = new();
    private readonly HashSet<ulong> _tutorials = new();

    public bool Track(Node node)
    {
        if (node is not Control control || control.GetType().FullName is not { } name) return false;
        if (name == TimelineTutorialTypeName)
        {
            _tutorials.Add(control.GetInstanceId());
            return false;
        }
        if (!InsetScreens.Contains(name) && !TimelineScreens.Contains(name)) return false;
        _screens.Add(control.GetInstanceId());
        return true;
    }

    public void Apply(Window root) => OnProcessFrame(root);

    public void OnProcessFrame(Window root)
    {
        if (_screens.Count == 0) return;
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        foreach (ulong id in _screens)
        {
            if (GodotObject.InstanceFromId(id) is not Control screen || !GodotObject.IsInstanceValid(screen) || !screen.IsInsideTree()) continue;
            if (!screen.IsVisibleInTree())
            {
                _shownFrames.Remove(id);
                continue;
            }
            string name = screen.GetType().FullName!;
            if (InsetScreens.Contains(name)) InsetScreen(screen, safe);
            if (name == PortraitSubmenuLayout.CardLibraryTypeName) LayoutCardLibrary(screen);
            if (name == PortraitSubmenuLayout.CompendiumTypeName) LayoutCompendium(screen);
            if (name == PortraitSubmenuLayout.BestiaryTypeName) KeepStampInside(screen, safe);
            if (name == PortraitSubmenuLayout.TimelineTypeName) KeepReminderClearOfTutorial(screen);
            KeepBackButtons(screen, safe);

            int frames = _shownFrames.GetValueOrDefault(id) + 1;
            _shownFrames[id] = frames;
            if (frames == 2 || frames % TextPassFrames == 0) MakeReadable(screen);
        }
    }

    public void Restore()
    {
        RestoreCardLibraries();
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontSizes(_fontSizes);
        LandscapeSafeArea.RestoreRichFontSizes(_richFontSizes);
        LandscapeSafeArea.RestoreFontLimits(_fontLimits);
        RestoreSeparations();
        foreach ((ulong id, (Vector2 gameShow, Vector2 gameHide, _)) in _backButtons)
            if (GodotObject.InstanceFromId(id) is Control back && GodotObject.IsInstanceValid(back))
                SetPlaces(back, gameShow, gameHide);
        _backButtons.Clear();
        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);
        _snapshots.Clear();
        _shownFrames.Clear();
    }

    public void Detach()
    {
        Restore();
        _screens.Clear();
    }

    public void PruneDead()
    {
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (HashSet<ulong> set in new[] { _screens, _hitTargets, _hitHolders, _tutorials })
            set.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _backButtons.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _backButtons.Remove(id);
        foreach (ulong id in _shownFrames.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _shownFrames.Remove(id);
        PruneCardLibraries();
    }

    /// <summary>A screen that fills the canvas is given the safe bounds instead; its anchored parts move with it.</summary>
    private void InsetScreen(Control screen, LandscapeSafeBounds safe)
    {
        PortraitControlSnapshot snap = Capture(screen);
        if (screen.AnchorLeft != 0f || screen.AnchorTop != 0f || screen.AnchorRight != 1f || screen.AnchorBottom != 1f) return;
        float left = snap.InitialOffsetLeft + safe.Left;
        float top = snap.InitialOffsetTop + safe.Top;
        float right = snap.InitialOffsetRight - (safe.CanvasWidth - safe.Right);
        float bottom = snap.InitialOffsetBottom - (safe.CanvasHeight - safe.Bottom);
        if (MathF.Abs(screen.OffsetLeft - left) > 0.5f) screen.OffsetLeft = left;
        if (MathF.Abs(screen.OffsetTop - top) > 0.5f) screen.OffsetTop = top;
        if (MathF.Abs(screen.OffsetRight - right) > 0.5f) screen.OffsetRight = right;
        if (MathF.Abs(screen.OffsetBottom - bottom) > 0.5f) screen.OffsetBottom = bottom;
    }

    /// <summary>
    /// The compendium's illustrated buttons fit their descriptions to their boxes, so larger text would be cut off: the
    /// buttons are drawn larger instead, about the screen's middle.
    /// </summary>
    private void LayoutCompendium(Control screen)
    {
        if (screen.GetNodeOrNull<Control>("MarginContainer") is not { } buttons) return;
        Capture(buttons);
        Vector2 pivot = buttons.Size * 0.5f;
        if (buttons.PivotOffset != pivot) buttons.PivotOffset = pivot;
        var scale = new Vector2(CompendiumScale, CompendiumScale);
        if (buttons.Scale != scale) buttons.Scale = scale;
    }

    private void KeepReminderClearOfTutorial(Control timeline)
    {
        if (timeline.GetNodeOrNull<Control>("%EpochReminderText") is not { } reminder) return;
        bool open = _tutorials.Any(id => GodotObject.InstanceFromId(id) is Control t && GodotObject.IsInstanceValid(t) && t.IsVisibleInTree());
        PortraitControlSnapshot snap = Capture(reminder);
        float top = snap.InitialOffsetTop - (open ? ReminderLiftOverTutorial : 0f);
        if (MathF.Abs(reminder.OffsetTop - top) <= 0.5f) return;
        reminder.OffsetBottom = snap.InitialOffsetBottom + (top - snap.InitialOffsetTop);
        reminder.OffsetTop = top;
    }

    /// <summary>
    /// The stable build's unfinished bestiary has an "Under Construction" stamp that starts above the top of the canvas,
    /// so its first word is cut off: it moves down until it starts at the safe top.
    /// </summary>
    private void KeepStampInside(Control screen, LandscapeSafeBounds safe)
    {
        if (screen.FindChild("ConstructionLabel", recursive: true, owned: false) is not Control stamp || !stamp.IsVisibleInTree()) return;
        // The stamp is drawn turned, so its top is the highest of its four corners, not its position.
        Transform2D transform = stamp.GetGlobalTransform();
        float top = new[] { Vector2.Zero, new Vector2(stamp.Size.X, 0f), new Vector2(0f, stamp.Size.Y), stamp.Size }
            .Min(corner => (transform * corner).Y);
        float above = safe.Top - top;
        if (above <= 0.5f) return;
        Capture(stamp);
        float scale = Math.Max(0.01f, (stamp.GetParent() as Control)?.GetGlobalTransform().Scale.Y ?? 1f);
        stamp.OffsetTop += above / scale;
        stamp.OffsetBottom += above / scale;
    }

    /// <summary>
    /// The game slides a back button to a place it works out from the window (<c>_showPos</c>, on the canvas), so it does
    /// not move with its screen: its places move right by the safe inset. The game works them out again when the window
    /// changes, which a place other than the one set here shows.
    /// </summary>
    private void KeepBackButtons(Control screen, LandscapeSafeBounds safe)
    {
        foreach (Control back in screen.GetChildren().OfType<Control>().Where(c => c.GetType().Name == "NBackButton"))
        {
            if (back.GetType().GetField("_showPos", InstAll)?.GetValue(back) is not Vector2 show ||
                back.GetType().GetField("_hidePos", InstAll)?.GetValue(back) is not Vector2 hide) continue;
            ulong id = back.GetInstanceId();
            if (!_backButtons.TryGetValue(id, out var kept) || show != kept.Show)
                kept = (show, hide, show);
            var shift = new Vector2(safe.Left, 0f);
            Vector2 placed = kept.GameShow + shift;
            if (placed == show && _backButtons.ContainsKey(id)) continue;
            _backButtons[id] = (kept.GameShow, kept.GameHide, placed);
            SetPlaces(back, placed, kept.GameHide + shift);
        }
    }

    /// <summary>Sets a corner button's places, and puts it at the one it belongs at unless it is sliding.</summary>
    private static void SetPlaces(Control button, Vector2 show, Vector2 hide)
    {
        Type type = button.GetType();
        type.GetField("_showPos", InstAll)?.SetValue(button, show);
        type.GetField("_hidePos", InstAll)?.SetValue(button, hide);
        if (type.GetField("_moveTween", InstAll)?.GetValue(button) is Tween tween && tween.IsValid() && tween.IsRunning()) return;
        Vector2 target = type.GetField("_isEnabled", InstAll)?.GetValue(button) is true ? show : hide;
        if (button.GlobalPosition.DistanceSquaredTo(target) > 1f) button.GlobalPosition = target;
    }

    /// <summary>Raises the screen's text to 11 pt, cards left out, and gives its lone small buttons 44 pt touch areas.</summary>
    private void MakeReadable(Control screen)
    {
        foreach (Control control in Content(screen))
        {
            if (control is Label or RichTextLabel)
                LandscapeSafeArea.EnsureReadableLabel(control, _fontSizes, _richFontSizes, _fontLimits);
            else if (control is VBoxContainer box)
                KeepStackedLinesApart(box);
            else if (PaddedButtons.Contains(control.GetType().Name) && control.IsVisibleInTree())
                LandscapeSafeArea.EnsureHitPad(control, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
        }
    }

    /// <summary>
    /// Some boxes overlap their labels with a negative gap (the Stats entries stack two 48-unit labels 20 units into each
    /// other), which leaves too little height per line once the text is raised: the gap opens until each line has 1.25
    /// times its font size.
    /// </summary>
    private void KeepStackedLinesApart(VBoxContainer box)
    {
        int separation = box.GetThemeConstant("separation");
        if (separation >= 0) return;
        int wanted = separation;
        foreach (Node child in box.GetChildren())
        {
            if (child is not (Label or RichTextLabel) || child is not Control label || !label.IsVisibleInTree()) continue;
            int size = label.GetThemeFontSize(label is Label ? "font_size" : "normal_font_size");
            wanted = Math.Max(wanted, (int)MathF.Ceiling(size * 1.25f - label.GetCombinedMinimumSize().Y));
        }
        if (wanted == separation) return;
        _separations.TryAdd(box.GetInstanceId(), (box.HasThemeConstantOverride("separation"), separation));
        box.AddThemeConstantOverride("separation", Math.Min(wanted, 0));
    }

    private void RestoreSeparations()
    {
        foreach ((ulong id, (bool had, int separation)) in _separations)
        {
            if (GodotObject.InstanceFromId(id) is not VBoxContainer box || !GodotObject.IsInstanceValid(box)) continue;
            if (had) box.AddThemeConstantOverride("separation", separation);
            else box.RemoveThemeConstantOverride("separation");
        }
        _separations.Clear();
    }

    private static IEnumerable<Control> Content(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child.GetType().Name == "NCard" || PhoneHitArea.IsPadNode(child)) continue;
            if (child is Control control) yield return control;
            foreach (Control below in Content(child)) yield return below;
        }
    }

    private PortraitControlSnapshot Capture(Control control)
    {
        ulong id = control.GetInstanceId();
        if (!_snapshots.TryGetValue(id, out PortraitControlSnapshot? snap))
            _snapshots[id] = snap = new PortraitControlSnapshot(control, captureVisible: false);
        return snap;
    }
}
