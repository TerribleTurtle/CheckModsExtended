namespace CheckModsExtended.Models;

/// <summary>
/// Contains the results of batch mod matching, including both resolved mods
/// and any low-confidence matches that require user confirmation.
/// </summary>
/// <param name="Mods">The matched mod list.</param>
/// <param name="PendingConfirmations">Low-confidence matches awaiting user confirmation.</param>
public sealed record ModMatchResult(
    IReadOnlyList<Mod> Mods,
    IReadOnlyList<PendingConfirmation> PendingConfirmations
);
