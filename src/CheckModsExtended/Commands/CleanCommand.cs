using System;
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
/// Command to clean the application data directory.
/// </summary>
public sealed class CleanCommand : AsyncCommand<GlobalSettings>
{
    private readonly IMaintenanceService _maintenanceService;
    private readonly RuntimeConfig? _runtimeConfig;
    private readonly IUserPromptService? _promptService;

    internal Func<bool>? ConfirmPromptOverride { get; init; }

    internal Func<bool> IsConsoleRedirected { get; set; } =
        static () => Console.IsInputRedirected || Console.IsOutputRedirected;

    /// <summary>
    /// Initializes a new instance of the <see cref="CleanCommand"/> class.
    /// </summary>
    /// <param name="maintenanceService">The maintenance service performing app data cleanup.</param>
    /// <param name="runtimeConfig">The optional runtime configuration.</param>
    /// <param name="promptService">The optional interactive prompt service.</param>
    public CleanCommand(
        IMaintenanceService maintenanceService,
        RuntimeConfig? runtimeConfig = null,
        IUserPromptService? promptService = null
    )
    {
        _maintenanceService = maintenanceService;
        _runtimeConfig = runtimeConfig;
        _promptService = promptService;
    }

    /// <inheritdoc/>
    public override Task<int> ExecuteAsync(
        CommandContext context,
        GlobalSettings settings,
        CancellationToken cancellationToken
    )
    {
        return ExecuteInternalAsync(context, settings, cancellationToken);
    }

    internal async Task<int> ExecuteInternalAsync(
        CommandContext context,
        GlobalSettings settings,
        CancellationToken cancellationToken
    )
    {
        var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);
        var shouldPrompt =
            !settings.NoPrompt
            && !CliOutputFormatter.IsStructured(format)
            && (
                ConfirmPromptOverride is not null
                || (
                    (_runtimeConfig is not null && !_runtimeConfig.IsHeadless && !IsConsoleRedirected())
                    || (_promptService is not null && !IsConsoleRedirected())
                )
            );

        if (shouldPrompt)
        {
            bool confirmed;
            if (ConfirmPromptOverride is not null)
            {
                confirmed = ConfirmPromptOverride();
            }
            else if (_promptService is not null)
            {
                confirmed = _promptService.PromptConfirmCleanAppData();
            }
            else
            {
                confirmed = new Services.UI.InteractivePromptService(
                    _runtimeConfig ?? new RuntimeConfig()
                ).PromptConfirmCleanAppData();
            }

            if (!confirmed)
            {
                RenderResult(new CleanCommandResult(false, true, "Clean cancelled."), format);
                return ExitCodes.Success;
            }
        }

        var cleaned = await _maintenanceService.CleanAppDataAsync(cancellationToken);
        var message = cleaned
            ? "Successfully cleared app data directory."
            : "App data directory does not exist, nothing to clean.";
        RenderResult(new CleanCommandResult(cleaned, false, message), format);

        return ExitCodes.Success;
    }

    private static void RenderResult(CleanCommandResult result, string format)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                result,
                CheckModsExtendedJsonSerializerContext.Default.CleanCommandResult
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        if (CliOutputFormatter.IsCsv(format))
        {
            CliOutputFormatter.WriteLineRaw("Cleaned,Cancelled,Message");
            CliOutputFormatter.WriteLineRaw(
                $"{result.Cleaned.ToString().ToLowerInvariant()},{result.Cancelled.ToString().ToLowerInvariant()},{CsvFormatter.Escape(result.Message)}"
            );
            return;
        }

        if (result.Cancelled)
        {
            AnsiConsole.MarkupLine("[yellow]Clean cancelled.[/]");
            return;
        }

        if (result.Cleaned)
        {
            AnsiConsole.MarkupLine("[green]Successfully cleared app data directory.[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("[yellow]App data directory does not exist, nothing to clean.[/]");
        }
    }
}
