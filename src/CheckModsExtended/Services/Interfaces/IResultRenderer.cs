using System.Collections.Generic;
using CheckModsExtended.Models;
using SemanticVersioning;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Handles rendering complex result tables and lists.
/// </summary>
public interface IResultRenderer
{
    /// <summary>
    /// Renders SPT version compatibility results for the scanned mods.
    /// </summary>
    /// <param name="mods">The mods to evaluate and render.</param>
    /// <param name="sptVersion">The active SPT version.</param>
    void VersionCompatibilityResults(List<Mod> mods, SemanticVersioning.Version sptVersion);

    /// <summary>
    /// Renders warnings for mods that encountered load or metadata extraction issues.
    /// </summary>
    /// <param name="modsWithWarnings">The mods containing load warnings.</param>
    void LoadingWarnings(List<Mod> modsWithWarnings);

    /// <summary>
    /// Renders client/server mod reconciliation results.
    /// </summary>
    /// <param name="result">The reconciliation result to display.</param>
    void ReconciliationResults(ModReconciliationResult result);

    /// <summary>
    /// Renders a report of misplaced or cross-installed mods.
    /// </summary>
    /// <param name="report">The misplaced mod report.</param>
    void MisplacedMods(MisplacedModReport report);

    /// <summary>
    /// Renders the list of mods that could not be matched on the Forge API.
    /// </summary>
    /// <param name="mods">The unverified mods.</param>
    void UnverifiedMods(List<Mod> mods);

    /// <summary>
    /// Renders missing dependencies, conflicts, and dependency warnings.
    /// </summary>
    /// <param name="result">The dependency analysis result.</param>
    void DependencyResults(DependencyAnalysisResult result);

    /// <summary>
    /// Renders the main mod version and update status table.
    /// </summary>
    /// <param name="mods">The scanned and enriched mods.</param>
    void VersionTable(List<Mod> mods);

    /// <summary>
    /// Renders a summary table of low-confidence mod matches awaiting confirmation.
    /// </summary>
    /// <param name="pendingConfirmations">The pending confirmation entries.</param>
    void PendingConfirmationsSummary(IReadOnlyList<PendingConfirmation> pendingConfirmations);

    /// <summary>
    /// Renders the table of ignored updates.
    /// </summary>
    /// <param name="ignores">The ignored update entries.</param>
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
