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
    /// <param name="openableUpdateCount">The number of updates whose Forge pages can be opened in a browser.</param>
    /// <param name="canManageIgnoredUpdates">Whether managing ignored updates is available.</param>
    /// <param name="installableUpdateCount">The number of safe updates eligible for automatic installation.</param>
    /// <returns>The selected <see cref="EndOfRunChoice"/>.</returns>
    EndOfRunChoice PromptEndOfRun(
        int openableUpdateCount,
        bool canManageIgnoredUpdates,
        int installableUpdateCount = 0
    );

    /// <summary>
    /// Prompts the user to confirm installing the listed safe mod updates.
    /// </summary>
    /// <param name="targets">The mods queued for installation.</param>
    /// <returns><see langword="true"/> if the user confirms installation; otherwise, <see langword="false"/>.</returns>
    bool PromptConfirmInstallUpdates(IReadOnlyList<Mod> targets);

    /// <summary>
    /// Prompts the user to select a backup archive to restore.
    /// </summary>
    /// <param name="backups">The available backup archives.</param>
    /// <returns>The selected <see cref="ModBackupEntry"/>, or <see langword="null"/> when suppressed or empty.</returns>
    ModBackupEntry? SelectBackupToRestore(IReadOnlyList<ModBackupEntry> backups);

    /// <summary>
    /// Prompts the user to confirm restoring a specific mod backup archive.
    /// </summary>
    /// <param name="backup">The backup archive selected for restoration.</param>
    /// <returns><see langword="true"/> if the user confirms the rollback; otherwise, <see langword="false"/>.</returns>
    bool PromptConfirmRollback(ModBackupEntry backup);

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

    /// <summary>
    /// Prompts the user to confirm clearing local application data.
    /// </summary>
    /// <returns><see langword="true"/> if the user confirms or prompts are suppressed; otherwise, <see langword="false"/>.</returns>
    bool PromptConfirmCleanAppData()
    {
        return true;
    }

    /// <summary>
    /// Prompts the user to select which available mod updates should be installed.
    /// </summary>
    /// <param name="candidates">The candidate mods eligible for installation.</param>
    /// <returns>The list of mods selected by the user, or all candidates when prompts are suppressed.</returns>
    IReadOnlyList<Mod> SelectUpdatesToInstall(IReadOnlyList<Mod> candidates)
    {
        return candidates;
    }
}
