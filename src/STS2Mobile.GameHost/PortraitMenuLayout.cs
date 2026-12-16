using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace STS2Mobile.GameHost;

/// <summary>
/// Portrait reflows for the main menu side screens that are used on every run: the multiplayer host mode cards wrap into
/// rows of two, and character select stacks the character art over the info panel at full size. Every edit is captured first so
/// turning Portrait Mode off restores the desktop layout live.
/// </summary>
internal sealed class PortraitMenuLayout
{
    private const string Ns = "MegaCrit.Sts2.Core.Nodes.Screens.";
    public const string SingleplayerTypeName = Ns + "MainMenu.NSingleplayerSubmenu";
    public const string MultiplayerHostTypeName = Ns + "MainMenu.NMultiplayerHostSubmenu";
    public const string CharacterSelectTypeName = Ns + "CharacterSelect.NCharacterSelectScreen";
    // Blitz picks a character on the same layout as character select (art, info panel, character buttons).
    public const string BlitzTypeName = Ns + "Blitz.NBlitzScreen";

    public static readonly HashSet<string> WatchedTypeNames = new(StringComparer.Ordinal)
    {
        MultiplayerHostTypeName, CharacterSelectTypeName, BlitzTypeName,
    };

    private const string ModeFlowName = "PortraitModeFlow";
    private const float ModeCardWidth = 362f;
    private const float ModeCardHeight = 705f;
    private const float ModeGap = 24f;
    // BackButton sits at offset_top = -354 from the bottom edge; keep the mode cards above it.
    private const float BackButtonBand = 368f;
    private const float ReadableFontUnits = 11f * PortraitBands.UnitsPerPoint;

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly HashSet<ulong> _multiplayerHost = new();
    private readonly HashSet<ulong> _characterSelect = new();
    private readonly Dictionary<ulong, int> _descriptionMaxFonts = new();

    public void ApplyNode(Control screen, string typeName, float capHeight, Vector2 canvas)
    {
        switch (typeName)
        {
            case MultiplayerHostTypeName:
                _multiplayerHost.Add(screen.GetInstanceId());
                LayoutMultiplayerHost(screen, capHeight, canvas);
                break;
            case CharacterSelectTypeName:
            case BlitzTypeName:
                _characterSelect.Add(screen.GetInstanceId());
                LayoutCharacterSelect(screen, capHeight, canvas);
                break;
        }
    }

