using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services.Pipeline.Steps;

/// <summary>
/// Workflow step that matches mods with the Forge API.
/// </summary>
public sealed class MatchModsWithApiStep(
    IModMatchingService modMatchingService,
    IModCheckReporter reporter,
    RuntimeConfig runtimeConfig,
    IConfirmedMatchStore confirmedMatchStore,
    ILogger<MatchModsWithApiStep> logger
) : IWorkflowStep
{
    /// <inheritdoc />
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        if (context.SptVersion == null)
        {
            throw new InvalidOperationException("SptVersion must be set before executing MatchModsWithApiStep.");
        }
        logger.LogDebug("Matching mods with Forge API");
        reporter.Blank();
        var heading = $"Verifying Forge records for {context.Mods.Count} mods...";
        reporter.Heading(heading, WebScanPhase.Verifying);

        var matchResult = await reporter.RunForgeQueryProgressAsync(
            context.Mods.Count,
            setValue =>
                modMatchingService.MatchModsAsync(
                    context.Mods,
                    context.SptVersion!,
                    new Progress<int>(current => setValue(current)),
                    cancellationToken
                ),
            WebScanPhase.Verifying,
            heading,
            cancellationToken
        );

        var mods = matchResult.Mods.ToList();
        var pendingConfirmations = matchResult.PendingConfirmations.ToList();

        if (
            !runtimeConfig.SuppressPipelineOutput
            && !runtimeConfig.IsHeadless
            && !CliOutputFormatter.IsStructured(runtimeConfig.Format)
            && reporter.IsInteractive
            && pendingConfirmations.Count > 0
        )
        {
            await HandlePendingConfirmationsAsync(pendingConfirmations, mods, cancellationToken);
            pendingConfirmations = [];
        }

        reporter.Success("Forge verification complete!");
        reporter.Blank();

        reporter.UnverifiedMods(mods);
        reporter.Rule();

        context.Mods = mods;
        context.PendingConfirmations = pendingConfirmations;
    }

    private async Task HandlePendingConfirmationsAsync(
        List<PendingConfirmation> pendingConfirmations,
        List<Mod> orderedResults,
        CancellationToken cancellationToken
    )
    {
        reporter.PendingConfirmationsSummary(pendingConfirmations);

        foreach (var pending in pendingConfirmations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isMatch = await reporter.PromptForConfirmationAsync(pending, cancellationToken);

            var resultIndex = pending.ResultIndex;
            if (resultIndex >= 0 && resultIndex < orderedResults.Count)
            {
                if (isMatch)
                {
                    orderedResults[resultIndex] = orderedResults[resultIndex].WithApiMatch(pending.ApiMatch);
                    await confirmedMatchStore.SaveConfirmationAsync(
                        pending.OriginalMod.Local.Guid,
                        pending.ApiMatch.Id,
                        cancellationToken
                    );
                }
                else
                {
                    orderedResults[resultIndex] = orderedResults[resultIndex].MarkUnmatched();
                }
            }
        }

        reporter.Blank();
    }
}
