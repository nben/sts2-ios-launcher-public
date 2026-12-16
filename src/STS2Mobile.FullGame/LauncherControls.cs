using System;
using System.Collections.Generic;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// The launcher's widgets: the back button, grouped sections, tappable rows with icons and chevrons, toggle switches,
/// segmented pickers, pills, the spinner, section footers and callout cards.
/// </summary>
public static class LauncherControls
{
    public static VBoxContainer Section(string? title, out VBoxContainer rows, string? footer = null)
    {
        var group = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        group.AddThemeConstantOverride("separation", 14);
        if (!string.IsNullOrEmpty(title))
        {
            var heading = LauncherTheme.Text(title.ToUpperInvariant(), LauncherTheme.BodyStrong, LauncherTheme.CaptionSize, LauncherTheme.InkSecondary);
            var inset = new MarginContainer();
            inset.AddThemeConstantOverride("margin_left", 24);
            inset.AddThemeConstantOverride("margin_right", 24);
            inset.AddChild(heading);
            group.AddChild(inset);
        }

        var card = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        card.AddThemeStyleboxOverride("panel", LauncherTheme.Box(LauncherTheme.Surface, Colors.Transparent, 0, LauncherTheme.CardRadius, 0, 0));
        rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 0);
        card.AddChild(rows);
        group.AddChild(card);

        if (!string.IsNullOrEmpty(footer))
            group.AddChild(FooterNote(footer));