    public void OnProcessFrame(Window root, float capHeight)
    {
        Vector2 canvas = root.GetVisibleRect().Size;
        foreach (ulong id in _multiplayerHost)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree())
                FitModeFlow(screen, capHeight, canvas);
        foreach (ulong id in _characterSelect)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree())
                KeepCharacterSelect(screen, canvas);
    }

    private void LayoutMultiplayerHost(Control screen, float capHeight, Vector2 canvas)
    {
        if (screen.GetNodeOrNull<BoxContainer>("ButtonContainer") is not { } row) return;
        var flow = screen.GetNodeOrNull<HFlowContainer>(ModeFlowName);
        if (flow == null)
        {
            flow = new HFlowContainer { Name = ModeFlowName, MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = FlowContainer.AlignmentMode.Center };
            flow.AddThemeConstantOverride("h_separation", (int)ModeGap);
            flow.AddThemeConstantOverride("v_separation", (int)ModeGap);
            screen.AddChild(flow);
            screen.MoveChild(flow, row.GetIndex() + 1);
        }
        foreach (Node child in row.GetChildren().ToList())
        {
            child.SetMeta("portrait_row_index", child.GetIndex());
            child.Reparent(flow, keepGlobalTransform: false);
        }
        flow.Visible = true;
        FitModeFlow(screen, capHeight, canvas);
    }

    private void FitModeFlow(Control screen, float capHeight, Vector2 canvas)
    {
        if (screen.GetNodeOrNull<HFlowContainer>(ModeFlowName) is not { Visible: true } flow) return;
        int visible = flow.GetChildren().OfType<Control>().Count(c => c.Visible);
        int rows = Math.Max(1, (visible + 1) / 2);
        float width = 2f * ModeCardWidth + ModeGap;
        float height = rows * ModeCardHeight + (rows - 1) * ModeGap;
        float band = canvas.Y - capHeight - BackButtonBand - 40f;
        float maxScale = Math.Min((canvas.X - 64f) / width, band / height);
        float scale = Math.Min(1.32f, maxScale);
        flow.AnchorLeft = flow.AnchorRight = 0.5f;
        flow.AnchorTop = flow.AnchorBottom = 0f;
        flow.OffsetLeft = -width / 2f;
        flow.OffsetRight = width / 2f;
        float top = capHeight + 20f + (band - height * scale) / 2f;
        flow.OffsetTop = top;
        flow.OffsetBottom = top + height;
        flow.PivotOffset = new Vector2(width / 2f, 0f);
        flow.Scale = new Vector2(scale, scale);

        // Only the largest size is raised to 11 pt: the game fits each description to its fixed box between its smallest and
        // largest size, so a longer one still shrinks to fit instead of running out of the card. The flow's scale is used
        // rather than the drawn one, which a card's hover animation changes.
        int readable = (int)MathF.Ceiling(ReadableFontUnits / scale);
        foreach (Node node in flow.FindChildren("Description", "RichTextLabel", recursive: true, owned: false))
        {
            var description = (Control)node;
            if (description.Get("MaxFontSize").VariantType != Variant.Type.Int) continue;
            ulong id = description.GetInstanceId();
            int gameMax = _descriptionMaxFonts.TryGetValue(id, out int kept) ? kept : description.Get("MaxFontSize").AsInt32();
            int max = Math.Max(gameMax, readable);
            if (description.Get("MaxFontSize").AsInt32() == max) continue;
            _descriptionMaxFonts.TryAdd(id, gameMax);
            description.Set("MaxFontSize", max);
            if (description.IsInsideTree()) description.Call("AdjustFontSize");
        }
    }

    private static void RestoreMultiplayerHost(Control screen)
    {
        if (screen.GetNodeOrNull<BoxContainer>("ButtonContainer") is not { } row) return;
        if (screen.GetNodeOrNull<HFlowContainer>(ModeFlowName) is not { } flow) return;
        foreach (Node child in flow.GetChildren().OrderBy(c => (int)c.GetMeta("portrait_row_index", 0)).ToList())
        {
            child.Reparent(row, keepGlobalTransform: false);
            row.MoveChild(child, Math.Min((int)child.GetMeta("portrait_row_index", 0), row.GetChildCount() - 1));
        }
        flow.Visible = false;
    }

    private void LayoutCharacterSelect(Control screen, float capHeight, Vector2 canvas)
    {
        // The art is 2560 x 1200 around the screen centre with the figure right of centre; it moves up over the top half and
        // left so the figure stands in the middle of the narrow screen.
        float artCentreY = capHeight + 640f;
        float shiftY = artCentreY - canvas.Y / 2f;
        foreach (string name in new[] { "StaticBg", "AnimatedBg" })
        {
            if (screen.GetNodeOrNull<Control>(name) is not { } art) continue;
            PortraitControlSnapshot snap = Capture(art);
            art.OffsetLeft = snap.InitialOffsetLeft + ArtShiftX;
            art.OffsetRight = snap.InitialOffsetRight + ArtShiftX;
            art.OffsetTop = snap.InitialOffsetTop + shiftY;
            art.OffsetBottom = snap.InitialOffsetBottom + shiftY;
        }

        float charTopY = LayoutCharacterButtons(screen, canvas);
        float infoBottomFromEdge = ComputeInfoBottomFromEdge(screen, canvas, charTopY);

        // The info panel (526 x 434) sits under the art, above the ascension panel and the character buttons.
        if (screen.GetNodeOrNull<Control>("InfoPanel") is { } info)
        {
            Capture(info);
            PlaceInfoPanel(screen, info, infoBottomFromEdge);
        }

        // Blitz's title, its "under construction" tag and its info button sit along the top edge, under the notch.
        foreach (string name in new[] { "ActLabel", "ActDropdown", "RemotePlayerContainer", "BlitzPlaceholder", "UnderConstruction", "BlitzInfoButton" })
        {
            if (screen.GetNodeOrNull<Control>(name) is not { } top) continue;
            PortraitControlSnapshot snap = Capture(top);
            top.OffsetTop = snap.InitialOffsetTop + capHeight;
            top.OffsetBottom = snap.InitialOffsetBottom + capHeight;
        }
    }

    private const float ArtShiftX = -240f;

    private float LayoutCharacterButtons(Control screen, Vector2 canvas)
    {
        float safeBottom = PortraitBetweenLayout.SafeCanvasBottom(screen, canvas.Y);
        float charBottomY = Math.Min(canvas.Y - 64f, safeBottom - 16f);
        float charTopY = charBottomY - 154f;

        if (screen.GetNodeOrNull<Control>("CharSelectButtons") is { } charButtons &&
            charButtons.GetNodeOrNull<Control>("ButtonContainer") is { } row)
        {
            float rawCharW = row.GetCombinedMinimumSize().X > 1f ? row.GetCombinedMinimumSize().X : row.Size.X;
            float charScale = rawCharW > 1f ? Math.Clamp((canvas.X - 64f) / rawCharW, 1.0f, 1.42f) : 1.38f;
            PortraitControlSnapshot snap = Capture(charButtons);
            bool scaleChanged = MathF.Abs(charButtons.Scale.X - charScale) > 0.01f;
            if (scaleChanged)
            {
                charButtons.OffsetTop = snap.InitialOffsetTop;
                charButtons.OffsetBottom = snap.InitialOffsetBottom;
                charButtons.PivotOffset = new Vector2(charButtons.Size.X * 0.5f, charButtons.Size.Y);
                charButtons.Scale = new Vector2(charScale, charScale);
            }
            Rect2 rowRect = row.GetGlobalRect();
            if (rowRect.HasArea())
            {
                float dy = charBottomY - rowRect.End.Y;
                if (scaleChanged || MathF.Abs(dy) > 2f)
                {
                    charButtons.OffsetTop += dy;
                    charButtons.OffsetBottom += dy;
                }
                charTopY = rowRect.Position.Y + dy;
            }
            else
            {
                charTopY = charBottomY - (row.Size.Y > 1f ? row.Size.Y : 154f) * charScale;
            }
        }

        if (screen.GetNodeOrNull<Control>("%AscensionPanel") is { } asc)
        {
            Capture(asc);
            Rect2 ascRect = asc.GetGlobalRect();
            if (asc.GetNodeOrNull<Control>("Background") is { } bg && bg.GetGlobalRect() is { } bgRect && bgRect.HasArea())
                ascRect = ascRect.HasArea() ? ascRect.Merge(bgRect) : bgRect;
            if (ascRect.HasArea())
            {
                float targetBottom = charTopY - 16f;
                float dy = targetBottom - ascRect.End.Y;
                if (MathF.Abs(dy) > 2f)
                {
                    asc.OffsetTop += dy;
                    asc.OffsetBottom += dy;
                }
            }
        }

        float cornerBottomLimit = charTopY - 16f;
        foreach (string path in new[] { "BackButton", "ConfirmButton" })
        {
            if (screen.GetNodeOrNull<Control>(path) is not { } btn || !btn.IsVisibleInTree()) continue;
            if (btn.GetType().GetProperty("IsEnabled", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(btn) is false)
                continue;
            if ((GetField(btn, "_moveTween") ?? GetField(btn, "_animTween")) is Tween tw && tw.IsValid() && tw.IsRunning()) continue;
            Rect2 rect = btn.GetGlobalRect();
            if (rect.HasArea() && rect.End.Y > cornerBottomLimit + 1f)
            {
                Capture(btn);
                btn.GlobalPosition -= new Vector2(0f, rect.End.Y - cornerBottomLimit);
            }
        }

        return charTopY;
    }

    private static float ComputeInfoBottomFromEdge(Control screen, Vector2 canvas, float charTopY)
    {
        float limitBottom = charTopY - 134f;
        if (screen.GetNodeOrNull<Control>("%AscensionPanel") is { } asc && asc.IsVisibleInTree())
        {
            Rect2 ascRect = asc.GetGlobalRect();
            if (asc.GetNodeOrNull<Control>("Background") is { } bg && bg.GetGlobalRect() is { } bgRect && bgRect.HasArea())
                ascRect = ascRect.HasArea() ? ascRect.Merge(bgRect) : bgRect;
            if (ascRect.HasArea()) limitBottom = Math.Min(limitBottom, ascRect.Position.Y - 20f);
        }
        return Math.Max(InfoBottomFromEdge, canvas.Y - limitBottom);
    }

    private static void PlaceInfoPanel(Control screen, Control info, float bottomFromEdge)
    {
        // Picking a character slides the panel in; while a slide exists the screen snaps the panel back to its last resting
        // spot first, so a slide under way when the layout runs would carry it back to the desktop spot. Stop and forget it: with
        // no slide the next pick starts from where the panel is.
        StopInfoSlide(screen);
        info.AnchorLeft = info.AnchorRight = 0.5f;
        info.AnchorTop = info.AnchorBottom = 1f;
        info.OffsetLeft = -263f;
        info.OffsetRight = 263f;
        info.OffsetBottom = -bottomFromEdge;
        info.OffsetTop = -bottomFromEdge - 434f;
    }

    private static void StopInfoSlide(Control screen)
    {
        if (GetField(screen, "_infoPanelTween") is Tween tween && tween.IsValid()) tween.Kill();
        SetField(screen, "_infoPanelTween", null);
    }

    /// <summary>Keeps character select buttons, ascension panel, corner buttons, and info panel aligned in portrait.</summary>
    private void KeepCharacterSelect(Control screen, Vector2 canvas)
    {
        float charTopY = LayoutCharacterButtons(screen, canvas);
        float bottomFromEdge = ComputeInfoBottomFromEdge(screen, canvas, charTopY);
        if (screen.GetNodeOrNull<Control>("InfoPanel") is not { } info || !_snapshots.ContainsKey(info.GetInstanceId())) return;
        if (GetField(screen, "_infoPanelTween") is Tween tween && tween.IsValid() && tween.IsRunning()) return;
        if (Math.Abs(info.OffsetLeft + 263f) < 0.5f && Math.Abs(info.OffsetBottom + bottomFromEdge) < 0.5f) return;
        PlaceInfoPanel(screen, info, bottomFromEdge);
    }

    private static object? GetField(object target, string name) =>
        target.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(target);

    private static void SetField(object target, string name, object? value) =>
        target.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(target, value);

    private const float InfoBottomFromEdge = 380f;

    public void RestoreLandscape()
    {
        foreach (ulong id in _multiplayerHost)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen))
                RestoreMultiplayerHost(screen);
        foreach ((ulong id, int max) in _descriptionMaxFonts)
        {
            if (GodotObject.InstanceFromId(id) is not Control description || !GodotObject.IsInstanceValid(description)) continue;
            description.Set("MaxFontSize", max);
            if (description.IsInsideTree()) description.Call("AdjustFontSize");
        }
        _descriptionMaxFonts.Clear();
        foreach (ulong id in _characterSelect)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen))
                StopInfoSlide(screen);
        foreach ((ulong id, PortraitControlSnapshot snapshot) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snapshot.Restore(control);
    }

    public void PruneDead()
    {
        foreach (ulong id in _snapshots.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _snapshots.Remove(id);
        _multiplayerHost.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _characterSelect.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _descriptionMaxFonts.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _descriptionMaxFonts.Remove(id);
    }

    private PortraitControlSnapshot Capture(Control control)
    {
        if (!_snapshots.TryGetValue(control.GetInstanceId(), out PortraitControlSnapshot? snap))
            _snapshots[control.GetInstanceId()] = snap = new PortraitControlSnapshot(control, captureVisible: false);
        return snap;
    }
}
