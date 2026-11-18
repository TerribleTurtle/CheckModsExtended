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
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken)
    {
        logger.LogDebug("Scanning and reconciling mods");

        var (serverMods, clientMods) = await ScanAndExcludeMisplacedAsync(
            modScannerService,
            misplacedModAnalyzer,
            context.SptPath!,
            context.MisplacedReport,
            cancellationToken
        );

        if (runtimeConfig is not null && !string.IsNullOrWhiteSpace(runtimeConfig.ComponentFilter))
        {
            if (string.Equals(runtimeConfig.ComponentFilter, "server", StringComparison.OrdinalIgnoreCase))
            {
                clientMods = [];
            }
            else if (string.Equals(runtimeConfig.ComponentFilter, "client", StringComparison.OrdinalIgnoreCase))
            {
                serverMods = [];
            }
        }

        if (serverMods.Count == 0 && clientMods.Count == 0)
        {
            logger.LogInformation("No mods found in SPT installation");
            reporter.NoModsFound();
            context.IsCancelled = true;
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
        reporter.Heading("Reconciling mod components...");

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

        reporter.ReconciliationResults(result);

        context.Mods = result.Mods.ToList();

        if (context.Mods.Count == 0)
        {
            logger.LogInformation("No mods remaining after reconciliation");
            reporter.Warning("No mods remaining after reconciliation.");
            context.IsCancelled = true;
            return;
        }

        logger.LogInformation("Found {ModCount} mods after reconciliation", context.Mods.Count);
    }

    internal static async Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAndExcludeMisplacedAsync(
        IModScannerService modScannerService,
        IMisplacedModAnalyzerService misplacedModAnalyzer,
        string sptPath,
        MisplacedModReport? misplacedReport,
        CancellationToken cancellationToken
    )
    {
        var (serverMods, clientMods) = await modScannerService.ScanAllModsAsync(sptPath, cancellationToken);
        if (misplacedReport is not null && misplacedReport.Any)
        {
            serverMods = misplacedModAnalyzer.ExcludeMisplacedMods(serverMods, misplacedReport);
            clientMods = misplacedModAnalyzer.ExcludeMisplacedMods(clientMods, misplacedReport);
        }

        return (serverMods, clientMods);
    }
}
