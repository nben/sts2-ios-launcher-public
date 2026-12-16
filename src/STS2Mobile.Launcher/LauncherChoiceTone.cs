namespace STS2Mobile.Launcher;

/// <summary>Visual and haptic tone of a confirmation screen's primary button.</summary>
public enum LauncherChoiceTone
{
    /// <summary>Safe forward action (solid accent fill).</summary>
    Primary,
    /// <summary>Security consent or irreversible save modification (distinct outlined warning fill).</summary>
    Caution,
    /// <summary>Immediate data or session removal (solid destructive fill).</summary>
    Destructive,
}

/// <summary>Picks the tone of a confirmation's first button from its label.</summary>
public static class LauncherChoiceStyle
{
    public static LauncherChoiceTone Classify(string firstLabel)
    {
        if (firstLabel.StartsWith("Delete", StringComparison.Ordinal) ||
            firstLabel.StartsWith("Sign out", StringComparison.Ordinal))
            return LauncherChoiceTone.Destructive;

        if (firstLabel.StartsWith("Add code mod", StringComparison.Ordinal) ||
            firstLabel.Equals("Allow relay", StringComparison.Ordinal) ||
            firstLabel.Equals(ToolsScreen.ConfirmLabel, StringComparison.Ordinal))
            return LauncherChoiceTone.Caution;

        return LauncherChoiceTone.Primary;
    }
}