        return group;
    }

    /// <summary>iOS inset section footer: explanatory text beneath a grouped card.</summary>
    public static MarginContainer FooterNote(string text, Color? color = null)
    {
        var note = LauncherTheme.Text(text, LauncherTheme.Body, LauncherTheme.CaptionSize, color ?? LauncherTheme.InkSecondary);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        note.AddThemeConstantOverride("line_spacing", 6);
        var inset = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        inset.AddThemeConstantOverride("margin_left", 24);
        inset.AddThemeConstantOverride("margin_right", 24);
        inset.AddChild(note);
        return inset;
    }

    public static Control InsetDivider(int insetLeft = 36)
    {
        var wrap = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        wrap.AddThemeConstantOverride("margin_left", insetLeft);
        wrap.AddThemeConstantOverride("margin_right", 0);
        wrap.AddChild(new ColorRect
        {
            Color = LauncherTheme.Hairline,
            CustomMinimumSize = new Vector2(0, 2),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        return wrap;
    }

    public static PanelContainer Pill(string text, Color fill, Color foreground)
    {
        var pill = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        pill.AddThemeStyleboxOverride("panel", LauncherTheme.Box(fill, Colors.Transparent, 0, LauncherTheme.PillRadius, 22, 8));
        var label = LauncherTheme.Text(text, LauncherTheme.BodyStrong, LauncherTheme.CaptionSize, foreground);
        pill.AddChild(label);
        return pill;
    }

    /// <summary>
    /// Builds one tappable row inside a <see cref="Section"/> that auto-sizes to multi-line titles/subtitles
    /// without clipping. The inner <see cref="Button"/> carries <paramref name="buttonName"/> as its <c>Text</c>
    /// so automated simulator taps can find the button by that name.
    /// </summary>
    public static Control MakeGroupedRow(
        string buttonName,
        string title,
        string? subtitle,
        string? value,
        Color? valueColor,
        LauncherIconKind? icon,
        Color? iconWell,
        Color? iconGlyph,
        bool disclosure,
        bool destructive,
        Action onPress,
        out Button button)
    {
        var container = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, string.IsNullOrEmpty(subtitle) ? LauncherTheme.RowHeight : LauncherTheme.RowHeight + 16),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        container.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        button = new Button
        {
            Text = buttonName,
            ThemeTypeVariation = LauncherTheme.RowButton,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
            FocusMode = Control.FocusModeEnum.None,
        };
        button.Pressed += () =>
        {
            DeviceHaptics.LightTap();
            onPress();
        };
        container.AddChild(button);

        var margin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        margin.AddThemeConstantOverride("margin_left", 32);
        margin.AddThemeConstantOverride("margin_right", 28);
        margin.AddThemeConstantOverride("margin_top", 22);
        margin.AddThemeConstantOverride("margin_bottom", 22);

        var content = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        content.AddThemeConstantOverride("separation", 26);

        if (icon is { } kind)
            content.AddChild(LauncherIcons.Badge(kind, iconWell ?? LauncherTheme.NeutralWell, iconGlyph ?? LauncherTheme.OnAccent));

        var labels = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        labels.AddThemeConstantOverride("separation", 6);
        var titleLabel = LauncherTheme.Text(title, LauncherTheme.BodyStrong, LauncherTheme.RowTitleSize, destructive ? LauncherTheme.DestructiveText : LauncherTheme.Ink);
        titleLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        labels.AddChild(titleLabel);
        if (!string.IsNullOrEmpty(subtitle))
        {
            var sub = LauncherTheme.Text(subtitle, LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.InkSecondary);
            sub.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            sub.AddThemeConstantOverride("line_spacing", 4);
            labels.AddChild(sub);
        }
        content.AddChild(labels);

        if (!string.IsNullOrEmpty(value))
        {
            var val = LauncherTheme.Text(value, LauncherTheme.Figures, LauncherTheme.SmallSize, valueColor ?? LauncherTheme.InkSecondary);
            val.HorizontalAlignment = HorizontalAlignment.Right;
            val.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            content.AddChild(val);
        }

        if (disclosure)
            content.AddChild(LauncherIcons.Make(LauncherIconKind.DisclosureChevron, 34, LauncherTheme.InkTertiary, stroke: 4.0f));

        margin.AddChild(content);
        container.AddChild(margin);
        return container;
    }

    /// <summary>
    /// Builds an iOS Settings-style toggle switch row that auto-sizes to wrapped text.
    /// </summary>
    public static Control MakeToggleRow(
        string buttonName,
        string title,
        string? subtitle,
        bool isOn,
        LauncherIconKind? icon,
        Color? iconWell,
        Color? iconGlyph,
        Action onToggle,
        out Button button)
    {
        var container = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, string.IsNullOrEmpty(subtitle) ? LauncherTheme.RowHeight : LauncherTheme.RowHeight + 16),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        container.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        button = new Button
        {
            Text = buttonName,
            ThemeTypeVariation = LauncherTheme.RowButton,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
            FocusMode = Control.FocusModeEnum.None,
        };
        button.Pressed += () =>
        {
            DeviceHaptics.Selection();
            onToggle();
        };
        container.AddChild(button);

        var margin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        margin.AddThemeConstantOverride("margin_left", 32);
        margin.AddThemeConstantOverride("margin_right", 32);
        margin.AddThemeConstantOverride("margin_top", 22);
        margin.AddThemeConstantOverride("margin_bottom", 22);

        var content = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        content.AddThemeConstantOverride("separation", 26);

        if (icon is { } kind)
            content.AddChild(LauncherIcons.Badge(kind, iconWell ?? LauncherTheme.NeutralWell, iconGlyph ?? LauncherTheme.OnAccent));

        var labels = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        labels.AddThemeConstantOverride("separation", 6);
        var titleLabel = LauncherTheme.Text(title, LauncherTheme.BodyStrong, LauncherTheme.RowTitleSize, LauncherTheme.Ink);
        titleLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        labels.AddChild(titleLabel);
        if (!string.IsNullOrEmpty(subtitle))
        {
            var sub = LauncherTheme.Text(subtitle, LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.InkSecondary);
            sub.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            sub.AddThemeConstantOverride("line_spacing", 4);
            labels.AddChild(sub);
        }
        content.AddChild(labels);
        content.AddChild(MakeSwitchVisual(isOn));

        margin.AddChild(content);
        container.AddChild(margin);
        return container;
    }

    public static Control MakeSwitchVisual(bool isOn)
    {
        const float w = 128, h = 76;
        var visual = new Control
        {
            CustomMinimumSize = new Vector2(w, h),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        visual.Draw += () =>
        {
            float radius = h / 2f;
            Color track = isOn ? LauncherTheme.Success : LauncherTheme.SwitchOffTrack;
            visual.DrawCircle(new(radius, radius), radius, track);
            visual.DrawCircle(new(w - radius, radius), radius, track);
            visual.DrawRect(new Rect2(radius, 0, w - h, h), track, true);
            float thumbR = radius - 7f;
            float thumbX = isOn ? w - radius : radius;
            if (!LauncherTheme.IsDark)
                visual.DrawCircle(new(thumbX, radius + 1.5f), thumbR + 1.0f, new Color(0, 0, 0, 0.10f));
            visual.DrawCircle(new(thumbX, radius), thumbR, LauncherTheme.OnAccent);
        };
        return visual;
    }

    /// <summary>Two-segment picker in the iOS style.</summary>
    public static PanelContainer MakeSegmented(string leftLabel, string rightLabel, bool rightSelected, Action<bool> onSelect, out Button leftButton, out Button rightButton)
    {
        var track = MakeSegmented([leftLabel, rightLabel], rightSelected ? 1 : 0, index => onSelect(index == 1), out Button[] buttons);
        leftButton = buttons[0];
        rightButton = buttons[1];
        return track;
    }

    /// <summary>Segmented picker in the iOS style; four or more labels use the smaller font.</summary>
    public static PanelContainer MakeSegmented(IReadOnlyList<string> labels, int selectedIndex, Action<int> onSelect, out Button[] buttons)
    {
        var track = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        track.AddThemeStyleboxOverride("panel", LauncherTheme.Box(LauncherTheme.SurfaceElevated, Colors.Transparent, 0, 22, 6, 6));
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 6);

        int fontSize = labels.Count >= 4 ? LauncherTheme.CaptionSize : LauncherTheme.SmallSize;
        buttons = new Button[labels.Count];
        for (int i = 0; i < labels.Count; i++)
        {
            int index = i;
            buttons[i] = MakeSegmentButton(labels[i], i == selectedIndex, fontSize, () =>
            {
                DeviceHaptics.Selection();
                onSelect(index);
            });
            row.AddChild(buttons[i]);
        }
        track.AddChild(row);
        return track;
    }

    private static Button MakeSegmentButton(string text, bool active, int fontSize, Action pressed)
    {
        var button = new Button
        {
            Text = text,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, LauncherTheme.MinTouchTarget),
            MouseFilter = Control.MouseFilterEnum.Pass,
            FocusMode = Control.FocusModeEnum.None,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            ClipText = true,
        };
        StyleBox style = active
            ? LauncherTheme.Box(LauncherTheme.SegmentActiveFill, Colors.Transparent, 0, 16, 12, 10)
            : new StyleBoxEmpty();
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
            button.AddThemeStyleboxOverride(state, style);
        Color color = active ? LauncherTheme.Ink : LauncherTheme.InkSecondary;
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(state, color);
        button.AddThemeFontOverride("font", active ? LauncherTheme.BodyStrong : LauncherTheme.Body);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.Pressed += pressed;
        return button;
    }

    public static Control MakeBackButton(Action pressed, out Button button, out Label label, out Control chevron)
    {
        button = new Button
        {
            Text = "Back",
            ThemeTypeVariation = LauncherTheme.RowButton,
            CustomMinimumSize = new Vector2(220, LauncherTheme.MinTouchTarget),
            MouseFilter = Control.MouseFilterEnum.Pass,
            FocusMode = Control.FocusModeEnum.None,
        };
        button.Pressed += () =>
        {
            DeviceHaptics.LightTap();
            pressed();
        };
        var box = new HBoxContainer
        {
            AnchorRight = 1,
            AnchorBottom = 1,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        box.AddThemeConstantOverride("separation", 8);
        chevron = LauncherIcons.Make(LauncherIconKind.BackChevron, 42, () => LauncherTheme.Accent, stroke: 4.8f);
        box.AddChild(chevron);
        label = LauncherTheme.Text("Back", LauncherTheme.BodyStrong, LauncherTheme.NavTitleSize, LauncherTheme.Accent);
        label.VerticalAlignment = VerticalAlignment.Center;
        box.AddChild(label);
        button.AddChild(box);
        return button;
    }

    /// <summary>A callout card with an icon, a bold title and wrapped body text.</summary>
    public static PanelContainer MakeCalloutCard(string title, string body, LauncherIconKind icon, Color fill, Color accent)
    {
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        card.AddThemeStyleboxOverride("panel", LauncherTheme.Box(fill, Colors.Transparent, 0, LauncherTheme.CardRadius, 30, 22));
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 20);

        var iconWrap = new MarginContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkBegin, MouseFilter = Control.MouseFilterEnum.Ignore };
        iconWrap.AddThemeConstantOverride("margin_top", 4);
        iconWrap.AddChild(LauncherIcons.Make(icon, 42, accent, stroke: 4.2f));
        row.AddChild(iconWrap);

        var lines = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 6);
        var titleLbl = LauncherTheme.Text(title, LauncherTheme.BodyStrong, LauncherTheme.BodySize, accent);
        titleLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        lines.AddChild(titleLbl);
        var bodyLbl = LauncherTheme.Text(body, LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.Ink);
        bodyLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        bodyLbl.AddThemeConstantOverride("line_spacing", 6);
        lines.AddChild(bodyLbl);

        row.AddChild(lines);
        card.AddChild(row);
        return card;
    }

    /// <summary>
    /// Builds a >= 44 pt borderless action pill button whose visible display label (and optional icon) can differ from
    /// <paramref name="autoTapLabel"/> so automated simulator taps stay stable while players see display names.
    /// </summary>
    public static Control MakeActionPillButton(
        string autoTapLabel,
        string displayLabel,
        Color fill,
        Color foreground,
        LauncherIconKind? icon,
        bool expandFill,
        bool warningHaptic,
        Action pressed,
        out Button button)
    {
        var container = new PanelContainer
        {
            CustomMinimumSize = new Vector2(LauncherTheme.MinTouchTarget, LauncherTheme.MinTouchTarget),
            SizeFlagsHorizontal = expandFill ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkEnd,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        container.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        button = new Button
        {
            Text = autoTapLabel,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(LauncherTheme.MinTouchTarget, LauncherTheme.MinTouchTarget),
            MouseFilter = Control.MouseFilterEnum.Pass,
            FocusMode = Control.FocusModeEnum.None,
        };
        var normal = LauncherTheme.Box(fill, Colors.Transparent, 0, 24, 0, 0);
        var active = LauncherTheme.Box(fill.Lerp(foreground, 0.20f), Colors.Transparent, 0, 24, 0, 0);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", normal);
        button.AddThemeStyleboxOverride("pressed", active);
        button.AddThemeStyleboxOverride("hover_pressed", active);
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(state, Colors.Transparent);
        button.AddThemeFontSizeOverride("font_size", 1);
        button.Pressed += () =>
        {
            if (warningHaptic) DeviceHaptics.Warning();
            else DeviceHaptics.LightTap();
            pressed();
        };
        container.AddChild(button);

        var pad = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        pad.AddThemeConstantOverride("margin_left", 28);
        pad.AddThemeConstantOverride("margin_right", 28);
        pad.AddThemeConstantOverride("margin_top", 18);
        pad.AddThemeConstantOverride("margin_bottom", 18);

        var row = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddThemeConstantOverride("separation", 14);
        if (icon is { } kind)
            row.AddChild(LauncherIcons.Make(kind, 36, foreground, stroke: 4.0f));

        var label = LauncherTheme.Text(displayLabel, LauncherTheme.BodyStrong, LauncherTheme.SmallSize, foreground);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        if (expandFill)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }
        row.AddChild(label);

        pad.AddChild(row);
        container.AddChild(pad);
        return container;
    }

    /// <summary>
    /// Form input row pairing a <see cref="LineEdit"/> with >= 44 pt Clear, optional Show/Hide password toggle,
    /// and explicit touch Paste controls.
    /// </summary>
    public sealed class LauncherField
    {
        private readonly bool _secret;
        private readonly bool _trimOnPaste;
        private readonly Control _clearControl;
        private readonly Button _clearButton;
        private readonly Control _clearIcon;
        private readonly Button? _secretButton;
        private readonly Control? _secretIconHost;
        private readonly Button _pasteButton;

        public HBoxContainer Root { get; }
        public LineEdit Input { get; }
        public event Action? Changed;

        public LauncherField(string placeholder, LineEdit.VirtualKeyboardTypeEnum keyboard, bool secret, bool trimOnPaste = true)
        {
            _secret = secret;
            _trimOnPaste = trimOnPaste;

            Root = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            Root.AddThemeConstantOverride("separation", 10);

            Input = new LineEdit
            {
                PlaceholderText = placeholder,
                Secret = secret,
                VirtualKeyboardType = keyboard,
                CustomMinimumSize = new Vector2(0, LauncherTheme.TouchHeight),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Pass,
                ContextMenuEnabled = false,
            };
            Input.TextChanged += _ =>
            {
                SyncAccessories();
                Changed?.Invoke();
            };
            Root.AddChild(Input);

            var (clearControl, clearButton, _, clearIcon) = MakeToggleIconButton(
                LauncherIconKind.Clear, () => LauncherTheme.InkSecondary, () =>
                {
                    DeviceHaptics.LightTap();
                    Input.Text = "";
                    SyncAccessories();
                    Input.GrabFocus();
                    Changed?.Invoke();
                });
            _clearControl = clearControl;
            _clearButton = clearButton;
            _clearIcon = clearIcon;
            _clearControl.Visible = false;
            Root.AddChild(_clearControl);

            if (secret)
            {
                var (toggleControl, toggleButton, iconHost, _) = MakeToggleIconButton(
                    LauncherIconKind.Eye, () => LauncherTheme.InkSecondary, ToggleSecret);
                _secretButton = toggleButton;
                _secretIconHost = iconHost;
                Root.AddChild(toggleControl);
            }

            _pasteButton = MakeAccessoryTextButton("Paste", PasteFromClipboard);
            Root.AddChild(_pasteButton);
        }

        public void ApplyTheme()
        {
            StyleAccessoryButton(_clearButton);
            _clearIcon.QueueRedraw();
            if (_secretButton != null) StyleAccessoryButton(_secretButton);
            RefreshSecretIcon();
            StyleAccessoryButton(_pasteButton);
            foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
                _pasteButton.AddThemeColorOverride(state, LauncherTheme.Accent);
        }

        public void SetText(string text)
        {
            Input.Text = text;
            SyncAccessories();
            Changed?.Invoke();
        }

        public void ResetSecret()
        {
            if (!_secret) return;
            Input.Secret = true;
            RefreshSecretIcon();
        }

        public void SyncAccessories() => _clearControl.Visible = Input.Text.Length > 0;

        private void ToggleSecret()
        {
            Input.Secret = !Input.Secret;
            RefreshSecretIcon();
            DeviceHaptics.Selection();
        }

        private void RefreshSecretIcon()
        {
            if (_secretIconHost == null) return;
            foreach (Node child in _secretIconHost.GetChildren())
            {
                _secretIconHost.RemoveChild(child);
                child.QueueFree();
            }
            _secretIconHost.AddChild(LauncherIcons.Make(Input.Secret ? LauncherIconKind.Eye : LauncherIconKind.EyeOff, 40,
                () => Input.Secret ? LauncherTheme.InkSecondary : LauncherTheme.Accent, stroke: 4.0f));
        }

        private void PasteFromClipboard()
        {
            string raw = (DisplayServer.ClipboardGet() ?? "").Replace("\r", "").Replace("\n", "");
            string text = _trimOnPaste ? raw.Trim() : raw;
            if (text.Length == 0)
            {
                DeviceHaptics.Warning();
                return;
            }
            Input.Text = text;
            Input.CaretColumn = text.Length;
            SyncAccessories();
            DeviceHaptics.LightTap();
            Changed?.Invoke();
        }

        private static (Control Root, Button Button, Control IconHost, Control Icon) MakeToggleIconButton(LauncherIconKind kind, Func<Color> color, Action pressed)
        {
            var box = new PanelContainer
            {
                CustomMinimumSize = new Vector2(LauncherTheme.MinTouchTarget, LauncherTheme.TouchHeight),
                MouseFilter = Control.MouseFilterEnum.Pass,
            };
            box.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

            var button = new Button
            {
                CustomMinimumSize = new Vector2(LauncherTheme.MinTouchTarget, LauncherTheme.TouchHeight),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Pass,
                FocusMode = Control.FocusModeEnum.None,
            };
            StyleAccessoryButton(button);
            button.Pressed += pressed;
            box.AddChild(button);

            var host = new CenterContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            var icon = LauncherIcons.Make(kind, 40, color, stroke: 4.0f);
            host.AddChild(icon);
            box.AddChild(host);
            return (box, button, host, icon);
        }

        private static Button MakeAccessoryTextButton(string text, Action pressed)
        {
            var button = new Button
            {
                Text = text,
                CustomMinimumSize = new Vector2(144, LauncherTheme.TouchHeight),
                MouseFilter = Control.MouseFilterEnum.Pass,
                FocusMode = Control.FocusModeEnum.None,
            };
            StyleAccessoryButton(button);
            foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
                button.AddThemeColorOverride(state, LauncherTheme.Accent);
            button.AddThemeFontOverride("font", LauncherTheme.BodyStrong);
            button.AddThemeFontSizeOverride("font_size", LauncherTheme.SmallSize);
            button.Pressed += pressed;
            return button;
        }

        private static void StyleAccessoryButton(Button button)
        {
            var normal = LauncherTheme.Box(LauncherTheme.SurfaceElevated, Colors.Transparent, 0, LauncherTheme.FieldRadius, 18, 12);
            var pressed = LauncherTheme.Box(LauncherTheme.SurfaceElevated.Lerp(LauncherTheme.Ink, 0.12f), Colors.Transparent, 0, LauncherTheme.FieldRadius, 18, 12);
            button.AddThemeStyleboxOverride("normal", normal);
            button.AddThemeStyleboxOverride("hover", normal);
            button.AddThemeStyleboxOverride("pressed", pressed);
            button.AddThemeStyleboxOverride("hover_pressed", pressed);
            button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        }
    }

    /// <summary>12-spoke iOS-style activity indicator drawn on a plain Control with a timer (no Godot script class needed).</summary>
    public static Control MakeSpinner(float size = 72)
    {
        int phase = 0;
        var spinner = new Control
        {
            CustomMinimumSize = new Vector2(size, size),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var timer = new Godot.Timer { WaitTime = 0.08, Autostart = true, OneShot = false };
        timer.Timeout += () =>
        {
            if (!spinner.IsVisibleInTree()) return;
            phase = (phase + 1) % 12;
            spinner.QueueRedraw();
        };
        spinner.AddChild(timer);
        spinner.Draw += () =>
        {
            Vector2 center = spinner.Size / 2f;
            float outer = MathF.Min(spinner.Size.X, spinner.Size.Y) * 0.44f;
            float inner = outer * 0.50f;
            for (int i = 0; i < 12; i++)
            {
                float angle = i * Mathf.Tau / 12f;
                int dist = (phase - i + 12) % 12;
                float alpha = MathF.Max(0.18f, 1f - dist * 0.08f);
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                spinner.DrawLine(center + dir * inner, center + dir * outer, new Color(LauncherTheme.Ink, alpha), 5.5f, true);
            }
        };
        return spinner;
    }
}
