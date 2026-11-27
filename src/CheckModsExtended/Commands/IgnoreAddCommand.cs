using System.ComponentModel;
using System.Linq;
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
/// Command to manually add a mod to the ignored updates list.
/// </summary>
public sealed class IgnoreAddCommand : AsyncCommand<IgnoreAddCommand.Settings>
{
    private readonly IIgnoreService _ignoreService;
    private readonly IModCheckReporter _reporter;
    private readonly RuntimeConfig? _runtimeConfig;

    /// <summary>
    /// Settings for the ignore add command.
    /// </summary>
    public sealed class Settings : GlobalSettings
    {
        /// <summary>
        /// Gets or sets the Forge API ID of the mod to ignore.
        /// </summary>
        [CommandArgument(0, "<ApiModId>")]
        [Description("The Forge API ID of the mod.")]
        public int ApiModId { get; set; }

        /// <summary>
        /// Gets or sets the locally installed version string of the mod.
        /// </summary>
        [CommandArgument(1, "<LocalVersion>")]
        [Description("Your locally installed version.")]
        public string LocalVersion { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the remote latest version string to ignore.
        /// </summary>
        [CommandArgument(2, "<LatestVersion>")]
        [Description("The remote version to ignore.")]
        public string LatestVersion { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets an optional display name for the mod.
        /// </summary>
        [CommandOption("-n|--name <NAME>")]
        [Description("Optional display name of the mod.")]
        public string? Name { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="IgnoreAddCommand"/> class.
    /// </summary>
    /// <param name="ignoreService">The ignore service.</param>
    /// <param name="reporter">The reporter.</param>
    /// <param name="runtimeConfig">Optional runtime configuration.</param>
    public IgnoreAddCommand(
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
    /// Executes the ignore add command asynchronously.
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
        var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);

        if (
            settings.ApiModId <= 0
            || string.IsNullOrWhiteSpace(settings.LocalVersion)
            || string.IsNullOrWhiteSpace(settings.LatestVersion)
        )
        {
            const string validationMessage =
                "Invalid ignore entry: ApiModId must be greater than 0 and both versions must be non-empty.";
            if (CliOutputFormatter.IsStructured(format))
            {
                RenderStructured(
                    new IgnoreAddCommandResult(
                        settings.ApiModId,
                        string.IsNullOrWhiteSpace(settings.Name) ? null : settings.Name.Trim(),
                        settings.LocalVersion,
                        settings.LatestVersion,
                        false,
                        false,
                        validationMessage
                    ),
                    format
                );
            }
            else
            {
                _reporter.Error(validationMessage);
            }

            return ExitCodes.Error;
        }

        var localVersion = settings.LocalVersion.Trim();
        var latestVersion = settings.LatestVersion.Trim();
        var added = await _ignoreService.AddIgnoreAsync(
            settings.ApiModId,
            localVersion,
            latestVersion,
            settings.Name,
            null,
            cancellationToken
        );

        if (CliOutputFormatter.IsStructured(format))
        {
            var resolvedName = string.IsNullOrWhiteSpace(settings.Name) ? null : settings.Name.Trim();
            if (resolvedName is null)
            {
                var ignores = await _ignoreService.GetIgnoresAsync(cancellationToken);
                resolvedName = ignores
                    .FirstOrDefault(i => i.ApiModId == settings.ApiModId && !string.IsNullOrWhiteSpace(i.Name))
                    ?.Name;
            }

            var message = added
                ? $"Successfully ignored update for API Mod ID {settings.ApiModId} ({localVersion} -> {latestVersion})."
                : $"Update is already ignored (ID: {settings.ApiModId}, {localVersion} -> {latestVersion}).";
            var result = new IgnoreAddCommandResult(
                settings.ApiModId,
                resolvedName,
                localVersion,
                latestVersion,
                added,
                !added,
                message
            );
            RenderStructured(result, format);
            return ExitCodes.Success;
        }

        if (!added)
        {
            _reporter.IgnoreAddAlreadyIgnored(settings.ApiModId, localVersion, latestVersion);
            return ExitCodes.Success;
        }

        _reporter.IgnoreAddSuccess(settings.ApiModId, localVersion, latestVersion);
        return ExitCodes.Success;
    }

    private static void RenderStructured(IgnoreAddCommandResult result, string format)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                result,
                CheckModsExtendedJsonSerializerContext.Default.IgnoreAddCommandResult
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        CliOutputFormatter.WriteLineRaw("ApiModId,Name,LocalVersion,IgnoredLatestVersion,Added,AlreadyIgnored,Message");
        CliOutputFormatter.WriteLineRaw(
            $"{result.ApiModId},{CsvFormatter.Escape(result.Name)},{CsvFormatter.Escape(result.LocalVersion)},{CsvFormatter.Escape(result.IgnoredLatestVersion)},{result.Added.ToString().ToLowerInvariant()},{result.AlreadyIgnored.ToString().ToLowerInvariant()},{CsvFormatter.Escape(result.Message)}"
        );
    }
}
