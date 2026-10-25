using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Options controlling mod update installation behavior.
/// </summary>
/// <param name="ComponentFilter">Filter indicating which components to install: "all", "server", or "client".</param>
/// <param name="DryRun">If true, calculates planned file actions and configuration diffs without writing changes to disk.</param>
/// <param name="KeepExtraFiles">If true, suppresses deletion of existing non-config files in target directories.</param>
/// <param name="CreateBackup">If true, creates a zip backup before modifying installation files to enable rollback on failure.</param>
public sealed record ModInstallOptions(
    string ComponentFilter = "all",
    bool DryRun = false,
    bool KeepExtraFiles = false,
    bool CreateBackup = true
);

/// <summary>
/// Service responsible for downloading, extracting, verifying, and deploying mod updates.
/// </summary>
public interface IModInstallerService
{
    /// <summary>
    /// Installs an update for the specified mod into the target SPT installation.
    /// </summary>
    /// <param name="mod">The mod to update.</param>
    /// <param name="sptPath">The root directory of the SPT installation.</param>
    /// <param name="options">Options controlling installation behavior.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="ModInstallResult"/> describing the outcome of the installation.</returns>
    Task<ModInstallResult> InstallModUpdateAsync(
        Mod mod,
        string sptPath,
        ModInstallOptions options,
        CancellationToken cancellationToken = default
    );
}
