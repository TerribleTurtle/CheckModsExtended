using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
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
    public Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken)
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
                var isClientMod = !mod.Local.IsServerMod;
                var isServerMod = mod.Local.IsServerMod;
                var apiModId = mod.Api.ApiModId?.ToString() ?? string.Empty;
                var latestVersion = mod.Update.LatestVersion ?? string.Empty;

                Console.WriteLine(
                    $"{EscapeCsv(mod.DisplayName)},{EscapeCsv(mod.Update.UpdateStatus.ToString())},{EscapeCsv(mod.Local.LocalVersion)},{EscapeCsv(latestVersion)},{isClientMod},{isServerMod},{apiModId}"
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

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }
}
