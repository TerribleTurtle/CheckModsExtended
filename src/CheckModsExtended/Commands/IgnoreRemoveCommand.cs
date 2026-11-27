using System;
using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to remove a mod from the ignored updates list.
/// </summary>
public sealed class IgnoreRemoveCommand : AsyncCommand<IgnoreRemoveCommand.Settings>
{
    private readonly IIgnoreService _ignoreService;
    private readonly IModCheckReporter _reporter;
    private readonly RuntimeConfig? _runtimeConfig;

    /// <summary>
    /// Settings for the ignore remove command.
    /// </summary>
    public sealed class Settings : GlobalSettings
    {
        /// <summary>
        /// Gets or sets the Forge API ID of the mod whose ignore entries should be removed.
        /// </summary>
        [CommandArgument(0, "<ApiModId>")]
        [Description("The Forge API ID of the mod to remove from the ignore list.")]
        public int ApiModId { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="IgnoreRemoveCommand"/> class.
    /// </summary>
    /// <param name="ignoreService">The ignore service.</param>
    /// <param name="reporter">The reporter.</param>
    /// <param name="runtimeConfig">Optional runtime configuration.</param>
    public IgnoreRemoveCommand(
        IIgnoreService ignoreService,
        IModCheckReporter reporter,
        RuntimeConfig? runtimeConfig = null
    )
    {
        _ignoreService = ignoreService;
        _reporter = reporter;
        _runtimeConfig = runtimeConfig;
    }

    /// <summary>
    /// Executes the ignore remove command asynchronously.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The command settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous execution operation. The task result contains the exit code.</returns>
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        var removedCount = await _ignoreService.RemoveIgnoreAsync(settings.ApiModId, cancellationToken);
        var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);

        if (CliOutputFormatter.IsStructured(format))
        {
            var message =
                removedCount == 0
                    ? $"No ignored updates found for API Mod ID {settings.ApiModId}."
                    : $"Successfully removed {removedCount} ignored update(s) for API Mod ID {settings.ApiModId}.";
            RenderStructured(new IgnoreRemoveCommandResult(settings.ApiModId, removedCount, message), format);
            return ExitCodes.Success;
        }

        if (removedCount == 0)
        {
            _reporter.IgnoreRemoveNotFound(settings.ApiModId);
            return ExitCodes.Success;
        }

        _reporter.IgnoreRemoveSuccess(removedCount, settings.ApiModId);
        return ExitCodes.Success;
    }

    private static void RenderStructured(IgnoreRemoveCommandResult result, string format)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                result,
                CheckModsExtendedJsonSerializerContext.Default.IgnoreRemoveCommandResult
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        CliOutputFormatter.WriteLineRaw("ApiModId,RemovedCount,Message");
        CliOutputFormatter.WriteLineRaw(
            $"{result.ApiModId},{result.RemovedCount},{CsvFormatter.Escape(result.Message)}"
        );
    }
}
