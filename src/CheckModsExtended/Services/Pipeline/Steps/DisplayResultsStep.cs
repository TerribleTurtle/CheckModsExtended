using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services.Pipeline.Steps;

/// <summary>
/// Workflow step that displays the final results.
/// </summary>
public sealed class DisplayResultsStep(
    IResultRenderer reporter,
    ILogger<DisplayResultsStep> logger,
    RuntimeConfig runtimeConfig
) : IWorkflowStep
{
    /// <inheritdoc />
    public Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        if (runtimeConfig.SuppressPipelineOutput)
        {
            return Task.CompletedTask;
        }

        logger.LogDebug("Displaying results");

        if (runtimeConfig.Format.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            var json = JsonSerializer.Serialize(
                context.Mods,
                CheckModsExtendedJsonSerializerContext.Default.IReadOnlyListMod
            );
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine(json);
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (runtimeConfig.Format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine("Name,Status,InstalledVersion,LatestVersion,IsClientMod,IsServerMod,ApiModId");
            foreach (var mod in context.Mods)
            {
                var isConfirmedMatch = mod.IsMatched;
                var name = isConfirmedMatch ? mod.DisplayName : mod.Local.LocalName;
                var status =
                    mod.Status == Models.ModStatus.NeedsConfirmation
                        ? nameof(Models.ModStatus.NeedsConfirmation)
                        : mod.Update.UpdateStatus.ToString();
                var isClientMod = !mod.Local.IsServerMod || !string.IsNullOrWhiteSpace(mod.Local.PairedComponentPath);
                var isServerMod = mod.Local.IsServerMod || !string.IsNullOrWhiteSpace(mod.Local.PairedComponentPath);
                var apiModId = isConfirmedMatch ? (mod.Api.ApiModId?.ToString() ?? string.Empty) : string.Empty;
                var latestVersion = isConfirmedMatch ? (mod.Update.LatestVersion ?? string.Empty) : string.Empty;

                Console.WriteLine(
                    $"{CsvFormatter.Escape(name)},{CsvFormatter.Escape(status)},{CsvFormatter.Escape(mod.Local.LocalVersion)},{CsvFormatter.Escape(latestVersion)},{isClientMod},{isServerMod},{apiModId}"
                );
            }
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else
        {
            reporter.VersionTable(context.Mods);
        }

        logger.LogInformation("Mod check workflow completed successfully");

        return Task.CompletedTask;
    }
}
