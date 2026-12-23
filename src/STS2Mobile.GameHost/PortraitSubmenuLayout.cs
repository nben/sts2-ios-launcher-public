using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;

namespace STS2Mobile.GameHost;

/// <summary>
/// Main menu submenus laid out in one column for portrait, drawn about 1.5 times as large as the
/// width fit alone draws them (<see cref="PortraitScreenFit"/>). The screen is fitted at a narrow design width
/// (<see cref="DesignWidths"/>), so its virtual canvas is narrow and tall; its parts, which stand side by side on a desktop,
/// are then placed one under another on that canvas, using the height the desktop layout left empty. Each part keeps its
/// own size and inner layout. Every edit is captured first (the fit's snapshots and <see cref="RestoreLandscape"/>), so
/// landscape gets the game's layout back. Each screen with a layout of its own has
/// a file (<c>PortraitSubmenuLayout.*.cs</c>); edits the snapshots do not hold go through <see cref="SetKept"/>
/// (any property, such as a grid's columns or a font size override) and <see cref="MoveKept"/> (a node moved to another
/// parent), which put the desktop's value and parent back.
/// </summary>
internal static partial class PortraitSubmenuLayout
{
    private const string Ns = "MegaCrit.Sts2.Core.Nodes.Screens.";
    public const string CustomRunTypeName = Ns + "CustomRun.NCustomRunScreen";
    public const string DailyRunTypeName = Ns + "DailyRun.NDailyRunScreen";
    public const string MultiplayerTypeName = Ns + "MainMenu.NMultiplayerSubmenu";

    /// <summary>
    /// The design widths: 900 draws the custom and daily runs at 1.2 (the width fit alone would draw them at 0.78 and 0.82), so their
    /// 24 unit text reads at 10 points. Each screen with a file of its own keeps its width beside its layout. A width under the
    /// canvas's 1080 draws the screen larger (<see cref="PortraitScreenFit"/>'s Enlarged list holds every screen here).
    /// </summary>
    public static readonly Dictionary<string, float> DesignWidths = new(StringComparer.Ordinal)
    {
        [PortraitMenuLayout.SingleplayerTypeName] = 900f,
        [PortraitMenuLayout.MultiplayerHostTypeName] = 900f,
        [CustomRunTypeName] = 900f,
        [DailyRunTypeName] = 900f,
        [RunHistoryTypeName] = RunHistoryDesignWidth,
        [ProfileTypeName] = ProfileDesignWidth,
        [StatsTypeName] = StatsDesignWidth,
        [CardLibraryTypeName] = CardLibraryDesignWidth,
        [CompendiumTypeName] = CompendiumDesignWidth,
        [PatchNotesTypeName] = PatchNotesDesignWidth,
        [BestiaryTypeName] = BestiaryDesignWidth,
    };

    // The unlock screens are several types with their widths in their own file; a static constructor runs after every
    // field initializer, whichever file holds it.
    static PortraitSubmenuLayout()
    {
        foreach ((string typeName, float designWidth) in UnlockScreenWidths()) DesignWidths[typeName] = designWidth;
    }

    // The back and confirm buttons stand in the lower corners, 354 to 244 units above the lower edge.
    private const float CornerButtonsTop = 354f;
    private const float Gap = 16f;

    internal static void LayoutInputBindings(Control panel)
    {
        if (panel.GetNodeOrNull<Control>("VBoxContainer") is not { } entries) return;
        float scale = Math.Max(0.1f, panel.Scale.Y);
        int font = (int)MathF.Ceiling(32f / scale);
        foreach (Node node in entries.GetChildren())
        {
            if (node is not Control row || (row.GetType().Name != "NInputSettingsEntry" && row.Name != "Header")) continue;
            float height = row.Name == "Header" ? 100f : MathF.Ceiling(PortraitBands.MinTarget / scale);
            SetKept(row, "custom_minimum_size", new Vector2(row.CustomMinimumSize.X, height));
            foreach (Label label in row.FindChildren("*", "Label", recursive: true, owned: false).OfType<Label>())
            {
                SetKept(label, "autowrap_mode", (int)TextServer.AutowrapMode.WordSmart);
                SetKept(label, "MaxFontSize", font);
                SetKept(label, "theme_override_font_sizes/font_size", font);
            }
        }
    }

