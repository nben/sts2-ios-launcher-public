using System;
using System.Reflection;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Pages the relic inspect screen in place. The game slides the popup in from 100 units to the side on each page, sized for a
/// 1920-wide screen; on a phone that is about a third of an inch, and the relic's tips chase the moving popup, so paging shakes.
/// The opening slide is kept.
/// </summary>
internal sealed class InspectRelicPaging
{
    private const string ScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.InspectScreens.NInspectRelicScreen";
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    private Control? _screen;
    private FieldInfo? _popupField, _popupTweenField, _screenTweenField, _popupPositionField;
    private bool _failed;

    public void OnNodeAdded(Node node)
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || node is not Control screen || node.GetType().FullName != ScreenTypeName) return;
        Type type = node.GetType();
        _popupField ??= type.GetField("_popup", Instance);
        _popupTweenField ??= type.GetField("_popupTween", Instance);
        _screenTweenField ??= type.GetField("_screenTween", Instance);
        _popupPositionField ??= type.GetField("_popupPosition", Instance);
        if (_popupField == null || _popupTweenField == null || _screenTweenField == null || _popupPositionField == null)
        {
            _failed = true;
            GD.PrintErr("Inspect relic paging: the game's inspect screen changed; paging keeps its slide.");
            return;
        }
        _screen = screen;
        screen.TreeExiting += () => { if (_screen == screen) _screen = null; };
    }

    public void OnProcessFrame()
    {
        if (_failed || !SafeAreaCanvas.IsPortrait || _screen is not { } screen || !GodotObject.IsInstanceValid(screen) || !screen.IsVisibleInTree()) return;
        try
        {
            if (_popupTweenField!.GetValue(screen) is not Tween { } paging || !paging.IsValid() || !paging.IsRunning()) return;
            if (_screenTweenField!.GetValue(screen) is Tween opening && opening.IsValid() && opening.IsRunning()) return;
            if (_popupField!.GetValue(screen) is not Control popup) return;
            paging.Kill();
            popup.Position = (Vector2)_popupPositionField!.GetValue(screen)!;
        }
        catch (Exception error)
        {
            _failed = true;
            GD.PrintErr("Inspect relic paging: turned off: ", error.Message);
        }
    }
}
