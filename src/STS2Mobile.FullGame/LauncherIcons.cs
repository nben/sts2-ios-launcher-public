using System;
using Godot;

namespace STS2Mobile.FullGame;

public enum LauncherIconKind
{
    BackChevron,
    DisclosureChevron,
    GameVersion,
    Cloud,
    CloudDownload,
    CloudUpload,
    Mods,
    Account,
    Settings,
    Tools,
    About,
    Backup,
    Check,
    Warning,
    Error,
    Trash,
    Refresh,
    Lock,
    ExternalLink,
    Workshop,
    SignOut,
    Clear,
    Eye,
    EyeOff,
}

/// <summary>
/// Vector icons drawn through Godot's canvas draw signal, so they need no image assets.
/// </summary>
public static class LauncherIcons
{
    public static Control Make(LauncherIconKind kind, float size, Color color, float stroke = 4.2f) =>
        Make(kind, size, () => color, stroke);

    public static Control Make(LauncherIconKind kind, float size, Func<Color> color, float stroke = 4.2f)
    {
        var control = new Control
        {
            CustomMinimumSize = new Vector2(size, size),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        control.Draw += () => DrawIcon(control, kind, color(), stroke);
        return control;
    }

    /// <summary>iOS Settings-style rounded square icon well holding a centered glyph.</summary>
    public static PanelContainer Badge(LauncherIconKind kind, Color wellFill, Color glyphColor, float boxSize = 76, float glyphSize = 40)
    {
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(boxSize, boxSize),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        int pad = (int)((boxSize - glyphSize) / 2);
        panel.AddThemeStyleboxOverride("panel", LauncherTheme.Box(wellFill, Colors.Transparent, 0, 20, pad, pad));
        panel.AddChild(Make(kind, glyphSize, glyphColor, stroke: 4.0f));
        return panel;
    }

    private static void DrawIcon(Control c, LauncherIconKind kind, Color color, float stroke)
    {
        Vector2 s = c.Size;
        float w = s.X, h = s.Y, m = MathF.Min(w, h);
        Vector2 center = s / 2f;
        float r = m * 0.36f;

        switch (kind)
        {
            case LauncherIconKind.BackChevron:
                c.DrawPolyline([new(w * 0.64f, h * 0.2f), new(w * 0.32f, h * 0.5f), new(w * 0.64f, h * 0.8f)], color, stroke, true);
                break;

            case LauncherIconKind.DisclosureChevron:
                c.DrawPolyline([new(w * 0.36f, h * 0.24f), new(w * 0.66f, h * 0.5f), new(w * 0.36f, h * 0.76f)], color, stroke * 0.9f, true);
                break;

            case LauncherIconKind.GameVersion:
                // Stacked layers icon
                c.DrawPolyline([new(w * 0.5f, h * 0.16f), new(w * 0.84f, h * 0.34f), new(w * 0.5f, h * 0.52f), new(w * 0.16f, h * 0.34f), new(w * 0.5f, h * 0.16f)], color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.18f, h * 0.54f), new(w * 0.5f, h * 0.70f), new(w * 0.82f, h * 0.54f)], color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.18f, h * 0.70f), new(w * 0.5f, h * 0.86f), new(w * 0.82f, h * 0.70f)], color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Cloud:
                DrawCloudOutline(c, w, h, color, stroke * 0.85f, yShift: 0.06f);
                break;

