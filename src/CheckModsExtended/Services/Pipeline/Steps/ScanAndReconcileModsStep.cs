using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services.Pipeline.Steps;

/// <summary>
/// Workflow step that scans and reconciles mods.
/// </summary>
public sealed class ScanAndReconcileModsStep(
    IModScannerService modScannerService,
    IModResolutionService modResolutionService,
    IModReconciliationService modReconciliationService,
    IModCheckReporter reporter,
    ILogger<ScanAndReconcileModsStep> logger,
    IMisplacedModAnalyzerService misplacedModAnalyzer,
    RuntimeConfig? runtimeConfig = null
) : IWorkflowStep
{
    /// <inheritdoc />
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        logger.LogDebug("Scanning and reconciling mods");

        var (serverMods, clientMods) = await misplacedModAnalyzer.ScanAndExcludeMisplacedAsync(
            modScannerService,
            context.SptPath!,
            context.MisplacedReport,
            cancellationToken
        );

        if (serverMods.Count == 0 && clientMods.Count == 0)
        {
            logger.LogInformation("No mods found in SPT installation");
            reporter.NoModsFound();
            context.Mods = [];
            context.NoModsFound = true;
            return;
        }

        reporter.Success($"Loaded {serverMods.Count} server mods and {clientMods.Count} client mods.");

        var modsWithWarnings = serverMods.Concat(clientMods).Where(m => m.HasWarnings).ToList();
        if (modsWithWarnings.Count > 0)
        {
            modsWithWarnings = (
                await modResolutionService.FetchSourceCodeUrlsForModsAsync(
                    modsWithWarnings,
                    context.SptVersion!,
                    cancellationToken
                )
            ).ToList();
        }

        reporter.LoadingWarnings(modsWithWarnings);

        reporter.Blank();
        reporter.Rule();
        reporter.Blank();
        reporter.Heading("Reconciling mod components...", WebScanPhase.Reconciling);

        var result = modReconciliationService.ReconcileMods(serverMods, clientMods);

        var pairsWithNotes = result.ReconciledPairs.Where(p => p.Notes.Count > 0).ToList();
        if (pairsWithNotes.Count > 0)
        {
            var (updatedPairs, _) = await modResolutionService.FetchSourceCodeUrlsForPairedModsAsync(
                pairsWithNotes,
                context.SptVersion!,
                cancellationToken
            );

            var newPairs = result.ReconciledPairs.ToList();
            foreach (var updatedPair in updatedPairs)
            {
                var idx = newPairs.FindIndex(p =>
                    (
                        !string.IsNullOrWhiteSpace(p.ServerMod?.Local.FilePath)
                        && !string.IsNullOrWhiteSpace(p.ClientMod?.Local.FilePath)
                        && string.Equals(
                            p.ServerMod.Local.FilePath,
                            updatedPair.ServerMod?.Local.FilePath,
                            StringComparison.OrdinalIgnoreCase
                        )
                        && string.Equals(
                            p.ClientMod.Local.FilePath,
                            updatedPair.ClientMod?.Local.FilePath,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    || string.Equals(
                        p.SelectedMod.Local.Guid,
                        updatedPair.SelectedMod.Local.Guid,
                        StringComparison.OrdinalIgnoreCase
                    )
                );
                if (idx >= 0)
                {
                    newPairs[idx] = updatedPair;
                }
            }
            result = new ModReconciliationResult
            {
                Mods = newPairs
                    .Select(p => p.SelectedMod)
                    .Concat(result.UnmatchedServerMods)
                    .Concat(result.UnmatchedClientMods)
                    .ToList(),
                ReconciledPairs = newPairs,
                UnmatchedServerMods = result.UnmatchedServerMods,
                UnmatchedClientMods = result.UnmatchedClientMods,
            };
        }

        result = ApplyComponentFilter(result, runtimeConfig?.ComponentFilter);

        reporter.ReconciliationResults(result);

        context.Mods = result.Mods.ToList();

        if (context.Mods.Count == 0)
        {
            logger.LogInformation("No mods remaining after reconciliation");
            reporter.Warning("No mods remaining after reconciliation.");
            context.NoModsFound = true;
            return;
        }

        logger.LogInformation("Found {ModCount} mods after reconciliation", context.Mods.Count);
    }

    private static ModReconciliationResult ApplyComponentFilter(ModReconciliationResult result, string? componentFilter)
    {
        if (
            string.IsNullOrWhiteSpace(componentFilter)
            || string.Equals(componentFilter, "all", StringComparison.OrdinalIgnoreCase)
        )
        {
            return result;
        }

        if (string.Equals(componentFilter, "server", StringComparison.OrdinalIgnoreCase))
        {
            return new ModReconciliationResult
            {
                Mods = result
                    .Mods.Where(m => m.Local.IsServerMod || !string.IsNullOrWhiteSpace(m.Local.PairedComponentPath))
                    .ToList(),
                ReconciledPairs = result.ReconciledPairs,
                UnmatchedServerMods = result.UnmatchedServerMods,
                UnmatchedClientMods = [],
            };
        }

        if (string.Equals(componentFilter, "client", StringComparison.OrdinalIgnoreCase))
        {
            return new ModReconciliationResult
            {
                Mods = result
                    .Mods.Where(m => !m.Local.IsServerMod || !string.IsNullOrWhiteSpace(m.Local.PairedComponentPath))
                    .ToList(),
                ReconciledPairs = result.ReconciledPairs,
                UnmatchedServerMods = [],
                UnmatchedClientMods = result.UnmatchedClientMods,
            };
        }

        return result;
    }
}
