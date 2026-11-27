using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using OneOf;
using OneOf.Types;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Service responsible for creating, listing, restoring, and pruning mod backups.
/// </summary>
public interface IModBackupService
{
    /// <summary>
    /// Creates a zip backup of the specified relative files under the SPT installation path,
    /// embeds a manifest, prunes older backups beyond 3 for this mod, and records backup metadata.
    /// </summary>
    /// <param name="mod">The mod being backed up.</param>
    /// <param name="sptPath">The root directory of the SPT installation.</param>
    /// <param name="relativePathsToBackup">List of relative file paths within the SPT installation to include.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A <see cref="OneOf{T0, T1}"/> containing:
    /// <list type="bullet">
    ///   <item><see cref="ModBackupEntry"/> on successful backup creation.</item>
    ///   <item><see cref="BackupRestoreError"/> if an error occurs during backup creation or compression.</item>
    /// </list>
    /// </returns>
    Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
        Mod mod,
        string sptPath,
        IReadOnlyList<string> relativePathsToBackup,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Retrieves all available mod backups, optionally filtered by Forge API mod ID or mod name.
    /// </summary>
    /// <param name="modIdOrName">Optional filter specifying an API mod ID or mod name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A collection of backup entries matching the criteria, ordered newest first.</returns>
    Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
        string? modIdOrName = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Retrieves available mod backups scoped to an SPT installation path (while retaining legacy pathless entries).
    /// </summary>
    /// <param name="modIdOrName">Optional filter specifying an API mod ID or mod name.</param>
    /// <param name="sptPath">Optional SPT installation root path to scope backups to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A collection of backup entries matching the criteria, ordered newest first.</returns>
    Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
        string? modIdOrName,
        string? sptPath,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Restores a mod from its backup archive into the specified SPT installation path.
    /// </summary>
    /// <param name="backup">The backup entry describing the archive to restore.</param>
    /// <param name="sptPath">The root directory of the SPT installation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A <see cref="OneOf{T0, T1}"/> containing:
    /// <list type="bullet">
    ///   <item><see cref="Success"/> on successful restoration.</item>
    ///   <item><see cref="BackupRestoreError"/> if the archive is missing or restoration fails.</item>
    /// </list>
    /// </returns>
    Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
        ModBackupEntry backup,
        string sptPath,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Collects relative paths under the SPT installation directory for all files belonging to the specified mod.
    /// </summary>
    /// <param name="mod">The mod whose files to collect.</param>
    /// <param name="sptPath">The SPT installation directory path.</param>
    /// <returns>A read-only collection of relative paths under <paramref name="sptPath"/>.</returns>
    IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath);
}