    public static void Apply(Control screen, string typeName, Action<Control> capture)
    {
        float width = screen.Size.X;
        float height = screen.Size.Y;
        if (width < 100f || height < 100f) return;
        switch (typeName)
        {
            case PortraitMenuLayout.SingleplayerTypeName:
            case PortraitMenuLayout.MultiplayerHostTypeName: LayoutModeChooser(screen, width, height, capture); break;
            case MultiplayerTypeName:
                Node parent = screen.GetNodeOrNull<Node>("ButtonContainer") ?? screen;
                foreach (Node button in parent.GetChildren())
                    if (button.GetNodeOrNull<RichTextLabel>("Description") is { } description)
                        SetRichTextSize(description, 32);
                break;
            case PortraitMenuLayout.DreadTypeName: LayoutDread(screen, width, height, capture); return;
            case CustomRunTypeName: LayoutCustomRun(screen, width, height, capture); break;
            case DailyRunTypeName: LayoutDailyRun(screen, width, height, capture); break;
            case RunHistoryTypeName: LayoutRunHistory(screen, width, height, capture); break;
            case ProfileTypeName: LayoutProfile(screen, width, height, capture); break;
            case StatsTypeName: LayoutStats(screen, width, height, capture); break;
            case CardLibraryTypeName: LayoutCardLibrary(screen, height, capture); break;
            case CompendiumTypeName: LayoutCompendium(screen, width, height, capture); break;
            case RelicCollectionTypeName: LayoutCollection(screen, true, capture); break;
            case PotionLabTypeName: LayoutCollection(screen, false, capture); break;
            case PatchNotesTypeName: LayoutPatchNotes(screen, width, height, capture); break;
            case BestiaryTypeName: LayoutBestiary(screen, width, height, capture); break;
            case TimelineTypeName: LayoutTimeline(screen, width, capture); break;
            default:
                if (IsUnlockScreen(typeName)) LayoutUnlock(screen, typeName, width, height, capture);
                break;
        }
        KeepCornerButtons(screen);
    }

    private static void LayoutDread(Control screen, float width, float height, Action<Control> capture)
    {
        ShiftCharacterArt(screen.GetNodeOrNull<Control>("%StaticBg"));
        ShiftCharacterArt(screen.GetNodeOrNull<Control>("%AnimatedBg"));
        float characterTop = height - 209f;
        if (screen.GetNodeOrNull<Control>("CharSelectButtons/ButtonContainer") is { } row &&
            row.GetParent() is Control holder && row.Size.X > 1f)
        {
            capture(row);
            float scale = Math.Min(1.44f, (width - 64f) / row.Size.X);
            row.PivotOffset = new Vector2(row.Size.X * 0.5f, row.Size.Y);
            row.Scale = Vector2.One * scale;
            row.Position = new Vector2(row.Position.X, holder.Size.Y - 16f - row.Size.Y);
            characterTop = height - 16f - row.Size.Y * scale;
        }
        PortraitMenuLayout.LayoutDread(screen, new Rect2(Vector2.Zero, screen.Size), characterTop, capture);
        float cornerTop = characterTop - 144f;
        KeepCornerButtons(screen, cornerTop);
        GrowModeTarget(screen.GetNodeOrNull<Control>("ConfirmButton"));
        if (screen.GetNodeOrNull<Control>("BackButton") is not { } back ||
            back.GetType().GetProperty("IsEnabled")?.GetValue(back) is not true) return;
        if (Get<Tween>(back, "_moveTween") is Tween tween && tween.IsValid() && tween.IsRunning()) return;
        capture(back);
        back.Position = new Vector2(back.Position.X, cornerTop);
    }

    internal static void ShiftCharacterArt(Control? art, float shiftY = 0f)
    {
        // Restoring a full snapshot would overwrite the scale the game sets when the window rotates.
        if (art == null) return;
        if (!OriginalProperties.ContainsKey((art.GetInstanceId(), "offset_left")))
        {
            SetKept(art, "offset_left", art.OffsetLeft + PortraitMenuLayout.ArtShiftX);
            SetKept(art, "offset_right", art.OffsetRight + PortraitMenuLayout.ArtShiftX);
        }
        if (shiftY == 0f) return;
        Shift("offset_top", shiftY);
        Shift("offset_bottom", shiftY);

        void Shift(string property, float delta)
        {
            float start = OriginalProperties.TryGetValue((art.GetInstanceId(), property), out Variant original)
                ? original.AsSingle() : art.Get(property).AsSingle();
            SetKept(art, property, start + delta);
        }
    }

