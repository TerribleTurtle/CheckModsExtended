using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;
using SemanticVersioning;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Services;

/// <summary>
/// Orchestrates the process of checking for SPT and CheckModsExtended updates,
/// and applying user update suppressions.
/// </summary>
/// <param name="sptInstallationService">The SPT installation service.</param>
/// <param name="updateCheckService">The update check service.</param>
/// <param name="ignoredUpdateStore">The ignored update store.</param>
/// <param name="reporter">The mod check reporter.</param>
public sealed class UpdateOrchestrationService(
    ISptInstallationService sptInstallationService,
    IUpdateCheckService updateCheckService,
    IIgnoredUpdateStore ignoredUpdateStore,
    IModCheckReporter reporter
) : IUpdateOrchestrationService
{
    /// <inheritdoc />
    public async Task CheckForSptUpdatesAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        reporter.Blank();
        reporter.Status("Checking for SPT updates...");

        var availableUpdates = await sptInstallationService.CheckForSptUpdatesAsync(currentVersion, cancellationToken);

        if (availableUpdates.Count == 0)
        {
            reporter.Success("You are running the latest version of SPT!");
            return;
        }

        // Show only the latest available update
        reporter.SptUpdateAvailable(availableUpdates[0]);
    }

    /// <inheritdoc />
    public async Task CheckForCheckModsExtendedUpdateAsync(CancellationToken cancellationToken = default)
    {
        reporter.Heading("Checking for CheckModsExtended updates...", WebScanPhase.CheckingAppUpdate);

        var result = await updateCheckService.CheckAsync(cancellationToken);
        reporter.CheckModsExtendedUpdate(result);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Mod>> ApplyIgnoredUpdatesAsync(
        IEnumerable<Mod> mods,
        CancellationToken cancellationToken = default
    )
    {
        var modsList = mods.ToList();
        var updatedMods = new List<Mod>();
        foreach (var mod in modsList)
        {
            var updatedMod = mod;
            if (mod.Update.UpdateStatus == UpdateStatus.UpdateAvailable)
            {
                var ignoredUpdate = await ignoredUpdateStore.GetIgnoredUpdateAsync(mod, cancellationToken);
                if (ignoredUpdate is not null)
                {
                    updatedMod = updatedMod.WithUpdateSuppressed(true, ignoredUpdate.Source);
                }
            }
            updatedMods.Add(updatedMod);
        }
        return updatedMods;
    }
}
