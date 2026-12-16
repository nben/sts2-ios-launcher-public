using System;
using System.Reflection;
using Godot;

namespace STS2Mobile.GameHost;

/// <summary>
/// Moves the game's Proceed/Skip button (<c>NProceedButton</c>) to a phone position. On every enable and disable the
/// game tweens the button to a desktop ShowPos or HidePos; letting that tween run and correcting the position after it
/// ends makes the button land and then jump. Call <see cref="Step"/> from <c>RenderingServer.FramePreDraw</c>, after
/// the game's tweens have stepped, so every drawn frame is already on the way to the phone position.
/// </summary>
internal static class ProceedButtonSlide
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const float Rate = 12f;

    private static bool IsEnabled(Control button) => button.GetType().GetProperty("IsEnabled", Members)?.GetValue(button) is true;

    public static Vector2? GameShowPos(Control button) => button.GetType().GetProperty("ShowPos", Members)?.GetValue(button) as Vector2?;

    /// <summary>
    /// Eases the button toward <paramref name="shown"/> while it is enabled and off the right edge (the game's HidePos
    /// across, at <paramref name="shown"/>'s height) while it is disabled. A <paramref name="delta"/> of half a second
    /// or more places it at once.
    /// </summary>
    public static void Step(Control button, Vector2 shown, float delta)
    {
        Vector2 from = button.Position;
        // Finishing the game's tween, rather than killing it, lets its colour and outline fades reach their end values.
        if (button.GetType().GetField("_animTween", Members)?.GetValue(button) is Tween tween && tween.IsValid() && tween.IsRunning())
            tween.CustomStep(10.0);
        Vector2 target = shown;
        if (!IsEnabled(button))
        {
            float hiddenX = button.GetType().GetProperty("HidePos", Members)?.GetValue(button) is Vector2 hide ? hide.X : shown.X + 400f;
            target = new Vector2(hiddenX, shown.Y);
        }
        if (delta >= 0.5f)
        {
            button.Position = target;
            return;
        }
        Vector2 next = from.Lerp(target, 1f - MathF.Exp(-Rate * Math.Max(0.001f, delta)));
        button.Position = next.DistanceTo(target) < 0.5f ? target : next;
    }
}
