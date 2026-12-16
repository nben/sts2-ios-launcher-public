using System;
using System.Collections;
using System.Reflection;
using Godot;

namespace STS2Mobile.GameHost;

internal static class PhoneSelectionCount
{
    public static void Attach(Control screen)
    {
        const string attachedMeta = "phone_selection_count";
        if (screen.HasMeta(attachedMeta)) return;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = screen.GetType();
        object? prefs = type.GetField("_prefs", flags)?.GetValue(screen);
        if (prefs?.GetType().GetProperty("MaxSelect")?.GetValue(prefs) is not int max || max <= 1 ||
            type.GetField("_cards", flags)?.GetValue(screen) is not ICollection options || max > options.Count ||
            type.GetField("_selectedCards", flags) is not { } pickedField || pickedField.GetValue(screen) is not { } picked ||
            picked.GetType().GetProperty("Count")?.GetMethod is not { } countMethod ||
            screen.GetNodeOrNull<RichTextLabel>("%BottomLabel") is not { } label) return;

        string prompt = label.Text;
        Func<int> count = countMethod.CreateDelegate<Func<int>>(picked);
        int last = -1;
        void Refresh()
        {
            int current = count();
            if (current == last) return;
            last = current;
            label.Text = $"{prompt}  ({current}/{max})";
        }

        // Preview cancellation can clear the selection without another grid press.
        screen.SetMeta(attachedMeta, true);
        SceneTree tree = screen.GetTree();
        tree.ProcessFrame += Refresh;
        screen.TreeExiting += () => tree.ProcessFrame -= Refresh;
        Refresh();
    }
}
