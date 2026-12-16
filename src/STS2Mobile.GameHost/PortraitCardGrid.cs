using System.Collections.Generic;
using System.Reflection;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Puts the card holders of a portrait card screen (card reward, choose a card) in their grid slots. The row is scaled by
/// <c>rowScale</c>, so a slot's place is divided by it. A card keeps its slot by its place in <c>order</c>.
/// </summary>
internal static class PortraitCardGrid
{
    /// <param name="fresh">New cards: the game's slide to its single row becomes a slide to the slots, with its fade in.</param>
    /// <param name="fade">The screen's own fade-in curve.</param>
    internal static void Place(Control screen, List<Control> holders, List<ulong> order, IReadOnlyList<GridSlot> slots, float rowScale,
        bool fresh, Tween.TransitionType fade)
    {
        Vector2 SlotOf(Control holder)
        {
            GridSlot slot = slots[order.IndexOf(holder.GetInstanceId())];
            return new Vector2(slot.CenterX / rowScale, slot.CenterY / rowScale);
        }

        FieldInfo? tweenField = screen.GetType().GetField("_cardTween", BindingFlags.Instance | BindingFlags.NonPublic);
        if (fresh)
        {
            if (tweenField?.GetValue(screen) is Tween { } old && old.IsValid()) old.Kill();
            Tween tween = screen.CreateTween().SetParallel(true);
            foreach (Control holder in holders)
            {
                tween.TweenProperty(holder, "position", SlotOf(holder), 0.5).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Expo);
                tween.TweenProperty(holder, "modulate", Colors.White, 1.0).SetEase(Tween.EaseType.Out).SetTrans(fade);
            }
            if (tweenField != null && tweenField.FieldType.IsAssignableFrom(typeof(Tween))) tweenField.SetValue(screen, tween);
            return;
        }
        if (tweenField?.GetValue(screen) is Tween { } running && running.IsValid() && running.IsRunning()) return;
        foreach (Control holder in holders)
        {
            Vector2 position = SlotOf(holder);
            if (holder.Position.DistanceSquaredTo(position) > 0.25f) holder.Position = position;
        }
    }
}
