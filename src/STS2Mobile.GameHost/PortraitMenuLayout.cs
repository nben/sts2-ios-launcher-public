using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace STS2Mobile.GameHost;

internal sealed partial class PortraitMenuLayout
{
    private const string Ns = "MegaCrit.Sts2.Core.Nodes.Screens.";
    public const string SingleplayerTypeName = Ns + "MainMenu.NSingleplayerSubmenu";
    public const string MultiplayerHostTypeName = Ns + "MainMenu.NMultiplayerHostSubmenu";
    public const string CharacterSelectTypeName = Ns + "CharacterSelect.NCharacterSelectScreen";
    // Blitz picks a character on the same layout as character select (art, info panel, character buttons).
    public const string BlitzTypeName = Ns + "Blitz.NBlitzScreen";
    public const string DreadTypeName = Ns + "Dread.NDreadScreen";

    public static readonly HashSet<string> WatchedTypeNames = new(StringComparer.Ordinal)
    {
        CharacterSelectTypeName, BlitzTypeName,
    };

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly HashSet<ulong> _characterSelect = new();

    public void ApplyNode(Control screen, string typeName, float capHeight, Vector2 canvas)
    {
        switch (typeName)
        {
            case CharacterSelectTypeName:
            case BlitzTypeName:
                _characterSelect.Add(screen.GetInstanceId());
                LayoutCharacterSelect(screen, capHeight, canvas);
                break;
        }
    }

    public void OnProcessFrame(Window root)
    {
        Vector2 canvas = root.GetVisibleRect().Size;
        foreach (ulong id in _characterSelect)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree())
                KeepCharacterSelect(screen, canvas);
    }

    private void LayoutCharacterSelect(Control screen, float capHeight, Vector2 canvas)
    {
        // The art is 2560 x 1200 around the screen centre with the figure right of centre; it moves up over the top half and
        // left so the figure stands in the middle of the narrow screen.
        float artCentreY = capHeight + 640f;
        float shiftY = artCentreY - canvas.Y / 2f;
        foreach (string name in new[] { "StaticBg", "AnimatedBg" })
            PortraitSubmenuLayout.ShiftCharacterArt(screen.GetNodeOrNull<Control>(name), shiftY);

        float charTopY = LayoutCharacterButtons(screen, canvas);
        float infoBottomFromEdge = ComputeInfoBottomFromEdge(screen, canvas, charTopY);

        // The info panel (526 x 434) sits under the art, above the ascension panel and the character buttons.
        if (screen.GetNodeOrNull<Control>("InfoPanel") is { } info)
        {
            Capture(info);
            PlaceInfoPanel(screen, info, infoBottomFromEdge);
            info.PivotOffset = new Vector2(info.Size.X * 0.5f, info.Size.Y);
            info.Scale = Vector2.One * 1.4f;
            // The relic title shrinks to fit the height of this margin container.
            if (info.GetNodeOrNull<Control>("VBoxContainer/Relic/Name") is { } name)
            {
                Capture(name);
                name.OffsetBottom = 68f;
            }
        }

        foreach (string name in new[] { "ActLabel", "ActDropdown", "RemotePlayerContainer" })
        {
            if (screen.GetNodeOrNull<Control>(name) is not { } top) continue;
            PortraitControlSnapshot snap = Capture(top);
            top.OffsetTop = snap.InitialOffsetTop + capHeight;
            top.OffsetBottom = snap.InitialOffsetBottom + capHeight;
        }
        if (screen.GetType().FullName == BlitzTypeName)
            LayoutBlitz(screen, new Rect2(0f, capHeight, canvas.X, canvas.Y - capHeight), c => Capture(c));
    }

    internal const float ArtShiftX = -240f;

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

        PortraitSubmenuLayout.GrowCharacterTargets(screen);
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
        _characterSelect.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
    }

    private PortraitControlSnapshot Capture(Control control)
    {
        if (!_snapshots.TryGetValue(control.GetInstanceId(), out PortraitControlSnapshot? snap))
            _snapshots[control.GetInstanceId()] = snap = new PortraitControlSnapshot(control, captureVisible: false);
        return snap;
    }
}
