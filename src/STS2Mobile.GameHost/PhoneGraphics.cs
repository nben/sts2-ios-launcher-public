using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.Saves;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// The phone's settings in the game's own Graphics tab, in place of the desktop-only window rows: orientation, Screen Fit,
/// haptics, and the battery and heat choices (kept in <see cref="PhoneGraphicsSettings"/>), with the frame cap they ask for.
/// The render resolution is applied by native code at launch (<c>native/power_state.mm</c>). It also holds the orientation
/// layout and the touch helpers that run each frame. A failure here leaves the game as it was.
/// </summary>
public sealed partial class PhoneGraphics : Node
{
    private const string SettingsPath = "user://" + PhoneGraphicsSettings.FileName;
    private static readonly string[] DesktopRows =
        ["Fullscreen", "FullscreenDivider", "DisplaySelection", "Line11", "WindowedResolution", "Line12",
         "AspectRatio", "Line10", "WindowResizing", "Line14", "VSync", "Line13"];
    // "Custom" is only listed while it is in force, so paging never lands on a choice that changes nothing.
    private static readonly string[] PresetChoices = ["Off", "Balanced", "Maximum"];
    private static readonly string[] PresetChoicesWithCustom = [.. PresetChoices, "Custom"];
    private static readonly string[] ResolutionChoices = ["100%", "83%", "67%"];
    private static readonly string[] ScreenFitChoices = ["Safe Area", "Full Screen"];
    private static readonly string[] OffOn = ["Off", "On"];
    private readonly HashSet<int> _touches = new();
    private readonly List<PhoneOptionPaginator> _rows = new();
    private readonly PortraitLayout _portraitLayout = new();
    private readonly PhoneTouchCards _touchCards = new();
    private readonly PhoneTouchScroll _touchScroll = new();
    private readonly PhoneHoverTips _hoverTips = new();
    private readonly PhoneCardRewardChoice _cardRewardChoice = new();
    private readonly PhoneRewardTapGuard _rewardTapGuard = new();
    private readonly PhoneChoiceConfirm _choiceConfirm = new();
    private readonly PhoneHaptics _haptics = new();
    private readonly InspectRelicPaging _relicPaging = new();
    private readonly long _origin = Stopwatch.GetTimestamp();
    private PhoneGraphicsSettings _settings = PhoneGraphicsSettings.Default;
    private string _path = "";
    private double _appliedFactor = 1;
    private double _lastTouch;
    private bool _gameRunning;
    private bool _focused = true;
    private MegaRichTextLabel? _resolutionLabel;
    private NSettingsPanel? _activeGraphicsPanel;
    private Control? _portraitDefaultRow;
    private Control? _portraitDefaultDivider;
    private Control? _screenFitRow;
    private Control? _screenFitDivider;
    private Control? _potionPopup;
    private bool _touchHelpersActive;
    private bool _disabled;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        try
        {
            _path = ProjectSettings.GlobalizePath(SettingsPath);
            _settings = PhoneGraphicsSettings.Load(_path).NormalizeForGameLaunch();
            SafeAreaCanvas.SetScreenFit(_settings.ScreenFit);
            PhoneHaptics.Enabled = _settings.HapticsEnabled;
            _appliedFactor = DevicePower.RenderScale();
            GD.Print("Phone graphics: ", _settings.Describe(_appliedFactor));
            GetTree().Root.WindowInput += OnWindowInput;
            GetTree().NodeAdded += OnNodeAdded;
            _touchHelpersActive = SafeAreaCanvas.IsPortrait;
            if (_touchHelpersActive)
            {
                _touchCards.Attach(GetTree());
                _touchScroll.Attach(GetTree());
            }
            _cardRewardChoice.TouchPressed += _touchScroll.OnRewardPressed;
            _choiceConfirm.TouchPressed += _touchScroll.OnRewardPressed;
            GetTree().ProcessFrame += OnTouchFrame;
        }
        catch (Exception error)
        {
            Disable(error);
        }
    }

    public override void _ExitTree() => Detach();

    private void Detach()
    {
        _portraitLayout.Detach();
        RenderingServer.FramePreDraw -= _hoverTips.CaptureEndTurnOverlap;
        _touchCards.Detach();
        _cardRewardChoice.TouchPressed -= _touchScroll.OnRewardPressed;
        _choiceConfirm.TouchPressed -= _touchScroll.OnRewardPressed;
        _touchScroll.Detach();
        _hoverTips.Release();
        _cardRewardChoice.Suspend();
        _choiceConfirm.Suspend();
        _rewardTapGuard.Suspend();
        _haptics.Detach();
        _touchHelpersActive = false;
        _potionPopup = null;
        if (GetTree() is { } tree)
        {
            if (IsInstanceValid(tree.Root)) tree.Root.WindowInput -= OnWindowInput;
            tree.NodeAdded -= OnNodeAdded;
            tree.ProcessFrame -= OnTouchFrame;
        }
    }

    // Touch helpers run only in portrait; landscape uses the game's own touch controls.
    private void OnTouchFrame()
    {
        if (!_gameRunning) return;
        SyncTouchHelpers(SafeAreaCanvas.IsPortrait);
        if (!_touchHelpersActive || !SafeAreaCanvas.IsPortrait) return;
        SceneTree tree = GetTree();
        if (!GodotObject.IsInstanceValid(tree) || !GodotObject.IsInstanceValid(tree.Root)) return;
        _touchCards.OnProcessFrame(tree);
        _hoverTips.OnProcessFrame(tree);
        _cardRewardChoice.OnProcessFrame();
        _rewardTapGuard.OnProcessFrame();
        _choiceConfirm.OnProcessFrame();
        _relicPaging.OnProcessFrame();
        _touchCards.SetHandHiddenBehindRewards(_rewardTapGuard.HasVisibleScreen || _cardRewardChoice.HasVisibleScreen);
    }

    private void SyncTouchHelpers(bool portrait)
    {
        if (_touchHelpersActive == portrait) return;
        _touchHelpersActive = portrait;
        SceneTree tree = GetTree();
        if (!GodotObject.IsInstanceValid(tree)) return;
        if (portrait)
        {
            _touchCards.Attach(tree);
            _touchScroll.Attach(tree);
            if (GodotObject.IsInstanceValid(tree.Root))
                foreach (Node node in Walk(tree.Root)) TouchHelperNodeAdded(node);
        }
        else
        {
            _touchCards.Detach();
            _touchScroll.Detach();
            _hoverTips.Release();
            _cardRewardChoice.Suspend();
            _choiceConfirm.Suspend();
            _rewardTapGuard.Suspend();
            _potionPopup = null;
        }
    }

    private static IEnumerable<Node> Walk(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Node node = stack.Pop();
            yield return node;
            for (int i = node.GetChildCount() - 1; i >= 0; i--)
                stack.Push(node.GetChild(i));
        }
    }

    /// <summary>Called once the real game has started and its settings save is loaded.</summary>
    public void GameStarted()
    {
        if (_disabled) return;
        try
        {
            // Reload from disk so changes made on the launcher's Settings screen after _Ready() take effect
            // rather than being overwritten. The imported desktop settings say 2x MSAA, which the phone never
            // applies at launch, so clear that row once while preserving any later player choice.
            PhoneGraphicsSettings previous = _settings;
            _settings = PhoneGraphicsSettings.PrepareForGameStart(
                _path,
                () =>
                {
                    SaveManager.Instance.SettingsSave.Msaa = 0;
                    SaveManager.Instance.SaveSettings();
                },
                error => GD.PushError("Phone graphics not saved: " + error.Message));
            SafeAreaCanvas.SetScreenFit(_settings.ScreenFit);
            PhoneHaptics.Enabled = _settings.HapticsEnabled;
            if (_settings != previous) GD.Print("Phone graphics: ", _settings.Describe(_appliedFactor));
            _gameRunning = true;
            _portraitLayout.Attach(GetTree(), _settings.StartInPortrait);
            RenderingServer.FramePreDraw += _hoverTips.CaptureEndTurnOverlap;
            _portraitLayout.SyncLandscapeCanvas();
            _portraitLayout.ApplyImmediate();
            SyncTouchHelpers(SafeAreaCanvas.IsPortrait);
        }
        catch (Exception error)
        {
            Disable(error);
        }
    }

    public override void _Process(double delta)
    {
        if (!_gameRunning || !_focused) return;
        try
        {
            double now = Now();
            if (_touches.Count > 0) _lastTouch = now;
            int target = FrameRateGovernor.Target(SaveManager.Instance.SettingsSave.FpsLimit, _settings, _touches.Count > 0,
                now - _lastTouch, _settings.CoolDownWhenHot ? DevicePower.ThermalState() : DevicePower.UnknownThermalState);
            if (Engine.MaxFps != target) Engine.MaxFps = target;
        }
        catch (Exception error)
        {
            Disable(error);
        }
    }

    public override void _Notification(int what)
    {
        // While the app is in the background the game's own handler owns the frame cap.
        if (what == NotificationApplicationFocusOut) _focused = false;
        else if (what == NotificationApplicationFocusIn)
        {
            _focused = true;
            _lastTouch = Now();
            _portraitLayout.SyncLandscapeCanvas();
        }
    }

    private void OnWindowInput(InputEvent input)
    {
        if (_touchHelpersActive && SafeAreaCanvas.IsPortrait)
        {
            _choiceConfirm.OnWindowInput(input);
            _cardRewardChoice.OnWindowInput(input);
        }
        if (input is InputEventScreenTouch touch)
        {
            if (touch.Pressed) _touches.Add(touch.Index);
            else _touches.Remove(touch.Index);
            _lastTouch = Now();
        }
        else if (input is InputEventScreenDrag) _lastTouch = Now();
    }

    private void OnNodeAdded(Node node)
    {
        if (node is NSettingsScreen screen)
            screen.Connect(Node.SignalName.Ready, Callable.From(() => AddRows(screen)), (uint)ConnectFlags.OneShot);
        if (_touchHelpersActive && SafeAreaCanvas.IsPortrait)
            TouchHelperNodeAdded(node);
    }

    private void TouchHelperNodeAdded(Node node)
    {
        if (!SafeAreaCanvas.IsPortrait) return;
        if (node is Control selection && selection.GetType().BaseType?.Name == "NCardGridSelectionScreen")
        {
            if (selection.IsNodeReady()) PhoneSelectionCount.Attach(selection);
            else selection.Connect(Node.SignalName.Ready, Callable.From(() =>
            {
                if (SafeAreaCanvas.IsPortrait) PhoneSelectionCount.Attach(selection);
            }), (uint)ConnectFlags.OneShot);
        }
        if (node is Control rewards && rewards.GetType().Name == "NRewardsScreen")
        {
            if (rewards.IsNodeReady()) PhoneRewardTapGuard.LabelSkipRewards(rewards);
            else rewards.Connect(Node.SignalName.Ready, Callable.From(() =>
            {
                if (SafeAreaCanvas.IsPortrait) PhoneRewardTapGuard.LabelSkipRewards(rewards);
            }), (uint)ConnectFlags.OneShot);
        }
        if (node is Control popup && popup.GetType().FullName == "MegaCrit.Sts2.Core.Nodes.Potions.NPotionPopup")
        {
            _potionPopup = popup;
            popup.TreeExiting += () => { if (_potionPopup == popup) _potionPopup = null; };
        }
        _choiceConfirm.OnNodeAdded(node);
        _cardRewardChoice.OnNodeAdded(node);
        _haptics.OnNodeAdded(node);
        _rewardTapGuard.OnNodeAdded(node);
        _relicPaging.OnNodeAdded(node);
    }

    public override void _Input(InputEvent input)
    {
        if (!_touchHelpersActive || !SafeAreaCanvas.IsPortrait) return;
        // The game closes the popup on an outside release. Keep its matching press off the loot underneath.
        if (_potionPopup is { } popup && input is InputEventMouseButton
            { Pressed: true, ButtonIndex: MouseButton.Left } mouse && mouse.Device == InputEvent.DeviceIdEmulation &&
            popup.IsVisibleInTree() && !new Rect2(Vector2.Zero, popup.Size).HasPoint(popup.GetLocalMousePosition()))
        {
            popup.GetViewport().SetInputAsHandled();
            return;
        }
        _touchCards.OnInput(GetViewport(), input, _hoverTips);
    }

    private void AddRows(NSettingsScreen screen)
    {
        try
        {
            var panel = screen.GetNode<NSettingsPanel>("%GraphicsSettings");
            VBoxContainer content = panel.Content;
            foreach (string name in DesktopRows)
            {
                if (content.GetNodeOrNull<CanvasItem>(name) is not { } row) continue;
                row.Visible = false;
                foreach (Node child in row.GetChildren())
                    if (child is CanvasItem anchor && child.GetType().Name == "NDropdownPositioner") anchor.Visible = false;
            }
            // The dropdowns are siblings of the list. A hidden anchor can still position one over FPS Limit.
            foreach (string name in new[] { "DisplayDropdown", "ResolutionDropdown", "AspectRatioDropdown" })
                if (panel.GetNodeOrNull<Control>(name) is { } dropdown) dropdown.Visible = false;
            var template = content.GetNode<Control>("Msaa");
            var divider = content.GetNode<Control>("Line6");
            int index = divider.GetIndex() + 1;
            _rows.RemoveAll(row => !IsInstanceValid(row));
            _activeGraphicsPanel = panel;
            index = AddRow(content, template, divider, index, "Portrait Mode", () => OffOn,
                () => _settings.PortraitMode ? 1 : 0,
                choice =>
                {
                    Store(_settings.WithPortraitMode(choice == 1));
                    RefreshOrientationRows();
                    _hoverTips.Release();
                    _portraitLayout.Apply(GetTree(), _settings.PortraitMode);
                    SyncTouchHelpers(_settings.PortraitMode && SafeAreaCanvas.IsPortrait);
                },
                out _, out _, out _, subtitle: "Off keeps the game in landscape. On switches to portrait now.");
            index = AddRow(content, template, divider, index, "Set Portrait as Default", () => OffOn,
                () => _settings.PortraitDefault ? 1 : 0,
                choice => Store(_settings.WithPortraitDefault(choice == 1)),
                out _, out _portraitDefaultRow, out _portraitDefaultDivider,
                indentLeft: 44, subtitle: "Launch directly in Portrait when opening the game.");
            index = AddRow(content, template, divider, index, "Screen Fit", () => ScreenFitChoices,
                () => _settings.ScreenFit == ScreenFit.FullScreen ? 1 : 0,
                choice =>
                {
                    ScreenFit fit = choice == 1 ? ScreenFit.FullScreen : ScreenFit.SafeArea;
                    Store(_settings with { ScreenFit = fit });
                    _portraitLayout.ApplyScreenFit(fit);
                    PhoneHaptics.Selection();
                },
                out _, out _screenFitRow, out _screenFitDivider,
                subtitle: "Landscape only. Safe Area clears the notch; Full Screen fills the display.");
            index = AddRow(content, template, divider, index, "In-Game Haptics", () => OffOn,
                () => _settings.HapticsEnabled ? 1 : 0,
                choice =>
                {
                    Store(_settings with { HapticsEnabled = choice == 1 });
                    PhoneHaptics.Selection();
                },
                out _, out _, out _,
                subtitle: "Taptic feedback for cards, choices, purchases, and the map.");
            index = AddRow(content, template, divider, index, "Battery Saver",
                () => _settings.Preset == BatteryPreset.Custom ? PresetChoicesWithCustom : PresetChoices,
                () => (int)_settings.Preset, choice => Store(_settings.WithPreset((BatteryPreset)choice)), out _, out _, out _);
            index = AddRow(content, template, divider, index, ResolutionTitle(), () => ResolutionChoices,
                () => (int)_settings.Resolution, choice => Store(_settings with { Resolution = (RenderResolution)choice }), out _resolutionLabel, out _, out _);
            index = AddRow(content, template, divider, index, "Lower FPS When Idle", () => OffOn,
                () => _settings.LowerIdleFrameRate ? 1 : 0, choice => Store(_settings with { LowerIdleFrameRate = choice == 1 }), out _, out _, out _);
            AddRow(content, template, divider, index, "Cool Down When Hot", () => OffOn,
                () => _settings.CoolDownWhenHot ? 1 : 0, choice => Store(_settings with { CoolDownWhenHot = choice == 1 }), out _, out _, out _);
            RefreshOrientationRows();
            _portraitLayout.ApplyImmediate();
            // Wrapped subtitles can start one character wide before the first container layout.
            content.MinimumSizeChanged += () =>
            {
                if (panel.IsInsideTree() && !SafeAreaCanvas.IsPortrait && LandscapeSafeArea.Measure(panel.GetWindow()).IsDesktopSized)
                    panel.CallDeferred(NSettingsPanel.MethodName.RefreshSize);
            };
            panel.Call(NSettingsPanel.MethodName.RefreshSize);
            panel.Call(NSettingsPanel.MethodName.UpdateNavigation);
        }
        catch (Exception error)
        {
            // The settings screen keeps working without the phone rows.
            GD.PushError("Phone graphics rows not added: " + error.GetType().Name + ": " + error.Message);
        }
    }

    private void RefreshOrientationRows()
    {
        bool portrait = _settings.PortraitMode;
        if (_portraitDefaultRow != null && IsInstanceValid(_portraitDefaultRow)) _portraitDefaultRow.Visible = portrait;
        if (_portraitDefaultDivider != null && IsInstanceValid(_portraitDefaultDivider)) _portraitDefaultDivider.Visible = portrait;
        if (_screenFitRow != null && IsInstanceValid(_screenFitRow)) _screenFitRow.Visible = !portrait;
        if (_screenFitDivider != null && IsInstanceValid(_screenFitDivider)) _screenFitDivider.Visible = !portrait;
        if (_activeGraphicsPanel != null && IsInstanceValid(_activeGraphicsPanel) && _activeGraphicsPanel.IsNodeReady())
        {
            _activeGraphicsPanel.Call(NSettingsPanel.MethodName.RefreshSize);
            _activeGraphicsPanel.Call(NSettingsPanel.MethodName.UpdateNavigation);
        }
    }

    private int AddRow(VBoxContainer content, Control template, Control divider, int index, string title, Func<string[]> choices,
        Func<int> read, Action<int> write, out MegaRichTextLabel label, out Control rowNode, out Control lineNode,
        int indentLeft = 0, string? subtitle = null)
    {
        var row = new MarginContainer
        {
            Name = "Phone" + title.Replace(" ", ""),
            CustomMinimumSize = subtitle == null
                ? template.CustomMinimumSize
                : new Vector2(template.CustomMinimumSize.X, Math.Max(template.CustomMinimumSize.Y, 96f)),
        };
        foreach (string side in new[] { "left", "top", "right", "bottom" })
        {
            int margin = template.GetThemeConstant("margin_" + side) + (side == "left" ? indentLeft : 0);
            if (subtitle != null && side is "top" or "bottom") margin += 10;
            row.AddThemeConstantOverride("margin_" + side, margin);
        }
        label = (MegaRichTextLabel)template.GetNode<MegaRichTextLabel>("Label").Duplicate();
        label.Text = title;
        if (subtitle == null)
        {
            row.AddChild(label);
        }
        else
        {
            label.CustomMinimumSize = new Vector2(0f, 38f);
            var textMargin = new MarginContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            textMargin.AddThemeConstantOverride("margin_right", 344);
            var textStack = new VBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            textStack.AddThemeConstantOverride("separation", 4);
            textStack.AddChild(label);
            var sub = new Label
            {
                Name = "Subtitle",
                Text = subtitle,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(1f, 0f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            sub.AddThemeColorOverride("font_color", new Color(0.66f, 0.75f, 0.80f, 1f));
            sub.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.45f));
            sub.AddThemeConstantOverride("outline_size", 6);
            sub.AddThemeFontSizeOverride("font_size", 25);
            if (label.GetThemeFont("normal_font") is { } font)
                sub.AddThemeFontOverride("font", font);
            textStack.AddChild(sub);
            textMargin.AddChild(textStack);
            row.AddChild(textMargin);
        }
        var paginator = PhoneOptionPaginator.Create(choices, read, write);
        row.AddChild(paginator);
        _rows.Add(paginator);
        content.AddChild(row);
        content.MoveChild(row, index);
        var line = (Control)divider.Duplicate();
        content.AddChild(line);
        content.MoveChild(line, index + 1);
        rowNode = row;
        lineNode = line;
        return index + 2;
    }

    private void Store(PhoneGraphicsSettings settings)
    {
        if (settings == _settings) return;
        _settings = settings;
        PhoneHaptics.Enabled = _settings.HapticsEnabled;
        try
        {
            _settings.Save(_path);
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushError("Phone graphics not saved: " + error.Message);
        }
        GD.Print("Phone graphics: ", _settings.Describe(_appliedFactor));
        // A preset moves several rows at once; show every row's current value.
        foreach (PhoneOptionPaginator row in _rows)
            if (IsInstanceValid(row) && row.IsInsideTree()) row.SetFromSettings();
        if (_resolutionLabel != null && IsInstanceValid(_resolutionLabel)) _resolutionLabel.Text = ResolutionTitle();
    }

    /// <summary>The resolution is chosen before the engine starts, so a new choice needs a restart.</summary>
    private string ResolutionTitle() =>
        Math.Abs(_settings.ResolutionFactor - _appliedFactor) < 0.001 ? "Render Resolution" : "Render Resolution (after restart)";

    private double Now() => Stopwatch.GetElapsedTime(_origin).TotalSeconds;

    private void Disable(Exception error)
    {
        GD.PushError("Phone graphics disabled: " + error.GetType().Name + ": " + error.Message);
        _disabled = true;
        _gameRunning = false;
        SetProcess(false);
        Detach();
    }
}
