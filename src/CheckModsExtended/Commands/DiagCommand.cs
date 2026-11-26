using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to create a diagnostic archive of the logs.
/// </summary>
public sealed class DiagCommand : AsyncCommand<DiagCommand.Settings>
{
    private readonly IDiagnosticService _diagnosticService;
    private readonly RuntimeConfig? _runtimeConfig;

    /// <summary>
    /// Command-line settings for the diagnostic export command.
    /// </summary>
    public sealed class Settings : GlobalSettings
    {
        /// <summary>
        /// Gets or sets an optional output directory or .zip file path to move the exported diagnostic logs to.
        /// </summary>
        [CommandOption("-o|--output <PATH>")]
        [Description("Output directory or zip file path to move the exported diagnostic logs to.")]
        public string? OutputPath { get; init; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiagCommand"/> class.
    /// </summary>
    public DiagCommand(IDiagnosticService diagnosticService, RuntimeConfig? runtimeConfig = null)
    {
        _diagnosticService = diagnosticService;
        _runtimeConfig = runtimeConfig;
    }

    /// <inheritdoc/>
    public override Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        return ExecuteInternalAsync(context, settings, cancellationToken);
    }

    internal async Task<int> ExecuteInternalAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);

        string? zipPath = null;
        try
        {
            var trimmedOutput = string.IsNullOrWhiteSpace(settings.OutputPath) ? null : settings.OutputPath.Trim();
            if (trimmedOutput is not null)
            {
                if (
                    SecurityHelper.ContainsTraversalSegment(trimmedOutput)
                    || trimmedOutput.StartsWith(@"\\", StringComparison.Ordinal)
                    || trimmedOutput.StartsWith("//", StringComparison.Ordinal)
                    || SecurityHelper.GetSafePath(trimmedOutput) is null
                )
                {
                    RenderResult(new DiagCommandResult(false, null, "Invalid output path."), format);
                    return ExitCodes.Error;
                }
            }

            zipPath = await _diagnosticService.ExportLogsAsync(cancellationToken);
            if (zipPath == null)
            {
                RenderResult(
                    new DiagCommandResult(true, null, "Logs directory does not exist, nothing to export."),
                    format,
                    isWarningEmpty: true
                );
                return ExitCodes.Success;
            }

            var finalPath = zipPath;
            if (trimmedOutput is not null)
            {
                var destination = trimmedOutput;
                var isZipFile = destination.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

                if (
                    Directory.Exists(destination)
                    || destination.EndsWith(Path.DirectorySeparatorChar)
                    || destination.EndsWith(Path.AltDirectorySeparatorChar)
                    || !isZipFile
                )
                {
                    Directory.CreateDirectory(destination);
                    finalPath = Path.Combine(destination, Path.GetFileName(zipPath));
                }
                else
                {
                    var parentDir = Path.GetDirectoryName(Path.GetFullPath(destination));
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }
                    finalPath = destination;
                }

                if (
                    !string.Equals(
                        Path.GetFullPath(zipPath),
                        Path.GetFullPath(finalPath),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    File.Move(zipPath, finalPath, overwrite: true);
                }
            }

            RenderResult(new DiagCommandResult(true, finalPath, $"Successfully exported logs to {finalPath}"), format);
            return ExitCodes.Success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!string.IsNullOrWhiteSpace(zipPath) && File.Exists(zipPath))
            {
                try
                {
                    File.Delete(zipPath);
                }
                catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup of orphaned diagnostic archive
                }
            }

            RenderResult(new DiagCommandResult(false, null, $"Failed to export logs: {ex.Message}"), format);
            return ExitCodes.Error;
        }
    }

    private static void RenderResult(DiagCommandResult result, string format, bool isWarningEmpty = false)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                result,
                CheckModsExtendedJsonSerializerContext.Default.DiagCommandResult
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        if (CliOutputFormatter.IsCsv(format))
        {
            CliOutputFormatter.WriteLineRaw("Success,ArchivePath,Message");
            CliOutputFormatter.WriteLineRaw(
                $"{result.Success.ToString().ToLowerInvariant()},{CliOutputFormatter.EscapeCsv(result.ArchivePath)},{CliOutputFormatter.EscapeCsv(result.Message)}"
            );
            return;
        }

        if (isWarningEmpty)
        {
            AnsiConsole.MarkupLine($"[yellow]{result.Message.EscapeMarkup()}[/]");
            return;
        }

        if (result.Success)
        {
            AnsiConsole.MarkupLine($"[green]Successfully exported logs to {result.ArchivePath!.EscapeMarkup()}[/]");
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]{result.Message.EscapeMarkup()}[/]");
        }
    }
}