    internal static void SetRichTextSize(RichTextLabel label, int size)
    {
        SetKept(label, "AutoSizeEnabled", false);
        foreach (string font in LandscapeSafeArea.RichFontSizeNames)
            SetKept(label, "theme_override_font_sizes/" + font, size);
    }

    internal static void GrowCharacterTargets(Control screen)
    {
        GrowModeTarget(screen.GetNodeOrNull<Control>("ConfirmButton"));
        if (screen.GetNodeOrNull<Control>("%AscensionPanel") is not { } panel ||
            panel.GetNodeOrNull<Control>("HBoxContainer") is not { } arrows) return;
        GrowModeTarget(arrows.GetNodeOrNull<Control>("LeftArrowContainer/LeftArrow"), growLeft: 0f);
        GrowModeTarget(arrows.GetNodeOrNull<Control>("RightArrowContainer/RightArrow"), growLeft: 1f);
        if (arrows.GetNodeOrNull<RichTextLabel>("AscensionDescription/Description") is not { } label) return;
        bool custom = screen.GetType().FullName == CustomRunTypeName;
        SetRichTextSize(label, custom ? 28 : 32);
        if (!custom)
        {
            // The longest Ascension description wraps to three lines including its title.
            SetKept(label, "offset_top", -24f);
            SetKept(panel.GetNodeOrNull<Control>("Background"), "offset_top", -76.5f);
        }
    }

    private static readonly HashSet<ulong> ModeHitTargets = new();

    private static void GrowModeTarget(Control? target, float growLeft = 0.5f)
    {
        if (target == null || ModeHitTargets.Contains(target.GetInstanceId()) || !target.IsVisibleInTree() ||
            target.Size.X < 1f || target.Size.Y < 1f) return;
        Vector2 scale = target.GetGlobalTransformWithCanvas().Scale.Abs();
        if (scale.X < 0.01f || scale.Y < 0.01f) return;
        ModeHitTargets.Add(target.GetInstanceId());
        float x = Math.Max(0f, PortraitBands.MinTarget / scale.X - target.Size.X);
        float y = Math.Max(0f, PortraitBands.MinTarget / scale.Y - target.Size.Y) * 0.5f;
        // The ascension arrows share a row with Back and Confirm on the outside.
        PhoneHitArea.Grow(target, x * growLeft, y, x * (1f - growLeft), y);
    }

