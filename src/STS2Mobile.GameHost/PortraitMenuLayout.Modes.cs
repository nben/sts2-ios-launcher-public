using System;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal sealed partial class PortraitMenuLayout
{
    internal static Rect2 ModeArea(Control screen, Rect2 area)
    {
        if (!SafeAreaCanvas.IsPortrait || screen.GetWindow() is not { } window) return area;
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = window.GetFinalTransform().AffineInverse() * display;
        Rect2 clipped = area.Intersection(screen.GetGlobalTransformWithCanvas().AffineInverse() * safe);
        return clipped.HasArea() ? clipped : area;
    }

    private static float LayoutModeHeader(Control screen, string helpName, Rect2 area, bool stampOnRight, Action<Control> capture)
    {
        float target = PortraitBands.MinTarget / screen.Scale.X;
        float helpX = area.End.X - 16f - target;
        float helpY = area.Position.Y + 72f;
        if (screen.GetNodeOrNull<Control>(helpName) is { } help)
        {
            capture(help);
            help.PivotOffset = Vector2.Zero;
            help.Scale = Vector2.One * (target / help.Size.X);
            help.Position = new Vector2(helpX, helpY);
        }
        if (screen.GetNodeOrNull<Control>("UnderConstruction") is { } stamp)
        {
            capture(stamp);
            stamp.Position = new Vector2(stampOnRight ? helpX - 340f : area.Position.X + 24f, area.Position.Y + 82f);
        }
        return helpY + target;
    }

    internal static void LayoutBlitz(Control screen, Rect2 area, Action<Control> capture)
    {
        bool portrait = SafeAreaCanvas.IsPortrait;
        area = ModeArea(screen, area);
        float helpBottom = LayoutModeHeader(screen, "BlitzInfoButton", area, !portrait, capture);
        if (screen.GetNodeOrNull<Control>("BlitzPlaceholder") is not { } title) return;
        capture(title);
        title.PivotOffset = title.Size * 0.5f;
        if (!portrait)
        {
            if (area.Size.X < 1950f && screen.GetNodeOrNull<Control>("InfoPanel") is { } info)
            {
                float left = info.Position.X + info.Size.X * info.Scale.X + 24f;
                float right = area.End.X - 32f;
                // The tilted title needs clearance from both the character description and the stamp above.
                title.Scale = Vector2.One * Math.Clamp((right - left) / (title.Size.X + 24f), 0.1f, 1f);
                float height = (title.GetTransform() * new Rect2(Vector2.Zero, title.Size)).Size.Y;
                title.Position = new Vector2((left + right) * 0.5f, helpBottom + 12f + height * 0.5f) - title.PivotOffset;
                return;
            }
            title.Position = new Vector2(area.GetCenter().X + 60f, area.Position.Y + 168f) - title.PivotOffset;
            return;
        }
        title.Scale = Vector2.One * ((area.Size.X - 96f) / title.Size.X);
        float centerY = screen.GetNodeOrNull<Control>("RemotePlayerContainer") is { Visible: true } ? 500f : 232f;
        title.Position = area.Position + new Vector2(area.Size.X * 0.5f, centerY) - title.PivotOffset;
    }

    internal static void LayoutDread(Control screen, Rect2 area, float characterTop, Action<Control> capture)
    {
        bool portrait = SafeAreaCanvas.IsPortrait;
        area = ModeArea(screen, area);
        float centerX = area.GetCenter().X;
        LayoutModeHeader(screen, "DreadInfoButton", area, false, capture);
        // The rules fade to 80% black. The score and toggle would still show through the modifier text.
        if (screen.GetNodeOrNull<ColorRect>("DreadInfoDisclaimer/Bg") is { } backdrop && Mathf.IsEqualApprox(backdrop.Modulate.A, 0.8f))
            backdrop.Modulate = new Color(0f, 0f, 0f, 0.92f);
        if (screen.GetNodeOrNull<Control>("RotatingTickbox") is { } toggle)
        {
            capture(toggle);
            toggle.Size = new Vector2(toggle.Size.X, portrait ? 72f : 64f);
            toggle.Scale = Vector2.One * 2f;
            toggle.Position = new Vector2(centerX - toggle.Size.X, characterTop - 16f - 2f * toggle.Size.Y);
        }
        float headerBottom = screen.GetNodeOrNull<Control>("RemotePlayerContainer") is { Visible: true } remote
            ? remote.Position.Y + remote.Size.Y + 24f : 224f;
        if (screen.GetNodeOrNull<Control>("ScoreContainer") is { } scores)
        {
            capture(scores);
            if (scores.GetNodeOrNull<Control>("ScoreValues") is { } values)
            {
                capture(values);
                values.CustomMinimumSize = new Vector2(64f, 0f);
            }
            scores.Size = scores.GetCombinedMinimumSize();
            float available = portrait ? area.Size.X - 64f : area.Size.X * 0.44f;
            float scale = Math.Min(portrait ? 1.8f : 1.5f, available / scores.Size.X);
            scores.Scale = Vector2.One * scale;
            scores.Position = portrait
                ? new Vector2(centerX - scores.Size.X * scale * 0.5f, headerBottom)
                : area.Position + new Vector2(36f, Math.Max(450f, headerBottom));
            headerBottom += scores.Size.Y * scale;
        }
        if (portrait && screen.GetNodeOrNull<Control>("DreadNameText") is { } name)
        {
            capture(name);
            float top = Math.Max(headerBottom + 24f, area.Size.Y * 0.5f - 744f);
            name.Position = new Vector2(name.Position.X, top);
            headerBottom = top + name.Size.Y;
        }
        if (screen.GetNodeOrNull<Control>("DreadWinStreak") is { } chain)
        {
            capture(chain);
            if (portrait) chain.Position = new Vector2(centerX, headerBottom + 6f);
            // Links stretch to 85 units on a break. The sparks added beside them would double the count.
            int links = 0;
            for (int i = 0, count = chain.GetChildCount(); i < count; i++)
                if (chain.GetChild(i) is Control link && !link.IsQueuedForDeletion()) links++;
            chain.Scale = Vector2.One * Math.Min(1f, (area.Size.X - 64f) / (85f * links + 80f));
        }
    }
}
