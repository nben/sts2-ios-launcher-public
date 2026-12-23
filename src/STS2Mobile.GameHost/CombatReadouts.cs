using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal sealed class CombatReadouts
{
    private readonly Dictionary<ulong, OrbDisplay> _orbs = new();
    private readonly Dictionary<ulong, (bool HadOverride, int Size)[]> _readingFonts = new();
    public List<UiRect> Intents { get; } = new();
    public List<UiRect> Counters { get; } = new();

    public void BeginFrame()
    {
        Intents.Clear();
        Counters.Clear();
    }

    public void Restore()
    {
        BeginFrame();
        LandscapeSafeArea.RestoreRichFontSizes(_readingFonts);
        foreach (var display in _orbs.Values) display.Restore();
        _orbs.Clear();
    }

    public int FitReadingRules(RichTextLabel? rules, float width, float points)
    {
        if (_readingFonts.Count != 0 && (rules == null || !_readingFonts.ContainsKey(rules.GetInstanceId())))
            LandscapeSafeArea.RestoreRichFontSizes(_readingFonts);
        if (rules == null) return 21;
        int original = rules.GetThemeFontSize("normal_font_size");
        if (_readingFonts.Count != 0) return original;

        // A card above the health bars can have room for larger type even when the frame cannot grow.
        int target = (int)MathF.Ceiling(LandscapeLayoutMath.MinReadableFontPoints * width / (1.2f * points));
        for (int size = target; size > original; size--)
        {
            LandscapeSafeArea.SetRichFontSize(rules, size, _readingFonts);
            if (rules.GetContentHeight() <= rules.Size.Y && rules.GetContentWidth() <= rules.Size.X + 1f) return size;
        }
        LandscapeSafeArea.RestoreRichFontSizes(_readingFonts);
        return original;
    }

    public void PruneDead()
    {
        foreach (ulong id in _orbs.Keys.Where(id => !GodotObject.IsInstanceIdValid(id)).ToList())
            _orbs.Remove(id);
    }

    public static IEnumerable<Control> VisibleParts(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Node node = stack.Pop();
            if (node is CanvasItem item && !item.Visible) continue;
            if (node is Control part && part.GetType().Name is "NIntent" or "NHealthBar" or "NOrb" or "NPower")
            {
                yield return part;
                continue;
            }
            foreach (Node child in node.GetChildren()) stack.Push(child);
        }
    }

    public Rect2 Measure(Control part, float orbFontUnits)
    {
        static Rect2 Bounds(Control c) => c.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, c.Size);
        static UiRect Padded(Rect2 r) => new(r.Position.X - 8f, r.Position.Y - 8f, r.Size.X + 16f, r.Size.Y + 16f);
        Rect2 rect = Bounds(part);
        switch (part.GetType().Name)
        {
            case "NIntent":
                if (SafeAreaCanvas.IsPortrait && part.GetNodeOrNull<Control>("Value") is { Visible: true } value)
                    rect = rect.Merge(Bounds(value).Grow(16f));
                if (rect.HasArea()) Intents.Add(Padded(rect));
                break;
            case "NHealthBar":
                rect = Bounds(part.GetNodeOrNull<Control>("%HpBarContainer") ?? part);
                if (rect.HasArea()) Counters.Add(Padded(rect.Grow(8f)));
                if (part.GetNodeOrNull<Control>("BlockContainer") is { Visible: true } block)
                    Counters.Add(Padded(Bounds(block)));
                break;
            case "NPower":
                if (rect.HasArea()) Counters.Add(Padded(rect));
                break;
            case "NOrb":
                rect = Bounds(part.GetNodeOrNull<Control>("Bounds") ?? part);
                if (rect.HasArea()) Counters.Add(Padded(rect));
                if (part.GetNodeOrNull<Control>("LabelContainer") is not { } amounts) break;
                ulong id = part.GetInstanceId();
                if (!_orbs.TryGetValue(id, out var display))
                    _orbs[id] = display = new OrbDisplay(amounts);
                display.Fit(part, orbFontUnits);
                break;
        }
        return rect;
    }

    private sealed class OrbDisplay(Control amounts)
    {
        private readonly Vector2 _scale = amounts.Scale;
        private readonly Vector2 _pivot = amounts.PivotOffset;
        private Panel? _ring;

        public void Fit(Control orb, float fontUnits)
        {
            float scale = Math.Abs(orb.GetGlobalTransformWithCanvas().Scale.Y);
            if (scale < 0.05f) return;
            // Scale both values together so their spacing and outlines follow the digits.
            float factor = Math.Clamp(fontUnits / (24f * scale), 1f, 2.85f);
            amounts.PivotOffset = amounts.Size * new Vector2(0.5f, 0.7f);
            amounts.Scale = _scale * factor;
            bool empty = orb.GetType().GetProperty("Model")?.GetValue(orb) == null;
            if (empty && _ring == null && orb.GetNodeOrNull<Control>("Outline") is { } outline)
            {
                var style = new StyleBoxFlat
                {
                    BgColor = new Color(0f, 0f, 0f, 0f),
                    BorderColor = new Color(1f, 1f, 1f, 0.78f),
                };
                style.SetBorderWidthAll(4);
                style.SetCornerRadiusAll(30);
                _ring = new Panel
                {
                    Name = "EmptySlotRing",
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Size = outline.Size,
                };
                _ring.AddThemeStyleboxOverride("panel", style);
                outline.AddChild(_ring);
            }
            if (_ring != null) _ring.Visible = empty;
        }

        public void Restore()
        {
            if (GodotObject.IsInstanceValid(amounts))
            {
                amounts.PivotOffset = _pivot;
                amounts.Scale = _scale;
            }
            if (_ring == null || !GodotObject.IsInstanceValid(_ring)) return;
            _ring.Visible = false;
            _ring.QueueFree();
        }
    }
}
