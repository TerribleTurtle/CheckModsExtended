using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services.Pipeline.Steps;

/// <summary>
/// Workflow step that checks mod dependencies.
/// </summary>
public sealed class CheckModDependenciesStep(
    IModDependencyService modDependencyService,
    IModCheckReporter reporter,
    ILogger<CheckModDependenciesStep> logger
) : IWorkflowStep
{
    /// <inheritdoc />
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        logger.LogDebug("Checking mod dependencies");

        if (!context.Mods.Any(m => m.IsMatched))
        {
            return;
        }

        reporter.Blank();

        var installedGuids = context
            .Mods.SelectMany(m => new[] { m.Local.Guid }.Concat(m.Local.AlternateGuids))
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var matchedCount = context.Mods.Count(m => m.IsMatched && m.Api.ApiModId.HasValue);

        var updatableCount = context
            .Mods.Where(m =>
                m.IsMatched
                && m.Api.ApiModId.HasValue
                && m.HasUpdateCandidate()
                && !string.IsNullOrWhiteSpace(m.Update.CompatibleVersionString ?? m.Update.LatestVersion)
            )
            .Select(m => m.Api.ApiModId!.Value)
            .Distinct()
            .Count();

        var heading = $"Checking mod dependencies for {matchedCount} mods...";
        reporter.Heading(heading, WebScanPhase.Dependencies);

        var (updatedMods, result) = await reporter.RunForgeQueryProgressAsync(
            matchedCount + updatableCount,
            setValue =>
                modDependencyService.AnalyzeDependenciesAsync(
                    context.Mods,
                    installedGuids,
                    new Progress<int>(current => setValue(current)),
                    context.SptVersion,
                    cancellationToken
                ),
            WebScanPhase.Dependencies,
            heading,
            cancellationToken
        );

        reporter.DependencyResults(result);
        context.DependencyAnalysis = result;
        context.Mods = updatedMods.ToList();
    }
}