            case LauncherIconKind.CloudDownload:
                DrawCloudOutline(c, w, h, color, stroke * 0.8f, yShift: -0.06f);
                c.DrawLine(new(w * 0.5f, h * 0.52f), new(w * 0.5f, h * 0.86f), color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.35f, h * 0.72f), new(w * 0.5f, h * 0.87f), new(w * 0.65f, h * 0.72f)], color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.CloudUpload:
                DrawCloudOutline(c, w, h, color, stroke * 0.8f, yShift: -0.06f);
                c.DrawLine(new(w * 0.5f, h * 0.87f), new(w * 0.5f, h * 0.53f), color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.35f, h * 0.67f), new(w * 0.5f, h * 0.52f), new(w * 0.65f, h * 0.67f)], color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Mods:
                // Modular grid squares
                float pad = w * 0.18f, gap = w * 0.08f, cell = (w - pad * 2 - gap) / 2f;
                c.DrawRect(new Rect2(pad, pad, cell, cell), color, false, stroke * 0.85f, true);
                c.DrawRect(new Rect2(pad + cell + gap, pad, cell, cell), color, false, stroke * 0.85f, true);
                c.DrawRect(new Rect2(pad, pad + cell + gap, cell, cell), color, false, stroke * 0.85f, true);
                c.DrawRect(new Rect2(pad + cell + gap, pad + cell + gap, cell, cell), color, true);
                break;

            case LauncherIconKind.Account:
                c.DrawArc(new(w * 0.5f, h * 0.34f), m * 0.16f, 0, Mathf.Tau, 28, color, stroke * 0.85f, true);
                c.DrawArc(new(w * 0.5f, h * 0.86f), m * 0.30f, Mathf.Pi * 1.15f, Mathf.Pi * 1.85f, 28, color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Settings:
                // Gear with eight teeth
                c.DrawArc(center, m * 0.24f, 0, Mathf.Tau, 28, color, stroke * 0.85f, true);
                c.DrawArc(center, m * 0.09f, 0, Mathf.Tau, 20, color, stroke * 0.75f, true);
                for (int tooth = 0; tooth < 8; tooth++)
                {
                    float angle = tooth * Mathf.Pi / 4f;
                    Vector2 dir = new(MathF.Cos(angle), MathF.Sin(angle));
                    c.DrawLine(center + dir * (m * 0.27f), center + dir * (m * 0.39f), color, stroke * 0.95f, true);
                }
                break;

            case LauncherIconKind.Tools:
                // Sliders
                c.DrawLine(new(w * 0.18f, h * 0.32f), new(w * 0.82f, h * 0.32f), color, stroke * 0.8f, true);
                c.DrawCircle(new(w * 0.36f, h * 0.32f), m * 0.09f, color);
                c.DrawLine(new(w * 0.18f, h * 0.68f), new(w * 0.82f, h * 0.68f), color, stroke * 0.8f, true);
                c.DrawCircle(new(w * 0.64f, h * 0.68f), m * 0.09f, color);
                break;

            case LauncherIconKind.About:
                c.DrawArc(center, r, 0, Mathf.Tau, 32, color, stroke * 0.85f, true);
                c.DrawCircle(new(w * 0.5f, h * 0.34f), stroke * 0.55f, color);
                c.DrawLine(new(w * 0.5f, h * 0.46f), new(w * 0.5f, h * 0.68f), color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Backup:
                // Counter-clockwise history arc + clock hands
                c.DrawArc(center, r, -Mathf.Pi * 0.72f, Mathf.Pi * 0.92f, 32, color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.15f, h * 0.26f), new(w * 0.24f, h * 0.42f), new(w * 0.40f, h * 0.34f)], color, stroke * 0.8f, true);
                c.DrawLine(center, new(w * 0.5f, h * 0.34f), color, stroke * 0.8f, true);
                c.DrawLine(center, new(w * 0.64f, h * 0.56f), color, stroke * 0.8f, true);
                break;

            case LauncherIconKind.Check:
                c.DrawPolyline([new(w * 0.22f, h * 0.52f), new(w * 0.42f, h * 0.72f), new(w * 0.78f, h * 0.30f)], color, stroke, true);
                break;

            case LauncherIconKind.Warning:
                c.DrawPolyline([new(w * 0.5f, h * 0.16f), new(w * 0.84f, h * 0.80f), new(w * 0.16f, h * 0.80f), new(w * 0.5f, h * 0.16f)], color, stroke * 0.85f, true);
                c.DrawLine(new(w * 0.5f, h * 0.38f), new(w * 0.5f, h * 0.58f), color, stroke * 0.85f, true);
                c.DrawCircle(new(w * 0.5f, h * 0.69f), stroke * 0.52f, color);
                break;

            case LauncherIconKind.Error:
                c.DrawArc(center, r, 0, Mathf.Tau, 32, color, stroke * 0.85f, true);
                c.DrawLine(new(w * 0.36f, h * 0.36f), new(w * 0.64f, h * 0.64f), color, stroke * 0.85f, true);
                c.DrawLine(new(w * 0.64f, h * 0.36f), new(w * 0.36f, h * 0.64f), color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Trash:
                c.DrawLine(new(w * 0.20f, h * 0.28f), new(w * 0.80f, h * 0.28f), color, stroke * 0.85f, true);
                c.DrawLine(new(w * 0.38f, h * 0.18f), new(w * 0.62f, h * 0.18f), color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.28f, h * 0.28f), new(w * 0.32f, h * 0.82f), new(w * 0.68f, h * 0.82f), new(w * 0.72f, h * 0.28f)], color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Refresh:
                c.DrawArc(center, r, 0.3f, Mathf.Tau - 0.5f, 32, color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.70f, h * 0.18f), new(w * 0.84f, h * 0.34f), new(w * 0.64f, h * 0.38f)], color, stroke * 0.8f, true);
                break;

            case LauncherIconKind.Lock:
                c.DrawRect(new Rect2(w * 0.24f, h * 0.46f, w * 0.52f, h * 0.36f), color, false, stroke * 0.85f, true);
                c.DrawArc(new(w * 0.5f, h * 0.46f), w * 0.16f, Mathf.Pi, Mathf.Tau, 24, color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.ExternalLink:
                c.DrawPolyline([new(w * 0.52f, h * 0.24f), new(w * 0.22f, h * 0.24f), new(w * 0.22f, h * 0.78f), new(w * 0.76f, h * 0.78f), new(w * 0.76f, h * 0.48f)], color, stroke * 0.8f, true);
                c.DrawLine(new(w * 0.46f, h * 0.54f), new(w * 0.80f, h * 0.20f), color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.58f, h * 0.20f), new(w * 0.80f, h * 0.20f), new(w * 0.80f, h * 0.42f)], color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Workshop:
                // Package / box icon
                c.DrawPolyline([new(w * 0.5f, h * 0.16f), new(w * 0.84f, h * 0.34f), new(w * 0.84f, h * 0.68f), new(w * 0.5f, h * 0.86f), new(w * 0.16f, h * 0.68f), new(w * 0.16f, h * 0.34f), new(w * 0.5f, h * 0.16f)], color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.16f, h * 0.34f), new(w * 0.5f, h * 0.52f), new(w * 0.84f, h * 0.34f)], color, stroke * 0.8f, true);
                c.DrawLine(new(w * 0.5f, h * 0.52f), new(w * 0.5f, h * 0.86f), color, stroke * 0.8f, true);
                break;

            case LauncherIconKind.SignOut:
                // Door frame on left with rightward exit arrow
                c.DrawPolyline([new(w * 0.52f, h * 0.18f), new(w * 0.20f, h * 0.18f), new(w * 0.20f, h * 0.82f), new(w * 0.52f, h * 0.82f)], color, stroke * 0.85f, true);
                c.DrawLine(new(w * 0.44f, h * 0.50f), new(w * 0.82f, h * 0.50f), color, stroke * 0.85f, true);
                c.DrawPolyline([new(w * 0.66f, h * 0.32f), new(w * 0.84f, h * 0.50f), new(w * 0.66f, h * 0.68f)], color, stroke * 0.85f, true);
                break;

            case LauncherIconKind.Clear:
                c.DrawLine(new(w * 0.28f, h * 0.28f), new(w * 0.72f, h * 0.72f), color, stroke * 0.9f, true);
                c.DrawLine(new(w * 0.72f, h * 0.28f), new(w * 0.28f, h * 0.72f), color, stroke * 0.9f, true);
                break;

            case LauncherIconKind.Eye:
                DrawEyeOutline(c, w, h, color, stroke * 0.82f);
                c.DrawCircle(center, m * 0.11f, color);
                break;

            case LauncherIconKind.EyeOff:
                DrawEyeOutline(c, w, h, color, stroke * 0.82f);
                c.DrawCircle(center, m * 0.10f, color);
                c.DrawLine(new(w * 0.20f, h * 0.80f), new(w * 0.80f, h * 0.20f), color, stroke * 0.95f, true);
                break;
        }
    }

    private static void DrawEyeOutline(Control c, float w, float h, Color color, float stroke)
    {
        c.DrawPolyline([
            new(w * 0.14f, h * 0.50f),
            new(w * 0.30f, h * 0.30f),
            new(w * 0.50f, h * 0.24f),
            new(w * 0.70f, h * 0.30f),
            new(w * 0.86f, h * 0.50f),
            new(w * 0.70f, h * 0.70f),
            new(w * 0.50f, h * 0.76f),
            new(w * 0.30f, h * 0.70f),
            new(w * 0.14f, h * 0.50f),
        ], color, stroke, true);
    }

    private static void DrawCloudOutline(Control c, float w, float h, Color color, float stroke, float yShift)
    {
        float y = h * yShift;
        c.DrawArc(new(w * 0.32f, h * 0.54f + y), w * 0.16f, Mathf.Pi * 0.5f, Mathf.Pi * 1.45f, 20, color, stroke, true);
        c.DrawArc(new(w * 0.50f, h * 0.42f + y), w * 0.20f, Mathf.Pi * 1.05f, Mathf.Pi * 1.95f, 24, color, stroke, true);
        c.DrawArc(new(w * 0.70f, h * 0.54f + y), w * 0.15f, -Mathf.Pi * 0.45f, Mathf.Pi * 0.5f, 20, color, stroke, true);
        c.DrawLine(new(w * 0.32f, h * 0.70f + y), new(w * 0.70f, h * 0.70f + y), color, stroke, true);
    }
}
