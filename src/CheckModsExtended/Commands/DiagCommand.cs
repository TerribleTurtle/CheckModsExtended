using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to create a diagnostic archive of the logs.
/// </summary>
public sealed class DiagCommand : AsyncCommand<DiagCommand.Settings>
{
    private readonly IDiagnosticService _diagnosticService;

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
    public DiagCommand(IDiagnosticService diagnosticService)
    {
        _diagnosticService = diagnosticService;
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
        try
        {
            var zipPath = await _diagnosticService.ExportLogsAsync(cancellationToken);
            if (zipPath == null)
            {
                AnsiConsole.MarkupLine("[yellow]Logs directory does not exist, nothing to export.[/]");
                return 0;
            }

            var finalPath = zipPath;
            if (!string.IsNullOrWhiteSpace(settings.OutputPath))
            {
                var destination = settings.OutputPath;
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

            AnsiConsole.MarkupLine($"[green]Successfully exported logs to {finalPath}[/]");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AnsiConsole.MarkupLine($"[red]Failed to export logs: {ex.Message}[/]");
            return ExitCodes.Error;
        }
    }
}
