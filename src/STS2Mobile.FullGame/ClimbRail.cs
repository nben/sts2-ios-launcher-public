using System.Collections.Generic;
using Godot;
using STS2Mobile.Launcher;

namespace STS2Mobile.FullGame;

/// <summary>
/// The setup steps as a vertical climb inside a borderless inset card, rising from Sign in at the bottom
/// to Play at the top. Done steps show a green circle with a white checkmark, the current step is
/// ringed in iOS blue, and waiting steps are muted outlines on a dashed rail.
/// </summary>
public sealed class ClimbRail
{
    private const float StepHeight = 76;
    private const float NodeRadius = 16;
    private const float RailX = 24;
    private const float LabelX = 76;
    private readonly Godot.Control _canvas = new() { MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
    private IReadOnlyList<SetupStepView> _steps = [];

    public PanelContainer Control { get; }

    public ClimbRail()
    {
        Control = new PanelContainer { MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        ApplyTheme();
        Control.AddChild(_canvas);
        _canvas.Draw += Draw;
    }

    public void ApplyTheme()
    {
        Control.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 36, padY: 26));
        _canvas.QueueRedraw();
    }

    public void Show(IReadOnlyList<SetupStepView> steps)
    {
        _steps = steps;
        _canvas.CustomMinimumSize = new Vector2(0, steps.Count * StepHeight);
        _canvas.QueueRedraw();
    }

    private Vector2 Centre(int index) => new(RailX, (_steps.Count - 1 - index) * StepHeight + StepHeight / 2);

    private void Draw()
    {
        for (int index = 0; index + 1 < _steps.Count; index++)
        {
            Vector2 from = Centre(index) + new Vector2(0, -NodeRadius), to = Centre(index + 1) + new Vector2(0, NodeRadius);
            if (_steps[index].State == SetupStepState.Done) _canvas.DrawLine(from, to, LauncherTheme.Success, 4, antialiased: true);
            else _canvas.DrawDashedLine(from, to, LauncherTheme.Separator, 3, 10);
        }
        for (int index = 0; index < _steps.Count; index++)
        {
            var step = _steps[index];
            Vector2 centre = Centre(index);
            Color text;
            Font font = LauncherTheme.Body;
            switch (step.State)
            {
                case SetupStepState.Done:
                    _canvas.DrawCircle(centre, NodeRadius, LauncherTheme.Success);
                    _canvas.DrawPolyline([centre + new Vector2(-7, 0), centre + new Vector2(-2, 6), centre + new Vector2(8, -6)], LauncherTheme.OnAccent, 3.5f, antialiased: true);
                    text = LauncherTheme.InkSecondary;
                    break;
                case SetupStepState.Current:
                    _canvas.DrawCircle(centre, NodeRadius + 5, LauncherTheme.Surface);
                    _canvas.DrawArc(centre, NodeRadius + 2, 0, Mathf.Tau, 48, LauncherTheme.Accent, 5, antialiased: true);
                    _canvas.DrawCircle(centre, NodeRadius - 7, LauncherTheme.Accent);
                    text = LauncherTheme.Ink;
                    font = LauncherTheme.BodyStrong;
                    break;
                default:
                    _canvas.DrawCircle(centre, NodeRadius, LauncherTheme.Surface);
                    _canvas.DrawArc(centre, NodeRadius, 0, Mathf.Tau, 40, LauncherTheme.Separator, 3, antialiased: true);
                    text = LauncherTheme.InkTertiary;
                    break;
            }
            float baseline = centre.Y + font.GetAscent(LauncherTheme.StepSize) / 2 - font.GetDescent(LauncherTheme.StepSize) / 2;
            _canvas.DrawString(font, new Vector2(LabelX, baseline), step.Label, HorizontalAlignment.Left, -1, LauncherTheme.StepSize, text);
        }
    }
}