    /// <summary>
    /// The custom run: the title, the mode and seed, the ascension and the characters (the desktop's left half) above the
    /// modifiers (its right half), whose list scrolls down to the corner buttons.
    /// </summary>
    private static void LayoutCustomRun(Control screen, float w, float h, Action<Control> capture)
    {
        Fill(screen.GetNodeOrNull<Control>("LeftContainer"), w, h, capture);
        var right = screen.GetNodeOrNull<Control>("RightContainer");
        Fill(right, w, h, capture);
        // The modifier pane spans the screen and would intercept taps on the character and difficulty controls.
        SetKept(right, "mouse_filter", (int)Control.MouseFilterEnum.Ignore);
        float target = MathF.Ceiling(PortraitBands.MinTarget / screen.Scale.Y);

        float y = 0f;
        Place(screen.GetNodeOrNull<Control>("LeftContainer/CustomModeTitle"), 32f, y, w - 64f, 120f, capture);
        y += 120f;
        if (screen.GetNodeOrNull<Control>("LeftContainer/RemotePlayerContainer") is { Visible: true } remote)
        {
            Place(remote, (w - 625f) / 2f, y, 625f, 265f, capture);
            y += 265f + Gap;
        }
        if (screen.GetNodeOrNull<Control>("LeftContainer/HBoxContainer") is { } modeAndSeed)
        {
            float rowLeft = (w - 700f) / 2f;
            float rowTop = y + (target - 64f) / 2f;
            Place(modeAndSeed, rowLeft, rowTop, 700f, 64f, capture);
            if (screen.GetNodeOrNull<Control>("LeftContainer/GameModeDropdown") is { } dropdown)
            {
                GrowModeTarget(dropdown);
                LayoutCustomModes(dropdown, target, capture, label => SetKept(label, "theme_override_font_sizes/font_size", 28));
            }
            y += target + Gap;
        }
        else
        {
            Place(screen.GetNodeOrNull<Control>("LeftContainer/SeedContainer"), (w - 438f) / 2f, y, 438f, 64f, capture);
            y += 64f + Gap;
        }
        if (screen.GetNodeOrNull<Control>("LeftContainer/AscensionPanel") is { Visible: true } ascension)
        {
            Place(ascension, (w - 634f) / 2f, y, 634f, 117f, capture);
            GrowCharacterTargets(screen);
            y += 117f + Gap;
        }
        // The character buttons hang from a 40 unit anchor: 218 units left of it to 257 right, 169 to 15 units above it.
        Place(screen.GetNodeOrNull<Control>("LeftContainer/CharSelectButtons"), w / 2f - 20f, y + 169f, 40f, 40f, capture);
        if (screen.GetNodeOrNull<Control>("LeftContainer/CharSelectButtons/ButtonContainer") is { } characters)
            foreach (Node child in characters.GetChildren())
                if (child is Control button && button.GetType().Name == "NCharacterSelectButton") GrowModeTarget(button);
        y += 154f + 2f * Gap;

        var header = screen.GetNodeOrNull<Control>("RightContainer/HBoxContainer");
        Place(header, 24f, y + (target - 51f) / 2f, w - 48f, 51f, capture);
        var randomize = header?.GetNodeOrNull<Control>("CustomRunRandomizeButton");
        GrowModeTarget(randomize);
        if (randomize?.GetNodeOrNull<RichTextLabel>("Label") is { } caption) SetRichTextSize(caption, 28);
        y += target + Gap;
        float contentBottom = PlaceRunDisclaimer(screen, w, h, capture);
        // The list's scrollbar stands at its right edge: 48 units, kept inside the screen.
        Place(screen.GetNodeOrNull<Control>("RightContainer/ModifiersList"), 16f, y, w - 64f, Math.Max(1f, contentBottom - y), capture);
        // Scrolled-out rows would intercept taps on the controls above the list.
        SetKept(screen.GetNodeOrNull<Control>("RightContainer/ModifiersList/ScrollContainer/Mask"), "clip_contents", true);
        LayoutModifierRows(screen, target, capture, label => SetRichTextSize(label, 28));

        Place(screen.GetNodeOrNull<Control>("ReadyAndWaitingPanel"), (w - 736f) / 2f, h * 0.4f, 736f, 122f, capture);
    }

    internal static void LayoutCustomModes(Control dropdown, float height, Action<Control> capture, Action<Label> enlarge)
    {
        if (dropdown.GetNodeOrNull<Control>("%DropdownContainer") is not { } panel || !panel.IsVisibleInTree()) return;
        // The trigger's padding reaches into the first option. Keep the open list in front of it.
        if (dropdown.GetNodeOrNull<Control>(PhoneHitArea.NodeName) is { } pad && pad.GetIndex() > 0)
            dropdown.MoveChild(pad, 0);
        bool resized = false;
        foreach (Node child in panel.GetNode("VBoxContainer").GetChildren())
        {
            if (child is not Control item || item.GetType().Name != "NCustomGameModeDropdownItem" ||
                item.CustomMinimumSize.Y == height) continue;
            capture(panel);
            capture(item);
            item.CustomMinimumSize = new Vector2(item.CustomMinimumSize.X, height);
            item.Size = new Vector2(item.Size.X, height);
            enlarge(item.GetNode<Label>("Label"));
            resized = true;
        }
        if (resized) panel.Call("RefreshLayout");
    }

    internal static void LayoutModifierRows(Control screen, float height, Action<Control> capture, Action<RichTextLabel> enlarge)
    {
        if (screen.GetNodeOrNull<Control>("RightContainer/ModifiersList/ScrollContainer/Mask/Content") is not { } rows) return;
        foreach (Node child in rows.GetChildren())
        {
            if (child is not Control row || row.GetType().Name != "NRunModifierTickbox" || row.CustomMinimumSize.Y == height) continue;
            capture(row);
            row.CustomMinimumSize = new Vector2(row.CustomMinimumSize.X, height);
            if (row.GetNodeOrNull<Control>("HBoxContainer/TickboxVisuals") is { } tick)
            {
                capture(tick);
                tick.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            }
            if (row.GetNodeOrNull<RichTextLabel>("HBoxContainer/Description") is { } label) enlarge(label);
        }
    }

