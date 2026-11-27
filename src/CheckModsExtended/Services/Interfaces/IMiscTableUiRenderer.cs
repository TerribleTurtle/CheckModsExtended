using System.Collections.Generic;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Renders miscellaneous tables like ignored updates and installed mods.
/// </summary>
public interface IMiscTableUiRenderer
{
    /// <summary>
    /// Renders a summary table of low-confidence mod matches awaiting confirmation.
    /// </summary>
    /// <param name="pendingConfirmations">The pending confirmation entries to display.</param>
    void PendingConfirmationsSummary(IReadOnlyList<PendingConfirmation> pendingConfirmations);

    /// <summary>
    /// Renders the table of ignored mod updates with optional filtering and sorting.
    /// </summary>
    /// <param name="ignores">The ignored update entries to display.</param>
    /// <param name="options">Optional filtering, sorting, and limit options.</param>
    void IgnoredUpdatesList(IReadOnlyList<IgnoredUpdate> ignores, ListFilterOptions? options = null);

    /// <summary>
    /// Renders the table of locally installed server and client mods.
    /// </summary>
    /// <param name="serverMods">The installed server mods.</param>
    /// <param name="clientMods">The installed client mods.</param>
    /// <param name="options">Optional filtering, sorting, and limit options.</param>
    void InstalledModsList(
        IReadOnlyList<Mod> serverMods,
        IReadOnlyList<Mod> clientMods,
        ListFilterOptions? options = null
    );
}
