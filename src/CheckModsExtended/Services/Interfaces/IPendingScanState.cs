using System.Collections.Generic;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Holds the state of the last completed scan in-memory, specifically the mods and pending confirmations,
/// so they can be accessed by subsequent API requests (like match confirmation).
/// </summary>
public interface IPendingScanState
{
    /// <summary>
    /// Gets the mods from the last scan.
    /// </summary>
    IReadOnlyList<Mod> Mods { get; }

    /// <summary>
    /// Gets the pending confirmations from the last scan.
    /// </summary>
    IReadOnlyList<PendingConfirmation> PendingConfirmations { get; }

    /// <summary>
    /// Gets the detected SPT version from the last scan, if available.
    /// </summary>
    SemanticVersioning.Version? SptVersion { get; }

    /// <summary>
    /// Gets the misplaced mod report from the last scan, if any.
    /// </summary>
    MisplacedModReport? MisplacedReport { get; }

    /// <summary>
    /// Gets the active Web SPT installation path override set via runtime path switching, if any.
    /// </summary>
    string? ActiveSptPath { get; }

    /// <summary>
    /// Updates the active Web SPT installation path override.
    /// </summary>
    /// <param name="sptPath">The normalized SPT installation path, or null to clear the override.</param>
    void SetActiveSptPath(string? sptPath);

    /// <summary>
    /// Updates the state with new mods and pending confirmations.
    /// </summary>
    /// <param name="mods">The list of mods.</param>
    /// <param name="pendingConfirmations">The list of pending confirmations.</param>
    /// <param name="sptVersion">The optional detected SPT version.</param>
    /// <param name="misplacedReport">The optional misplaced mod report.</param>
    void UpdateState(
        IReadOnlyList<Mod> mods,
        IReadOnlyList<PendingConfirmation> pendingConfirmations,
        SemanticVersioning.Version? sptVersion = null,
        MisplacedModReport? misplacedReport = null
    );

    /// <summary>
    /// Removes a pending confirmation by local GUID.
    /// </summary>
    /// <param name="localGuid">The local GUID of the mod.</param>
    /// <returns>True if removed, false otherwise.</returns>
    bool RemoveConfirmation(string localGuid);

    /// <summary>
    /// Tries to get a pending confirmation by local GUID.
    /// </summary>
    /// <param name="localGuid">The local GUID of the mod.</param>
    /// <param name="confirmation">The pending confirmation if found.</param>
    /// <returns>True if found, false otherwise.</returns>
    bool TryGetConfirmation(string localGuid, out PendingConfirmation? confirmation);

    /// <summary>
    /// Updates a mod in the state.
    /// </summary>
    /// <param name="mod">The updated mod.</param>
    void UpdateMod(Mod mod);
}