    /// <summary>
    /// The daily challenge and its modifiers sit above the leaderboard and navigation.
    /// </summary>
    private static void LayoutDailyRun(Control screen, float w, float h, Action<Control> capture)
    {
        Fill(screen.GetNodeOrNull<Control>("ChallengeContainer"), w, h, capture);

        float y = 0f;
        Place(screen.GetNodeOrNull<Control>("ChallengeContainer/Title"), 0f, y, w, 120f, capture);
        y += 110f;
        Place(screen.GetNodeOrNull<Control>("ChallengeContainer/Date"), 0f, y, w, 36f, capture);
        y += 37f;
        Place(screen.GetNodeOrNull<Control>("ChallengeContainer/TimeLeft"), (w - 465f) / 2f, y, 465f, 31f, capture);
        y += 31f + Gap;
        if (screen.GetNodeOrNull<Control>("ChallengeContainer/CenterContainer") is { } center)
        {
            float centerHeight = Math.Max(64f, center.GetCombinedMinimumSize().Y);
            Place(center, (w - 844f) / 2f, y, 844f, centerHeight, capture);
            y += centerHeight + Gap;
        }
        float modifiersLeft = (w - 576f) / 2f;
        if (screen.GetNodeOrNull<Label>("ChallengeContainer/ModifiersLabel") is { } heading)
        {
            float headingHeight = Math.Max(40f, heading.GetCombinedMinimumSize().Y);
            Place(heading, modifiersLeft - 19f, y, 300f, headingHeight, capture);
            y += headingHeight + Gap;
        }
        if (screen.GetNodeOrNull<VBoxContainer>("ChallengeContainer/ModifiersContainer") is { } modifiers)
        {
            capture(modifiers);
            modifiers.GrowVertical = Control.GrowDirection.End;
            float listHeight = Math.Max(216f, modifiers.GetCombinedMinimumSize().Y);
            Place(modifiers, modifiersLeft, y, 576f, listHeight, capture);
            y += listHeight + Gap;
        }

        float contentBottom = PlaceRunDisclaimer(screen, w, h, capture);
        if (screen.GetNodeOrNull<Control>("Leaderboards") is { } board)
        {
            const float boardHeight = 953f;
            float scale = Math.Clamp((contentBottom - y) / boardHeight, 0.01f, 1f);
            Place(board, w * (1f - scale) / 2f, y, w, boardHeight, capture);
            board.PivotOffset = Vector2.Zero;
            board.Scale = Vector2.One * scale;
        }
        Place(screen.GetNodeOrNull<Control>("ScoreWarning"), w - 110f, y + 50f, 94f, 79f, capture);
        Place(screen.GetNodeOrNull<Control>("ReadyAndWaitingPanel"), (w - 736f) / 2f, y + 400f, 736f, 122f, capture);
    }

    /// <summary>
    /// The corner buttons place themselves from the game window's size in the screen's own units: in the corners on a
    /// desktop, inside the screen under the width fit (a screen drawn smaller), past the corners on a screen drawn larger.
    /// Their places come from the screen's size instead, and the window's next resize puts the game's back (landscape).
    /// The confirm button's picture, which runs 40 units past the corner on a desktop, stays inside. A back button waiting
    /// out of sight (the custom run's Unready) waits its whole width past the edge: the game's 220 units are less than
    /// its width on a screen drawn larger.
    /// </summary>
    private static void KeepCornerButtons(Control screen, float? top = null)
    {
        if (screen.GetNodeOrNull<Control>("ConfirmButton") is { } confirm && Get<Vector2>(confirm, "_posOffset") is Vector2 offset)
        {
            Vector2 show = screen.Size - offset;
            show.X = Math.Min(show.X, screen.Size.X - confirm.Size.X);
            if (top.HasValue) show.Y = top.Value;
            SetPlaces(confirm, show, show + new Vector2(180f, 0f));
        }
        if (screen.GetNodeOrNull<Control>("UnreadyButton") is { } unready && Get<Vector2>(unready, "_posOffset") is Vector2 backOffset)
        {
            var show = new Vector2(-backOffset.X, screen.Size.Y - backOffset.Y);
            if (top.HasValue) show.Y = top.Value;
            SetPlaces(unready, show, new Vector2(Math.Min(show.X - 180f, -unready.Size.X - 20f), show.Y));
        }
    }

