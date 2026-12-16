using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Launcher;

namespace STS2Mobile.FullGame;

/// <summary>
/// Game version screen: the installed build against Steam's Stable and Beta branches, with Update or Switch in the dock
/// and Delete as a destructive action.
/// </summary>
public sealed partial class LauncherView
{
    private VBoxContainer _versionFacts = null!;
    private Button _versionUpdate = null!;
    private Button _switchToStable = null!;
    private Button _switchToBeta = null!;
    private Button _askSteamAgain = null!;

    public event Action<VersionAction>? VersionActionRequested;

    private Control[] CreateVersionControls(VBoxContainer page, VBoxContainer actions)
    {
        _versionFacts = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _versionFacts.AddThemeConstantOverride("separation", 26);
        page.AddChild(_versionFacts);

        _versionUpdate = VersionButton(VersionScreen.UpdateLabel, VersionAction.Update);
        _switchToStable = VersionButton(VersionScreen.SwitchToStableLabel, VersionAction.SwitchToStable);
        _switchToBeta = VersionButton(VersionScreen.SwitchToBetaLabel, VersionAction.SwitchToBeta);
        _askSteamAgain = VersionButton(VersionScreen.CheckAgainLabel, VersionAction.CheckAgain);
        foreach (Button button in new[] { _versionUpdate, _switchToStable, _switchToBeta, _askSteamAgain })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            actions.AddChild(button);
            actions.MoveChild(button, _deleteGame.GetIndex());
        }
        return [_versionFacts, _versionUpdate, _switchToStable, _switchToBeta, _askSteamAgain];
    }

    private Button VersionButton(string label, VersionAction action) =>
        MakeSecondaryAction(label, () => VersionActionRequested?.Invoke(action));

    public void ShowVersion(VersionScreen screen)
    {
        _dynamicButtons.Clear();
        FillVersionFacts(screen);
        var visible = new List<Control> { _versionFacts };
        foreach (var choice in screen.Buttons)
        {
            Button button = choice.Action switch
            {
                VersionAction.Update => _versionUpdate,
                VersionAction.SwitchToStable => _switchToStable,
                VersionAction.SwitchToBeta => _switchToBeta,
                VersionAction.CheckAgain => _askSteamAgain,
                _ => _deleteGame,
            };
            button.Text = choice.Label;
            button.ThemeTypeVariation = choice.Danger ? LauncherTheme.DangerButton : choice.Primary ? LauncherTheme.PrimaryButton : "Button";
            visible.Add(button);
        }
        visible.Add(_back);
        if (!_refreshingTheme)
            GD.Print("Version screen: ", string.Join("; ", screen.Facts.Select(fact => fact.Label + " = " + fact.Value)), screen.UpdateAvailable ? "; update available" : "");
        Show(null, "", form: false, navTitle: screen.Heading, visible: visible.ToArray(), logOverride: screen.Status);
        _lastDynamicRebuild = () => ShowVersion(screen);
    }

    private void FillVersionFacts(VersionScreen screen)
    {
        ClearChildren(_versionFacts);

        var statusCard = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        statusCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 32, padY: 26));
        var statusBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        statusBox.AddThemeConstantOverride("separation", 12);
        string statusText = screen.Status;
        if (screen.UpdateAvailable)
        {
            statusBox.AddChild(LauncherControls.Pill("Update available", LauncherTheme.Accent, LauncherTheme.OnAccent));
            if (statusText.StartsWith("Update available: ", StringComparison.Ordinal))
                statusText = statusText["Update available: ".Length..];
        }
        var msg = LauncherTheme.Text(statusText, LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.Ink);
        msg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        msg.AddThemeConstantOverride("line_spacing", 8);
        statusBox.AddChild(msg);
        statusCard.AddChild(statusBox);
        _versionFacts.AddChild(statusCard);

        var installed = screen.Facts.Where(f => !f.Label.StartsWith("Steam's", StringComparison.Ordinal)).ToList();
        var onSteam = screen.Facts.Where(f => f.Label.StartsWith("Steam's", StringComparison.Ordinal)).ToList();

        if (installed.Count > 0) AddFactGroup($"Installed on this {LauncherTheme.DeviceNoun()}", installed);
        if (onSteam.Count > 0) AddFactGroup("Available on Steam", onSteam);
    }

    private void AddFactGroup(string title, List<VersionFact> facts)
    {
        var section = LauncherControls.Section(title, out var rows);
        for (int i = 0; i < facts.Count; i++)
        {
            if (i > 0) rows.AddChild(LauncherControls.InsetDivider(32));
            var fact = facts[i];
            var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            pad.AddThemeConstantOverride("margin_left", 32);
            pad.AddThemeConstantOverride("margin_right", 32);
            pad.AddThemeConstantOverride("margin_top", 22);
            pad.AddThemeConstantOverride("margin_bottom", 22);

            var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 8);
            var top = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            top.AddThemeConstantOverride("separation", 12);
            var lbl = LauncherTheme.Text(DisplayFactLabel(fact.Label), LauncherTheme.BodyStrong, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
            lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            top.AddChild(lbl);
            string displayValue = fact.Value;
            if (displayValue.Contains("tested", StringComparison.OrdinalIgnoreCase))
            {
                bool untested = displayValue.Contains("untested", StringComparison.OrdinalIgnoreCase);
                top.AddChild(LauncherControls.Pill(untested ? "Untested" : "Tested",
                    untested ? LauncherTheme.SurfaceElevated : LauncherTheme.SuccessFill,
                    untested ? LauncherTheme.InkSecondary : LauncherTheme.SuccessText));
                displayValue = StripTestedTag(displayValue);
            }
            col.AddChild(top);
            var val = LauncherTheme.Text(displayValue, LauncherTheme.Figures, LauncherTheme.SmallSize, LauncherTheme.Ink);
            val.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(val);
            pad.AddChild(col);
            rows.AddChild(pad);
        }
        _versionFacts.AddChild(section);
    }

    private static string DisplayFactLabel(string label) => label switch
    {
        "Its Steam build" => "Steam build",
        "Steam's Stable now" => "Stable",
        "Steam's Beta now" => "Beta",
        _ when label.StartsWith("On this ", StringComparison.Ordinal) => "Version",
        _ => label,
    };

    private static string StripTestedTag(string value) => value
        .Replace(", untested", "", StringComparison.OrdinalIgnoreCase)
        .Replace(", tested", "", StringComparison.OrdinalIgnoreCase)
        .Trim();
}
