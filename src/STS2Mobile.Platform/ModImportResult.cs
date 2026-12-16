namespace STS2Mobile.Platform;

/// <param name="Ids">The mods the result is about: those installed, or those a question asks about. Empty when refused.</param>
public sealed record ModImportResult(ModImportStatus Status, IReadOnlyList<string> Ids, string Message, string? RelayHost = null);

internal sealed record RelayDecision(string ModId, string Host, bool Allow);