    /// <summary>
    /// The back button's top in the screen's virtual units: the game places it at <c>_showPos</c> on the
    /// canvas regardless of the screen's scale; returns <paramref name="fallback"/> if it cannot be read.
    /// </summary>
    private static float BackButtonTop(Control screen, float fallback)
    {
        if (screen.GetNodeOrNull<Control>("BackButton") is not { } back || Get<Vector2>(back, "_showPos") is not Vector2 show) return fallback;
        float scale = screen.GetGlobalTransformWithCanvas().Scale.Y;
        if (scale <= 0f) return fallback;
        return (show.Y - screen.GetGlobalTransformWithCanvas().Origin.Y) / scale;
    }

    /// <summary>
    /// Gives a corner button its places, and puts it at the one it belongs at unless it is sliding: a slide started before
    /// the places changed ends at the old one.
    /// </summary>
    private static void SetPlaces(Control button, Vector2 show, Vector2 hide)
    {
        Field(button, "_showPos")?.SetValue(button, show);
        Field(button, "_hidePos")?.SetValue(button, hide);
        if (Get<Tween>(button, "_moveTween") is Tween tween && tween.IsValid() && tween.IsRunning()) return;
        Vector2 target = Get<bool>(button, "_isEnabled") is true ? show : hide;
        if (button.Position.DistanceSquaredTo(target) > 1f) button.Position = target;
    }

    private static readonly Dictionary<(Type, string), FieldInfo?> Fields = new();

    private static FieldInfo? Field(object target, string name)
    {
        Type type = target.GetType();
        if (!Fields.TryGetValue((type, name), out FieldInfo? field))
            Fields[(type, name)] = field = FindField(type, name);
        return field;
    }

    private static object? Get<T>(object target, string name) => Field(target, name)?.GetValue(target) is T value ? value : null;

