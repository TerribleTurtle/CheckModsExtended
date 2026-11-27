using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Handles interactive prompts with the user.
/// </summary>
public interface IUserPromptService
{
    /// <summary>
    /// Prompts the user to decide whether to download and merge the remote community ignore list.
    /// </summary>
    /// <returns><see langword="true"/> if the user opts in; otherwise, <see langword="false"/>.</returns>
    bool PromptFetchRemoteIgnores();

    /// <summary>
    /// Prompts the user for an end-of-run action after scan results are displayed.
    /// </summary>
    /// <param name="openableUpdateCount">The number of updates that can be opened in a browser.</param>
    /// <param name="canManageIgnoredUpdates">Whether managing ignored updates is available.</param>
    /// <returns>The selected <see cref="EndOfRunChoice"/>.</returns>
    EndOfRunChoice PromptEndOfRun(int openableUpdateCount, bool canManageIgnoredUpdates);

    /// <summary>
    /// Prompts the user to select which available mod updates should be ignored.
    /// </summary>
    /// <param name="candidates">The candidate mods eligible for ignoring.</param>
    /// <param name="preIgnoredApiModIds">The Forge API mod IDs already ignored.</param>
    /// <returns>The list of mods selected by the user.</returns>
    IReadOnlyList<Mod> SelectUpdatesToIgnore(IReadOnlyList<Mod> candidates, ISet<int> preIgnoredApiModIds);

    /// <summary>
    /// Prompts the user to confirm opening a report for newly ignored false-positive updates.
    /// </summary>
    /// <returns><see langword="true"/> if the user wants to open the report; otherwise, <see langword="false"/>.</returns>
    bool PromptReportIgnores();

    /// <summary>
    /// Prompts the user to confirm or reject a low-confidence Forge API match for a local mod.
    /// </summary>
    /// <param name="confirmation">The pending confirmation details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the user confirms the match; otherwise, <see langword="false"/>.</returns>
    Task<bool> PromptForConfirmationAsync(
        PendingConfirmation confirmation,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Prompts the user to decide whether to load results from a cached scan snapshot.
    /// </summary>
    /// <param name="cacheTime">The UTC timestamp when the cache was written.</param>
    /// <returns><see langword="true"/> to load from cache; otherwise, <see langword="false"/>.</returns>
    bool PromptLoadFromCache(System.DateTimeOffset cacheTime);
}
