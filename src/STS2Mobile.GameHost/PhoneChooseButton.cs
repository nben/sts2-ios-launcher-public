using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// The Choose button the touch choice passes add beside Skip: the game's own card reward alternative button with "Choose"
/// on it, disabled and dimmed until something is selected. Reached by type name, as the host compiles against a stub that
/// names only what it must.
/// </summary>
internal static class PhoneChooseButton
{
    public const string Name = "PhoneChooseButton";
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Color Dimmed = new(0.5f, 0.5f, 0.5f, 0.7f);
    private static readonly MethodInfo? CreateMethod = typeof(NGame).Assembly
        .GetType("MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardAlternativeButton")
        ?.GetMethod("Create", StaticAll, [typeof(string), typeof(string)]);
    private static readonly Type? Clickable = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl");
    private static readonly MethodInfo? DisableMethod = Clickable?.GetMethod("Disable", InstAll, Type.EmptyTypes);
    private static readonly PropertyInfo? IsEnabledProperty = Clickable?.GetProperty("IsEnabled", InstAll);

    /// <summary>Whether the game still has the button and the members used here.</summary>
    public static bool Available => CreateMethod != null && DisableMethod != null && IsEnabledProperty != null;

    /// <summary>Whether one of the game's clickable controls (Choose, or the game's Skip) is enabled.</summary>
    public static bool IsEnabled(Control button) => IsEnabledProperty!.GetValue(button) is true;

    /// <summary>Adds a disabled, dimmed Choose button under <paramref name="parent"/>; null if the game would not make one.</summary>
    public static Control? Add(Node parent, Action released, bool visible = true)
    {
        if (CreateMethod!.Invoke(null, [Text(), "ui_select"]) is not Control choose) return null;
        choose.Name = Name;
        choose.FocusMode = Control.FocusModeEnum.None;
        choose.Visible = visible;
        parent.AddChild(choose);
        choose.Connect("Released", Callable.From((Control _) => released()));
        DisableMethod!.Invoke(choose, null);
        choose.Modulate = Dimmed;
        return choose;
    }

    /// <summary>Enables Choose at full brightness, or disables and dims it, when it is not that way already.</summary>
    public static void SetEnabled(Control choose, bool on)
    {
        bool enabled = IsEnabled(choose);
        if (on && !enabled)
        {
            // The game's alternative button registers its shortcut again whenever enabled.
            choose.Call("Enable");
            choose.Call("UnregisterHotkeys");
            choose.FocusMode = Control.FocusModeEnum.None;
            if (choose.GetNodeOrNull<Control>("%HotkeyIcon") is { } icon) icon.Modulate = Colors.Transparent;
            choose.Modulate = Colors.White;
        }
        else if (!on && enabled)
        {
            DisableMethod!.Invoke(choose, null);
            choose.Modulate = Dimmed;
        }
    }

    /// <summary>"Choose" in English; in other languages the game's own word for selecting (Settings, Input).</summary>
    private static string Text()
    {
        try
        {
            Type? locManager = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Localization.LocManager");
            object? manager = locManager?.GetProperty("Instance", StaticAll)?.GetValue(null);
            if (manager != null && locManager!.GetProperty("Language", InstAll)?.GetValue(manager) is string language && language != "eng")
            {
                var loc = new LocString("settings_ui", "INPUT_SETTINGS.INPUT_TITLE.select");
                if (typeof(LocString).GetMethod("GetFormattedText", InstAll, Type.EmptyTypes)?.Invoke(loc, null) is string text &&
                    !string.IsNullOrWhiteSpace(text))
                    return text;
            }
        }
        catch (Exception)
        {
            // Fall back to English below.
        }
        return "Choose";
    }
}