    private static FieldInfo? FindField(Type? type, string name)
    {
        for (; type != null; type = type.BaseType)
            if (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } field)
                return field;
        return null;
    }

    private static float PlaceRunDisclaimer(Control screen, float w, float h, Action<Control> capture)
    {
        float confirmTop = screen.GetNodeOrNull<Control>("ConfirmButton") is { } confirm &&
            Get<Vector2>(confirm, "_posOffset") is Vector2 offset ? h - offset.Y : h - CornerButtonsTop;
        float bottom = Math.Min(confirmTop, BackButtonTop(screen, h - CornerButtonsTop)) - 32f;
        if (screen.GetNodeOrNull<Label>("Disclaimer") is not { Visible: true } warning) return bottom;
        SetKept(warning, "autowrap_mode", (int)TextServer.AutowrapMode.WordSmart);
        SetKept(warning, "AutoSizeEnabled", false);
        SetKept(warning, "theme_override_font_sizes/font_size", 28);
        float width = w - 64f;
        if (Math.Abs(warning.Size.X - width) > 0.5f) Place(warning, 32f, 0f, width, 1f, capture);
        float height = warning.GetMinimumSize().Y + 4f;
        float top = bottom - height;
        Place(warning, 32f, top, width, height, capture);
        return top - Gap;
    }

    /// <summary>A desktop half spread over the whole virtual canvas, so its children are placed in canvas units.</summary>
    private static void Fill(Control? control, float w, float h, Action<Control> capture) => Place(control, 0f, 0f, w, h, capture);

    /// <summary>Puts a control at a rectangle of its parent (the screen, or a half filling it), changing only what differs.</summary>
    private static void Place(Control? control, float x, float y, float w, float h, Action<Control> capture)
    {
        if (control == null) return;
        capture(control);
        if (control.AnchorLeft != 0f || control.AnchorTop != 0f || control.AnchorRight != 0f || control.AnchorBottom != 0f)
        {
            control.AnchorLeft = 0f;
            control.AnchorTop = 0f;
            control.AnchorRight = 0f;
            control.AnchorBottom = 0f;
        }
        if (MathF.Abs(control.OffsetLeft - x) > 0.5f) control.OffsetLeft = x;
        if (MathF.Abs(control.OffsetTop - y) > 0.5f) control.OffsetTop = y;
        if (MathF.Abs(control.OffsetRight - (x + w)) > 0.5f) control.OffsetRight = x + w;
        if (MathF.Abs(control.OffsetBottom - (y + h)) > 0.5f) control.OffsetBottom = y + h;
    }

    private static readonly Dictionary<(ulong Id, string Property), Variant> OriginalProperties = new();
    private static readonly List<(ulong Child, ulong Parent, int Index)> OriginalParents = new();

    /// <summary>
    /// Sets any property of a node (a grid's <c>columns</c>, a label's <c>autowrap_mode</c>, a font size override such as
    /// <c>theme_override_font_sizes/font_size</c>), keeping its desktop value for landscape, and changing only what
    /// differs, so it can run every frame. An override the desktop did not have is removed on the way back.
    /// </summary>
    private static void SetKept(GodotObject? target, string property, Variant value)
    {
        if (target == null) return;
        var key = (target.GetInstanceId(), property);
        Variant current = target.Get(property);
        if (!OriginalProperties.ContainsKey(key)) OriginalProperties[key] = current;
        if (!SameValue(current, value)) target.Set(property, value);
    }

    private static bool SameValue(Variant a, Variant b)
    {
        if (a.VariantType != b.VariantType) return false;
        return a.VariantType switch
        {
            Variant.Type.Nil => true,
            Variant.Type.Bool => a.AsBool() == b.AsBool(),
            Variant.Type.Int => a.AsInt64() == b.AsInt64(),
            Variant.Type.Float => Math.Abs(a.AsDouble() - b.AsDouble()) < 0.01,
            Variant.Type.Vector2 => a.AsVector2().DistanceSquaredTo(b.AsVector2()) < 0.01f,
            Variant.Type.Vector2I => a.AsVector2I() == b.AsVector2I(),
            Variant.Type.String => a.AsString() == b.AsString(),
            Variant.Type.Color => a.AsColor().IsEqualApprox(b.AsColor()),
            _ => false,
        };
    }

    /// <summary>
    /// Moves a node under another parent (at <paramref name="index"/>, or last), keeping its desktop parent and place
    /// among its siblings for landscape. Does nothing when it is already there, so it can run every frame. A container
    /// lays out its children, so this is how a row's items become free to stand in a column.
    /// </summary>
    private static void MoveKept(Node? child, Node? parent, int index = -1)
    {
        if (child == null || parent == null) return;
        Node? from = child.GetParent();
        if (from == parent || from == null) return;
        ulong id = child.GetInstanceId();
        if (!OriginalParents.Exists(entry => entry.Child == id))
            OriginalParents.Add((id, from.GetInstanceId(), child.GetIndex()));
        child.Reparent(parent, keepGlobalTransform: false);
        if (index >= 0) parent.MoveChild(child, Math.Min(index, parent.GetChildCount() - 1));
    }

    public static void RestoreLandscape()
    {
        foreach (ulong id in ModeHitTargets)
            if (GodotObject.InstanceFromId(id) is Control target && GodotObject.IsInstanceValid(target))
                PhoneHitArea.Remove(target);
        ModeHitTargets.Clear();
        // Parents first, in reverse, so every child lands at its own index again.
        for (int i = OriginalParents.Count - 1; i >= 0; i--)
        {
            (ulong childId, ulong parentId, int index) = OriginalParents[i];
            if (GodotObject.InstanceFromId(childId) is not Node child || !GodotObject.IsInstanceValid(child)) continue;
            if (GodotObject.InstanceFromId(parentId) is not Node parent || !GodotObject.IsInstanceValid(parent)) continue;
            if (child.GetParent() == null) parent.AddChild(child);
            else if (child.GetParent() != parent) child.Reparent(parent, keepGlobalTransform: false);
            parent.MoveChild(child, Math.Min(index, parent.GetChildCount() - 1));
        }
        OriginalParents.Clear();
        foreach (((ulong id, string property), Variant value) in OriginalProperties)
        {
            if (GodotObject.InstanceFromId(id) is not GodotObject target || !GodotObject.IsInstanceValid(target)) continue;
            target.Set(property, value);
            // A game label sizes its text only when its box changes, and its box went back first: it sizes again now.
            if (property == "MaxFontSize")
            {
                target.Set("_needsResize", true);
                target.Call("AdjustFontSize");
            }
        }
        OriginalProperties.Clear();
    }

    /// <summary>Forgets kept values of nodes that are gone (a screen closed and freed).</summary>
    public static void PruneDead()
    {
        ModeHitTargets.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (var key in OriginalProperties.Keys.Where(k => !GodotObject.IsInstanceIdValid(k.Id)).ToList()) OriginalProperties.Remove(key);
        OriginalParents.RemoveAll(entry => !GodotObject.IsInstanceIdValid(entry.Child));
    }
}
