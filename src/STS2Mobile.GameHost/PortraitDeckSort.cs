using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Godot;

namespace STS2Mobile.GameHost;

internal sealed partial class PortraitDeckSort : Control
{
    internal const string NodeName = "PortraitDeckSort";
    internal const float BandHeight = PortraitBands.MinTarget + 12f;
    private const float Gap = 16f;
    private const float SideInset = 56f;
    internal static readonly string[] Sorters = ["ObtainedSorter", "CardTypeSorter", "CostSorter", "AlphabeticalSorter"];

    private Control[] _native = [];
    private readonly HBoxContainer _row = new() { Name = "Header" };
    private readonly VBoxContainer _choices = new() { Name = "Choices", Visible = false };
    private readonly Button _dismiss = new() { Flat = true, SelfModulate = Colors.Transparent, FocusMode = FocusModeEnum.None, Visible = false };
    private Button _selector = null!;
    private TextureRect _direction = null!;
    private Control _grid = null!;
    private int _selected;
    private int _nativeGridOffset;

    internal static void Layout(Control deck, Control grid, Control sorting, float top, float width)
    {
        var toolbar = deck.GetNodeOrNull<PortraitDeckSort>(NodeName);
        if (toolbar == null)
        {
            Control?[] native = Sorters.Select(name => deck.GetNodeOrNull<Control>("%" + name)).ToArray();
            if (native.Any(button => button?.GetNodeOrNull<Label>("%Label") == null)) return;
            toolbar = new PortraitDeckSort
            {
                Name = NodeName, MouseFilter = MouseFilterEnum.Ignore, _grid = grid,
                _nativeGridOffset = grid.Get("YOffset").AsInt32()
            };
            deck.AddChild(toolbar);
            toolbar.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            toolbar.Build(deck, native.OfType<Control>().ToArray());
        }
        sorting.Hide();
        grid.Set("YOffset", 0);
        toolbar.Show();
        toolbar._row.Position = new Vector2(SideInset, top);
        toolbar._row.Size = new Vector2(width - 2 * SideInset, PortraitBands.MinTarget);
        toolbar._choices.Position = new Vector2(SideInset, top + BandHeight);
        toolbar._choices.Size = new Vector2(toolbar._row.Size.X - PortraitBands.MinTarget - Gap, 0f);
    }

    internal void Restore(Control grid)
    {
        SetChoices(false);
        grid.Set("YOffset", _nativeGridOffset);
        Hide();
    }

    private void Build(Control deck, Control[] native)
    {
        _native = native;
        if ((deck.GetType().GetField("_sortingPriority", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(deck)
            as IList)?[0]?.ToString() is { } order)
        {
            if (order.StartsWith("Type", StringComparison.Ordinal)) _selected = 1;
            else if (order.StartsWith("Cost", StringComparison.Ordinal)) _selected = 2;
            else if (order.StartsWith("Alphabet", StringComparison.Ordinal)) _selected = 3;
        }

        AddChild(_dismiss);
        _dismiss.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _dismiss.Pressed += () => SetChoices(false);
        AddChild(_row);
        _row.AddThemeConstantOverride("separation", (int)Gap);
        AddChild(_choices);
        _choices.AddThemeConstantOverride("separation", 4);

        Font font = _native[0].GetNode<Label>("%Label").GetThemeFont("font");
        Button Make(string name, string text)
        {
            Button button = PhoneTouchStyle.MakeActionButton(name, text, false, font, 46,
                new Vector2(PortraitBands.MinTarget, PortraitBands.MinTarget));
            button.FocusMode = FocusModeEnum.All;
            button.RemoveThemeStyleboxOverride("focus");
            return button;
        }

        _selector = Make("Sort", "");
        _selector.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _row.AddChild(_selector);
        _selector.Pressed += () => SetChoices(!_choices.Visible);
        var caret = Icon(_selector, _selector.GetThemeIcon("arrow", "OptionButton"));
        caret.AnchorLeft = caret.AnchorRight = 1f;
        caret.OffsetLeft = -76f;
        caret.OffsetRight = -32f;

        Button direction = Make("Direction", "");
        _row.AddChild(direction);
        direction.Pressed += () => _native[_selected].Call("ForceClick");
        _direction = Icon(direction, _native[0].GetNode<TextureRect>("%Image").Texture);

        for (int i = 0; i < _native.Length; i++)
        {
            int index = i;
            Button choice = Make(Sorters[i], _native[i].GetNode<Label>("%Label").Text);
            _choices.AddChild(choice);
            choice.Pressed += () =>
            {
                SetChoices(false);
                if (index != _selected) _native[index].Call("ForceClick");
            };
            _native[i].Connect("Released", Callable.From<Control>(_ => Refresh(index)));
        }
        Refresh(_selected);
    }

    private static TextureRect Icon(Button button, Texture2D texture)
    {
        var icon = new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };
        button.AddChild(icon);
        icon.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        icon.OffsetLeft = icon.OffsetTop = -24f;
        icon.OffsetRight = icon.OffsetBottom = 24f;
        return icon;
    }

    private void SetChoices(bool open)
    {
        Control? focus = GetViewport().GuiGetFocusOwner();
        bool navigate = !PhoneTouchScroll.UsingTouch && focus != null &&
            (open ? focus == _selector : _choices.IsAncestorOf(focus));
        _choices.Visible = _dismiss.Visible = open;
        if (navigate) (open ? _choices.GetChild<Button>(_selected) : _selector).GrabFocus();
    }

    private void Refresh(int index)
    {
        _selected = index;
        _selector.Text = _native[index].GetNode<Label>("%Label").Text;
        _direction.FlipV = !_native[index].Get("IsDescending").AsBool();
        if (Visible) _grid.Set("YOffset", 0);
    }
}
