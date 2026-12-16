using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Phone-sized landscape layouts for Main Menu, Settings, Pause Menu, Character Select / Blitz,
/// and Singleplayer / Multiplayer Host mode cards. Captures desktop snapshots before modifying controls
/// so live orientation switches and Screen Fit toggles restore them without drift.
/// </summary>
internal sealed class LandscapeMenuLayout
{
    public const string PauseMenuTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu";
    private const string SettingsClipperPath = "ScrollContainer/Mask/Clipper";
    internal const string SettingsSpacerName = "LandscapeScaleSpacer";
    private const int SettingsTabFontSize = 36;

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)> _fontSizes = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _richFontSizes = new();
    private readonly Dictionary<ulong, (int Min, int Max)> _fontLimits = new();
    private readonly HashSet<ulong> _preparedAscensionPanels = new();
    private readonly HashSet<ulong> _wiredMenuLabels = new();
    private readonly HashSet<ulong> _hitTargets = new();
    private readonly HashSet<ulong> _hitHolders = new();
    private readonly HashSet<ulong> _mainMenus = new();
    private readonly HashSet<ulong> _settings = new();
    private readonly HashSet<ulong> _pauseMenus = new();
    private readonly HashSet<ulong> _charSelects = new();
    private readonly HashSet<ulong> _modeSubmenus = new();

    public bool Track(Node node)
    {
        if (node is NMainMenu)
        {
            _mainMenus.Add(node.GetInstanceId());
            return true;
        }
        if (node is NSettingsScreen)
        {
            _settings.Add(node.GetInstanceId());
            return true;
        }
        if (node is not Control control) return false;
        string? fullName = control.GetType().FullName;
        if (fullName == PauseMenuTypeName)
        {
            _pauseMenus.Add(control.GetInstanceId());
            return true;
        }
        if (fullName is PortraitMenuLayout.CharacterSelectTypeName or PortraitMenuLayout.BlitzTypeName)
        {
            _charSelects.Add(control.GetInstanceId());
            return true;
        }
        if (fullName is PortraitMenuLayout.SingleplayerTypeName or PortraitMenuLayout.MultiplayerHostTypeName)
        {
            _modeSubmenus.Add(control.GetInstanceId());
            return true;
        }
        return false;
    }

    public void Apply(Window root)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        foreach (ulong id in _mainMenus)
            if (GodotObject.InstanceFromId(id) is NMainMenu menu && GodotObject.IsInstanceValid(menu) && menu.IsInsideTree())
                LayoutMainMenu(menu, safe);
        foreach (ulong id in _settings)
            if (GodotObject.InstanceFromId(id) is NSettingsScreen screen && GodotObject.IsInstanceValid(screen) && screen.IsInsideTree())
                LayoutSettings(screen, safe);
        foreach (ulong id in _pauseMenus)
            if (GetLive(id) is { } pause) LayoutPauseMenu(pause, safe);
        foreach (ulong id in _charSelects)
            if (GetLive(id) is { } cs) LayoutCharacterSelect(cs, safe);
        foreach (ulong id in _modeSubmenus)
            if (GetLive(id) is { } mode) LayoutModeSubmenu(mode, safe);
    }

    public void OnProcessFrame(Window root)
    {
        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(root);
        foreach (ulong id in _settings)
            if (GodotObject.InstanceFromId(id) is NSettingsScreen screen && GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree())
                UpdateSettingsScrollRoom(screen, forceRefresh: false);
        foreach (ulong id in _pauseMenus)
            if (GetVisible(id) is { } pause) LayoutPauseMenu(pause, safe);
        foreach (ulong id in _charSelects)
            if (GetVisible(id) is { } cs) KeepCharacterSelect(cs, safe);
        foreach (ulong id in _modeSubmenus)
            if (GetVisible(id) is { } mode) LayoutModeSubmenu(mode, safe);
    }

    public void Restore()
    {
        LandscapeSafeArea.RemoveHitPads(_hitTargets, _hitHolders);
        LandscapeSafeArea.RestoreFontSizes(_fontSizes);
        LandscapeSafeArea.RestoreRichFontSizes(_richFontSizes);
        LandscapeSafeArea.RestoreFontLimits(_fontLimits);
        _preparedAscensionPanels.Clear();

        foreach (ulong id in _charSelects)
            if (GetLive(id) is { } cs) StopInfoSlide(cs);

        foreach ((ulong id, PortraitControlSnapshot snap) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snap.Restore(control);

        foreach (ulong id in _mainMenus)
        {
            if (GodotObject.InstanceFromId(id) is not NMainMenu menu || !GodotObject.IsInstanceValid(menu)) continue;
            if (menu.GetNodeOrNull<Control>("%ContinueRunInfo") is { } runInfo &&
                _snapshots.TryGetValue(runInfo.GetInstanceId(), out PortraitControlSnapshot? snap))
                SetRunInfoHome(runInfo, new Vector2(snap.InitialOffsetLeft, snap.InitialOffsetTop));
        }

        foreach (ulong id in _settings)
        {
            if (GodotObject.InstanceFromId(id) is not NSettingsScreen settings || !GodotObject.IsInstanceValid(settings)) continue;
            RefreshSettingsAfterRestore(settings);
        }

        _snapshots.Clear();
    }

    public void Detach()
    {
        Restore();
        _mainMenus.Clear();
        _settings.Clear();
        _pauseMenus.Clear();
        _charSelects.Clear();
        _modeSubmenus.Clear();
        _wiredMenuLabels.Clear();
    }

    public void PruneDead()
    {
        LandscapeSafeArea.PruneSnapshots(_snapshots);
        foreach (HashSet<ulong> set in new[] { _hitTargets, _hitHolders, _mainMenus, _settings, _pauseMenus, _charSelects, _modeSubmenus, _wiredMenuLabels })
            set.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
    }

    private void LayoutMainMenu(NMainMenu menu, LandscapeSafeBounds safe)
    {
        int visibleCount = 4;
        if (menu.GetNodeOrNull<Control>("MainMenuTextButtons") is { } countSource)
            visibleCount = Math.Max(1, countSource.GetChildren().OfType<Control>().Count(c => c.Visible));

        LandscapeMainMenuMetrics layout = LandscapeLayoutMath.ComputeMainMenuLayout(safe, visibleCount);

        if (menu.GetNodeOrNull<Control>("%MainMenuBg/BgContainer/Control") is { } logoHolder)
        {
            PortraitControlSnapshot snap = Capture(logoHolder);
            logoHolder.OffsetLeft = snap.InitialOffsetLeft + layout.LogoOffsetX;
            logoHolder.OffsetRight = snap.InitialOffsetRight + layout.LogoOffsetX;
            logoHolder.OffsetTop = snap.InitialOffsetTop + layout.LogoOffsetY;
            logoHolder.OffsetBottom = snap.InitialOffsetBottom + layout.LogoOffsetY;
        }

        if (menu.GetNodeOrNull<Control>("MainMenuTextButtons") is { } buttons)
        {
            Capture(buttons);
            float width = layout.ButtonsOffsetRight - layout.ButtonsOffsetLeft;
            buttons.AnchorLeft = 0.5f;
            buttons.AnchorRight = 0.5f;
            buttons.AnchorTop = 0.5f;
            buttons.AnchorBottom = 0.5f;
            buttons.OffsetLeft = layout.ButtonsOffsetLeft;
            buttons.OffsetRight = layout.ButtonsOffsetRight;
            buttons.OffsetTop = layout.ButtonsOffsetTop;
            buttons.OffsetBottom = layout.ButtonsOffsetBottom;

            foreach (Control btn in buttons.GetChildren().OfType<Control>())
            {
                Capture(btn);
                btn.CustomMinimumSize = new Vector2(width, layout.RowHeight);
                if (btn.GetChildCount() > 0 && btn.GetChild(0) is Label label)
                {
                    LandscapeSafeArea.SetFontSize(label, layout.FontSize, _fontSizes);
                    ulong lid = label.GetInstanceId();
                    if (_wiredMenuLabels.Add(lid))
                        label.Resized += () => { if (GodotObject.IsInstanceValid(label)) label.PivotOffset = label.Size * 0.5f; };
                    label.PivotOffset = label.Size * 0.5f;
                }
            }
        }

        if (menu.GetNodeOrNull<Control>("%ContinueRunInfo") is { } runInfo)
        {
            PortraitControlSnapshot snap = Capture(runInfo);
            float infoW = runInfo.Size.X > 1f ? runInfo.Size.X : snap.InitialOffsetRight - snap.InitialOffsetLeft;
            float parentX = runInfo.GetParent() is Control parent ? parent.GlobalPosition.X : safe.CenterX;
            float desiredX = Math.Max(snap.InitialOffsetLeft, (layout.ButtonsOffsetRight - layout.ButtonsOffsetLeft) + 12f);
            float maxX = safe.Right - 20f - infoW - parentX;
            float clampedX = Math.Min(desiredX, maxX);
            SetRunInfoHome(runInfo, new Vector2(clampedX, snap.InitialOffsetTop));
        }

        float rightInset = (safe.CanvasWidth - safe.Right) + 18f;
        float leftInset = safe.Left + 18f;
        foreach (string name in new[] { "ChangeProfileButton", "PatchNotesButton", "ReleaseInfo" })
        {
            if (menu.GetNodeOrNull<Control>(name) is not { } topControl) continue;
            PortraitControlSnapshot snap = Capture(topControl);
            if (topControl.AnchorLeft >= 0.5f)
            {
                float shift = Math.Max(0f, rightInset - Math.Max(0f, -snap.InitialOffsetRight));
                topControl.OffsetLeft = snap.InitialOffsetLeft - shift;
                topControl.OffsetRight = snap.InitialOffsetRight - shift;
            }
            else
            {
                float shift = Math.Max(0f, leftInset - Math.Max(0f, snap.InitialOffsetLeft));
                topControl.OffsetLeft = snap.InitialOffsetLeft + shift;
                topControl.OffsetRight = snap.InitialOffsetRight + shift;
            }
            if (name != "ReleaseInfo")
                LandscapeSafeArea.EnsureHitPad(topControl, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders, clampTopToZero: true);
        }

        if (menu.GetNodeOrNull<Control>("ChangeProfileButton") is { } profileButton)
        {
            // The line under the profile name says "Click to edit" in each of the game's languages; on a phone it is left out.
            if (profileButton.FindChild("Description", recursive: true, owned: false) is Control clickHint)
            {
                Capture(clickHint, captureVisible: true);
                clickHint.Visible = false;
            }
            if (profileButton.FindChild("Title", recursive: true, owned: false) is Control profileName)
                LandscapeSafeArea.SetFontSize(profileName, Math.Max(LandscapeSafeArea.OriginalFontSize(profileName, _fontSizes), LandscapeSafeArea.ReadableFontSize(profileName)), _fontSizes);
        }
    }

    private static void SetRunInfoHome(Control runInfo, Vector2 pos)
    {
        runInfo.GetType().GetField("_initPosition", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(runInfo, pos);
        float w = runInfo.OffsetRight - runInfo.OffsetLeft;
        float h = runInfo.OffsetBottom - runInfo.OffsetTop;
        runInfo.OffsetLeft = pos.X;
        runInfo.OffsetTop = pos.Y;
        runInfo.OffsetRight = pos.X + w;
        runInfo.OffsetBottom = pos.Y + h;
    }

    private void LayoutSettings(NSettingsScreen settings, LandscapeSafeBounds safe)
    {
        bool inRun = settings.GetType().GetField("_isInRun", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(settings) is true;
        LandscapeSettingsMetrics m = LandscapeLayoutMath.ComputeSettings(safe, inRun);
        float centerX = safe.CanvasWidth * 0.5f;

        if (settings.GetNodeOrNull<Control>("SettingsTabManager") is { } tabManager)
        {
            Capture(tabManager);
            tabManager.AnchorLeft = 0.5f;
            tabManager.AnchorRight = 0.5f;
            tabManager.OffsetLeft = m.TabsLeft - centerX;
            tabManager.OffsetRight = m.TabsLeft + m.TabsWidth - centerX;
            tabManager.OffsetTop = m.TabsTop;
            tabManager.OffsetBottom = m.TabsTop + m.TabsHeight;

            foreach (string iconName in new[] { "%LeftTabIcon", "%RightTabIcon" })
            {
                if (settings.GetNodeOrNull<Control>(iconName) is { } icon)
                {
                    Capture(icon, captureVisible: true);
                    icon.Visible = false;
                }
            }

            float tabW = MathF.Floor((m.TabsWidth - 36f) / 4f);
            foreach (string tabName in new[] { "General", "Graphics", "Sound", "Input" })
            {
                if (tabManager.GetNodeOrNull<Control>(tabName) is not { } tab) continue;
                Capture(tab);
                tab.CustomMinimumSize = new Vector2(tabW, m.TabsHeight);
                LandscapeSafeArea.EnsureHitPad(tab, tabW, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
                if (tab.GetNodeOrNull<Control>("Label") is { } tabLabel)
                    LandscapeSafeArea.SetFontSize(tabLabel, SettingsTabFontSize, _fontSizes);
            }
        }

        if (settings.GetNodeOrNull<Control>(SettingsClipperPath) is { } clipper)
        {
            Capture(clipper);
            clipper.OffsetTop = m.RowsTop;
            clipper.OffsetBottom = -m.RowsBottomInset;
            float listTop = clipper.GetGlobalTransformWithCanvas().Origin.Y;

            foreach (Node child in clipper.GetChildren())
            {
                if (child is not NSettingsPanel panel) continue;
                if (panel.GetType().Name == "NInputSettingsPanel")
                {
                    Capture(panel);
                    (float fit, float inputLeft, float inputW) = LandscapeLayoutMath.ComputeInputSettingsLayout(safe, panel.Size.X);
                    panel.AnchorLeft = 0.5f;
                    panel.AnchorRight = 0.5f;
                    panel.OffsetLeft = inputLeft - centerX;
                    panel.OffsetRight = panel.OffsetLeft + inputW;
                    panel.PivotOffset = Vector2.Zero;
                    panel.Scale = new Vector2(fit, fit);
                    GrowSettingsTargets(panel, listTop);
                    continue;
                }

                Capture(panel);
                panel.AnchorLeft = 0.5f;
                panel.AnchorRight = 0.5f;
                panel.OffsetLeft = m.PanelLeft - centerX;
                panel.OffsetRight = panel.OffsetLeft + m.PanelWidth;
                panel.PivotOffset = Vector2.Zero;
                panel.Scale = new Vector2(m.Scale, m.Scale);

                if (panel.GetNodeOrNull<Control>("VBoxContainer") is { } content)
                {
                    Capture(content);
                    content.CustomMinimumSize = new Vector2(m.PanelWidth, 0f);
                }
                GrowSettingsTargets(panel, listTop);
            }
        }

        if (settings.GetNodeOrNull<Control>("ScrollContainer/Mask") is { } mask && mask.HasMethod("OnResized"))
            mask.Call("OnResized");

        if (settings.GetNodeOrNull<Control>("ScrollContainer/Scrollbar") is { } scrollbar)
        {
            Capture(scrollbar);
            scrollbar.AnchorLeft = 0.5f;
            scrollbar.AnchorRight = 0.5f;
            scrollbar.AnchorTop = 0f;
            scrollbar.AnchorBottom = 1f;
            scrollbar.OffsetLeft = m.ScrollbarLeft - centerX;
            scrollbar.OffsetRight = scrollbar.OffsetLeft + 44f;
            scrollbar.OffsetTop = m.RowsTop;
            scrollbar.OffsetBottom = -m.RowsBottomInset;
        }

        UpdateSettingsScrollRoom(settings);
    }

    /// <summary>
    /// Gives each of a panel's touch targets a 44 pt touch area. The list clips touches at its top edge, so an area that would
    /// reach above it grows downward instead.
    /// </summary>
    private void GrowSettingsTargets(Control panel, float listTop)
    {
        var stack = new Stack<Node>();
        stack.Push(panel);
        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            if (PhoneHitArea.IsPadNode(n)) continue;
            if (n is Control control && PortraitAudit.IsTouchTarget(control))
            {
                LandscapeSafeArea.EnsureHitPad(
                    control,
                    LandscapeLayoutMath.MinTarget,
                    LandscapeLayoutMath.MinTarget,
                    _hitTargets,
                    _hitHolders,
                    clampTopToZero: true,
                    topLimit: listTop);
            }
            foreach (Node child in n.GetChildren()) stack.Push(child);
        }
    }

    private static VBoxContainer? SettingsContentOf(NSettingsPanel panel) =>
        panel.GetNodeOrNull<VBoxContainer>("VBoxContainer") ?? (panel.IsNodeReady() ? panel.Content : null);

    private static void UpdateSettingsScrollRoom(NSettingsScreen settings, bool forceRefresh = true)
    {
        if (settings.GetNodeOrNull<Control>(SettingsClipperPath) is not { } clipper) return;
        foreach (Node child in clipper.GetChildren())
        {
            if (child is not NSettingsPanel panel || !panel.IsNodeReady()) continue;
            if (SettingsContentOf(panel) is not { } content) continue;
            float scale = panel.Scale.Y;
            Control? spacer = content.GetNodeOrNull<Control>(SettingsSpacerName);
            if (spacer == null)
            {
                spacer = new Control { Name = SettingsSpacerName, MouseFilter = Control.MouseFilterEnum.Ignore, FocusMode = Control.FocusModeEnum.None };
                content.AddChild(spacer);
            }
            content.MoveChild(spacer, content.GetChildCount() - 1);
            float rows = 0f;
            int count = 0;
            foreach (Node row in content.GetChildren())
            {
                if (row == spacer || row is not Control c || !c.Visible) continue;
                rows += Math.Max(c.Size.Y, c.GetCombinedMinimumSize().Y);
                count++;
            }
            rows += Math.Max(0, count - 1) * content.GetThemeConstant("separation");
            float room = Math.Max(0f, MathF.Ceiling(rows * (scale - 1f)));
            bool showSpacer = room > 0.5f;
            bool changed = spacer.Visible != showSpacer || Math.Abs(spacer.CustomMinimumSize.Y - room) > 0.5f;
            spacer.Visible = showSpacer;
            if (changed) spacer.CustomMinimumSize = new Vector2(0f, room);
            if (forceRefresh || changed || panel.Size.Y < content.GetCombinedMinimumSize().Y - 0.5f)
                panel.Call(NSettingsPanel.MethodName.RefreshSize);
        }
    }

    private static void RefreshSettingsAfterRestore(NSettingsScreen settings)
    {
        if (settings.GetNodeOrNull<Control>(SettingsClipperPath) is not { } clipper) return;
        foreach (Node child in clipper.GetChildren())
        {
            if (child is not NSettingsPanel panel) continue;
            if (SettingsContentOf(panel)?.GetNodeOrNull<Control>(SettingsSpacerName) is { } spacer)
                spacer.Visible = false;
            if (panel.IsNodeReady()) panel.Call(NSettingsPanel.MethodName.RefreshSize);
        }
        if (settings.GetNodeOrNull<Control>("ScrollContainer/Mask") is { } mask && mask.HasMethod("OnResized"))
            mask.Call("OnResized");
    }

    private void LayoutPauseMenu(Control pause, LandscapeSafeBounds safe)
    {
        if (pause.GetNodeOrNull<Control>("%ButtonContainer") is { } buttons)
        {
            int visibleCount = buttons.GetChildren().OfType<Control>().Count(c => c.Visible);
            float scale = LandscapeLayoutMath.ComputePauseScale(safe, visibleCount);
            Capture(buttons);
            buttons.PivotOffset = buttons.Size * 0.5f;
            buttons.Scale = new Vector2(scale, scale);

            // Keep the scaled button stack between the header and the Home indicator.
            Rect2 rect = buttons.GetGlobalRect();
            float topLimit = LandscapeLayoutMath.TopBarHeight + 132f;
            float bottomLimit = safe.Bottom - 20f;
            float dy = 0f;
            if (rect.End.Y > bottomLimit) dy = bottomLimit - rect.End.Y;
            else if (rect.Position.Y < topLimit) dy = topLimit - rect.Position.Y;
            if (MathF.Abs(dy) > 1f) buttons.GlobalPosition += new Vector2(0f, dy);

            foreach (Control btn in buttons.GetChildren().OfType<Control>())
                if (btn.Visible)
                    LandscapeSafeArea.EnsureHitPad(btn, 0f, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
        }

        if (pause.GetNodeOrNull<Control>("%PausedText") is { } pausedText)
        {
            Capture(pausedText);
            if (pause.GetNodeOrNull<Control>("%ButtonContainer") is { } btns)
            {
                Rect2 btnRect = btns.GetGlobalRect();
                Rect2 titleRect = pausedText.GetGlobalRect();
                float desiredBottom = btnRect.Position.Y - 28f;
                if (titleRect.End.Y > desiredBottom)
                    pausedText.GlobalPosition -= new Vector2(0f, titleRect.End.Y - desiredBottom);
            }
        }
        if (pause.GetNodeOrNull<Control>("%PausedText/Label") is { } pausedLabel)
        {
            Capture(pausedLabel);
            pausedLabel.PivotOffset = pausedLabel.Size * 0.5f;
            pausedLabel.Scale = new Vector2(1.22f, 1.22f);
        }
    }

    private void LayoutCharacterSelect(Control screen, LandscapeSafeBounds safe)
    {
        Control? charButtons = screen.GetNodeOrNull<Control>("CharSelectButtons");
        Control? row = charButtons?.GetNodeOrNull<Control>("ButtonContainer");
        Control? asc = screen.GetNodeOrNull<Control>("%AscensionPanel");
        Control? info = screen.GetNodeOrNull<Control>("InfoPanel");

        bool ascVisible = asc != null && asc.IsVisibleInTree();
        float rawCharW = row != null ? (row.GetCombinedMinimumSize().X > 1f ? row.GetCombinedMinimumSize().X : row.Size.X) : 0f;
        float rawCharH = row != null && row.Size.Y > 1f ? row.Size.Y : 154f;
        float rawAscH = asc != null && asc.Size.Y > 1f ? asc.Size.Y : 118f;
        float rawInfoH = info != null ? Math.Max(info.Size.Y, 400f) : 400f;

        LandscapeCharSelectMetrics m = LandscapeLayoutMath.ComputeCharacterSelectLayout(
            safe, rawCharW, rawCharH, rawAscH, rawInfoH, ascVisible);

        float actualCharTopY = m.CharRowTopY;
        if (charButtons != null)
        {
            PortraitControlSnapshot snap = Capture(charButtons);
            charButtons.OffsetTop = snap.InitialOffsetTop;
            charButtons.OffsetBottom = snap.InitialOffsetBottom;
            charButtons.PivotOffset = new Vector2(charButtons.Size.X * 0.5f, charButtons.Size.Y);
            charButtons.Scale = new Vector2(m.CharButtonsScale, m.CharButtonsScale);

            if (row != null)
            {
                Rect2 rowRect = row.GetGlobalRect();
                if (rowRect.HasArea())
                {
                    float dy = m.CharRowBottomY - rowRect.End.Y;
                    charButtons.OffsetTop = snap.InitialOffsetTop + dy;
                    charButtons.OffsetBottom = snap.InitialOffsetBottom + dy;
                    actualCharTopY = rowRect.Position.Y + dy;
                }
                foreach (Control btn in row.GetChildren().OfType<Control>())
                    LandscapeSafeArea.EnsureHitPad(btn, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            }
        }

        float actualAscTopY = m.AscensionTopY;
        if (asc != null)
        {
            PortraitControlSnapshot snap = Capture(asc);
            asc.OffsetTop = snap.InitialOffsetTop;
            asc.OffsetBottom = snap.InitialOffsetBottom;
            Rect2 ascRect = AscensionBounds(asc);
            if (ascRect.HasArea())
            {
                float targetBottom = actualCharTopY - 16f;
                float dy = targetBottom - ascRect.End.Y;
                asc.OffsetTop = snap.InitialOffsetTop + dy;
                asc.OffsetBottom = snap.InitialOffsetBottom + dy;
                actualAscTopY = ascRect.Position.Y + dy;
            }
            PrepareAscensionPanel(asc);
        }

        if (info != null)
        {
            Capture(info);
            float infoLimitBottom = ascVisible ? actualAscTopY - 20f : actualCharTopY - 24f;
            float infoScale = Math.Clamp(Math.Max(220f, infoLimitBottom - m.InfoPanelY) / rawInfoH, 0.85f, m.InfoPanelScale);
            ApplyCharInfoPanel(screen, info, m.InfoPanelX, m.InfoPanelY, infoScale);
            LandscapeSafeArea.EnsureReadableText(info, _fontSizes, _richFontSizes, _fontLimits);
        }

        LayoutCharacterSelectCornerButtons(screen, safe, m.CornerButtonBottomY);

        foreach (string name in new[] { "ActLabel", "ActDropdown", "RemotePlayerContainer", "BlitzInfoButton" })
        {
            if (screen.GetNodeOrNull<Control>(name) is not { } top || !top.IsVisibleInTree()) continue;
            Rect2 rect = top.GetGlobalRect();
            float dx = 0f;
            if (rect.Position.X < safe.Left + 16f) dx = (safe.Left + 16f) - rect.Position.X;
            else if (rect.End.X > safe.Right - 16f) dx = (safe.Right - 16f) - rect.End.X;
            if (MathF.Abs(dx) > 1f)
            {
                Capture(top);
                top.GlobalPosition += new Vector2(dx, 0f);
            }
        }
    }

    private void LayoutCharacterSelectCornerButtons(Control screen, LandscapeSafeBounds safe, float targetBottomY)
    {
        foreach (string path in new[] { "ConfirmButton", "BackButton", "UnreadyButton" })
        {
            if (screen.GetNodeOrNull<Control>(path) is not { } btn || !btn.IsVisibleInTree()) continue;
            // Disabled corner buttons (such as multiplayer UnreadyButton in singleplayer) stay hidden off-screen
            // at _hidePos while remaining Visible=true; never pull them onto the canvas or add hit pads to them.
            if (!IsButtonEnabled(btn))
            {
                if (_hitTargets.Remove(btn.GetInstanceId()))
                    PhoneHitArea.Remove(btn);
                continue;
            }
            LandscapeSafeArea.EnsureHitPad(btn, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
            if ((GetField(btn, "_moveTween") ?? GetField(btn, "_animTween")) is Tween anim && anim.IsValid() && anim.IsRunning()) continue;

            Rect2 rect = btn.GetGlobalRect();
            if (!rect.HasArea()) continue;
            float dx = 0f;
            if (rect.Position.X < safe.Left + 16f) dx = (safe.Left + 16f) - rect.Position.X;
            else if (rect.End.X > safe.Right - 16f) dx = (safe.Right - 16f) - rect.End.X;
            float dy = targetBottomY - rect.End.Y;
            if (MathF.Abs(dx) > 1f || MathF.Abs(dy) > 1f)
            {
                Capture(btn);
                btn.GlobalPosition += new Vector2(dx, dy);
            }
        }
    }

    private void KeepCharacterSelect(Control screen, LandscapeSafeBounds safe)
    {
        Control? asc = screen.GetNodeOrNull<Control>("%AscensionPanel");
        Control? charButtons = screen.GetNodeOrNull<Control>("CharSelectButtons");
        Control? row = charButtons?.GetNodeOrNull<Control>("ButtonContainer");
        bool ascVisible = asc != null && asc.IsVisibleInTree();
        float rawCharW = row != null ? (row.GetCombinedMinimumSize().X > 1f ? row.GetCombinedMinimumSize().X : row.Size.X) : 0f;
        float rawCharH = row != null && row.Size.Y > 1f ? row.Size.Y : 154f;
        float rawAscH = asc != null && asc.Size.Y > 1f ? asc.Size.Y : 118f;
        Control? info = screen.GetNodeOrNull<Control>("InfoPanel");
        float rawInfoH = info != null ? Math.Max(info.Size.Y, 400f) : 400f;

        LandscapeCharSelectMetrics m = LandscapeLayoutMath.ComputeCharacterSelectLayout(
            safe, rawCharW, rawCharH, rawAscH, rawInfoH, ascVisible);

        if (charButtons != null && row != null)
        {
            PortraitControlSnapshot charSnap = Capture(charButtons);
            bool scaleChanged = MathF.Abs(charButtons.Scale.X - m.CharButtonsScale) > 0.01f;
            if (scaleChanged)
            {
                charButtons.OffsetTop = charSnap.InitialOffsetTop;
                charButtons.OffsetBottom = charSnap.InitialOffsetBottom;
                charButtons.PivotOffset = new Vector2(charButtons.Size.X * 0.5f, charButtons.Size.Y);
                charButtons.Scale = new Vector2(m.CharButtonsScale, m.CharButtonsScale);
            }
            Rect2 rowRect = row.GetGlobalRect();
            if (rowRect.HasArea())
            {
                float dy = m.CharRowBottomY - rowRect.End.Y;
                if (scaleChanged || MathF.Abs(dy) > 2f)
                {
                    charButtons.OffsetTop += dy;
                    charButtons.OffsetBottom += dy;
                }
            }
        }

        if (asc != null && _snapshots.ContainsKey(asc.GetInstanceId()))
            PrepareAscensionPanel(asc);

        if (ascVisible && asc != null && row != null && _snapshots.ContainsKey(asc.GetInstanceId()))
        {
            Rect2 rowRect = row.GetGlobalRect();
            Rect2 ascRect = AscensionBounds(asc);
            if (rowRect.HasArea() && ascRect.HasArea())
            {
                float targetBottom = rowRect.Position.Y - 16f;
                float dy = targetBottom - ascRect.End.Y;
                if (MathF.Abs(dy) > 2f)
                {
                    asc.OffsetTop += dy;
                    asc.OffsetBottom += dy;
                }
            }
        }

        if (info != null && _snapshots.ContainsKey(info.GetInstanceId()))
        {
            if (GetField(screen, "_infoPanelTween") is not Tween tw || !tw.IsValid() || !tw.IsRunning())
            {
                float targetScale = m.InfoPanelScale;
                if (ascVisible && asc != null && AscensionBounds(asc) is { } ascRect && ascRect.HasArea())
                    targetScale = Math.Clamp(Math.Max(220f, (ascRect.Position.Y - 20f) - m.InfoPanelY) / rawInfoH, 0.85f, m.InfoPanelScale);
                if (MathF.Abs(info.Scale.X - targetScale) > 0.01f ||
                    MathF.Abs(info.GlobalPosition.X - m.InfoPanelX) > 4f ||
                    MathF.Abs(info.GlobalPosition.Y - m.InfoPanelY) > 4f)
                {
                    ApplyCharInfoPanel(screen, info, m.InfoPanelX, m.InfoPanelY, targetScale);
                    LandscapeSafeArea.EnsureReadableText(info, _fontSizes, _richFontSizes, _fontLimits);
                }
            }
        }

        LayoutCharacterSelectCornerButtons(screen, safe, m.CornerButtonBottomY);
    }

    /// <summary>
    /// The Ascension panel shows only once a character with Ascension unlocked is picked, often after the screen's first
    /// layout, so its arrows' touch areas and its text size are set the first time it is seen.
    /// </summary>
    private void PrepareAscensionPanel(Control asc)
    {
        if (!asc.IsVisibleInTree() || !_preparedAscensionPanels.Add(asc.GetInstanceId())) return;
        foreach (Node child in asc.FindChildren("*", "", recursive: true, owned: false))
            if (child is Control c && PortraitAudit.IsTouchTarget(c))
                LandscapeSafeArea.EnsureHitPad(c, LandscapeLayoutMath.MinTarget, LandscapeLayoutMath.MinTarget, _hitTargets, _hitHolders);
        LandscapeSafeArea.EnsureReadableText(asc, _fontSizes, _richFontSizes, _fontLimits);
    }

    private static Rect2 AscensionBounds(Control asc)
    {
        Rect2 rect = asc.GetGlobalRect();
        if (asc.GetNodeOrNull<Control>("Background") is { } bg && bg.GetGlobalRect() is { } bgRect && bgRect.HasArea())
            rect = rect.HasArea() ? rect.Merge(bgRect) : bgRect;
        return rect;
    }

    private static void ApplyCharInfoPanel(Control screen, Control info, float targetX, float targetY, float scale)
    {
        StopInfoSlide(screen);
        info.PivotOffset = Vector2.Zero;
        info.Scale = new Vector2(scale, scale);
        info.GlobalPosition = new Vector2(targetX, targetY);
        SetField(screen, "_infoPanelPosFinalVal", info.Position);
    }

    private static bool IsButtonEnabled(Control button)
    {
        PropertyInfo? prop = button.GetType().GetProperty("IsEnabled", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return prop == null || prop.GetValue(button) is true;
    }

    private static void StopInfoSlide(Control screen)
    {
        if (GetField(screen, "_infoPanelTween") is Tween tween && tween.IsValid()) tween.Kill();
        SetField(screen, "_infoPanelTween", null);
    }

    private void LayoutModeSubmenu(Control screen, LandscapeSafeBounds safe)
    {
        if (screen.GetNodeOrNull<Control>("ButtonContainer") is not { } row || !row.IsVisibleInTree()) return;
        Vector2 contentMin = row.GetCombinedMinimumSize();
        if (contentMin.X <= 1f || contentMin.Y <= 1f)
        {
            int visible = row.GetChildren().OfType<Control>().Count(c => c.Visible);
            if (visible == 0) return;
            contentMin = new Vector2(visible * 362f, 705f);
        }

        LandscapeModeSubmenuMetrics m = LandscapeLayoutMath.ComputeModeSubmenuLayout(safe, contentMin.X, contentMin.Y);
        PortraitControlSnapshot snap = Capture(row);
        row.PivotOffset = row.Size * 0.5f;
        row.Scale = new Vector2(m.Scale, m.Scale);
        row.OffsetLeft = snap.InitialOffsetLeft + m.OffsetDeltaX;
        row.OffsetRight = snap.InitialOffsetRight + m.OffsetDeltaX;
        row.OffsetTop = snap.InitialOffsetTop + m.OffsetDeltaY;
        row.OffsetBottom = snap.InitialOffsetBottom + m.OffsetDeltaY;

        // Only the largest size is raised to 11 pt: the game fits each description to its fixed box between its smallest and
        // largest size, so a longer one still shrinks to fit instead of running out of the card. The row's scale is used
        // rather than the drawn one, which a card's hover animation changes.
        int readable = (int)MathF.Ceiling(LandscapeLayoutMath.MinReadableFontUnits / m.Scale);
        foreach (Node node in row.FindChildren("Description", "RichTextLabel", recursive: true, owned: false))
        {
            var description = (Control)node;
            if (description.Get("MinFontSize").VariantType != Variant.Type.Int ||
                description.Get("MaxFontSize").VariantType != Variant.Type.Int ||
                description.Get("MaxFontSize").AsInt32() >= readable)
                continue;
            _fontLimits.TryAdd(
                description.GetInstanceId(),
                (description.Get("MinFontSize").AsInt32(), description.Get("MaxFontSize").AsInt32()));
            description.Set("MaxFontSize", readable);
            LandscapeSafeArea.SetRichFontSize(description, readable, _richFontSizes);
            if (description.HasMethod("RefreshSize")) description.Call("RefreshSize");
        }
    }

    private static object? GetField(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);

    private static void SetField(object target, string name, object? value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(target, value);

    private static Control? GetLive(ulong id) =>
        GodotObject.InstanceFromId(id) is Control c && GodotObject.IsInstanceValid(c) && c.IsInsideTree() ? c : null;

    private static Control? GetVisible(ulong id) =>
        GetLive(id) is { } c && c.IsVisibleInTree() ? c : null;

    private PortraitControlSnapshot Capture(Control control, bool captureVisible = false)
    {
        ulong id = control.GetInstanceId();
        if (_snapshots.TryGetValue(id, out PortraitControlSnapshot? existing))
        {
            if (captureVisible && !existing.CaptureVisible) existing.RecordInitialVisibility(control.Visible);
            return existing;
        }
        var created = new PortraitControlSnapshot(control, captureVisible);
        _snapshots[id] = created;
        return created;
    }
}
