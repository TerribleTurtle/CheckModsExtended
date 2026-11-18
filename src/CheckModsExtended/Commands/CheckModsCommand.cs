using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// The main execution command for the application.
/// </summary>
[Description("Check installed SPT mods for updates against the Forge API.")]
public sealed class CheckModsCommand : AsyncCommand<CheckModsCommand.Settings>
{
    private readonly IUpdateWorkflowOrchestrator _orchestrator;
    private readonly IIgnoredUpdateWorkflow _ignoredUpdateWorkflow;
    private readonly IPluginScanCache _pluginScanCache;
    private readonly ICacheManager _cacheManager;
    private readonly RuntimeConfig? _runtimeConfig;
    private readonly IModInstallerService? _installerService;

    /// <summary>
    /// Command line settings.
    /// </summary>
    public sealed class Settings : GlobalSettings
    {
        /// <summary>
        /// Gets or sets the path to the SPT installation directory.
        /// </summary>
        [CommandArgument(0, "[SptPath]")]
        [Description("The path to your SPT installation directory. Defaults to the current directory.")]
        public string? SptPath { get; set; }

        /// <summary>
        /// Gets or sets the component type filter.
        /// </summary>
        [CommandOption("-t|--type <TYPE>")]
        [Description("Filter checked mods by component type: 'all', 'server', or 'client'. Defaults to 'all'.")]
        [DefaultValue("all")]
        public string Type { get; set; } = "all";

        /// <summary>
        /// Gets or sets the failure threshold for non-zero exit codes.
        /// </summary>
        [CommandOption("--fail-on <LEVEL>")]
        [Description(
            "Fail with a non-zero exit code if issues are found: 'incompatible' (code 4) or 'outdated' (code 4 for incompatible, 5 for outdated)."
        )]
        public string? FailOn { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CheckModsCommand"/> class.
    /// </summary>
    /// <param name="orchestrator">The orchestrator for the update workflow.</param>
    /// <param name="ignoredUpdateWorkflow">The workflow for managing ignored updates.</param>
    /// <param name="pluginScanCache">The cache for plugin scanning.</param>
    /// <param name="cacheManager">The manager for application caching.</param>
    /// <param name="runtimeConfig">The runtime configuration.</param>
    /// <param name="installerService">The mod installer service for applying updates.</param>
    public CheckModsCommand(
        IUpdateWorkflowOrchestrator orchestrator,
        IIgnoredUpdateWorkflow ignoredUpdateWorkflow,
        IPluginScanCache pluginScanCache,
        ICacheManager cacheManager,
        RuntimeConfig? runtimeConfig = null,
        IModInstallerService? installerService = null
    )
    {
        _orchestrator = orchestrator;
        _ignoredUpdateWorkflow = ignoredUpdateWorkflow;
        _pluginScanCache = pluginScanCache;
        _cacheManager = cacheManager;
        _runtimeConfig = runtimeConfig;
        _installerService = installerService;
    }

    /// <summary>
    /// Executes the main check mods command asynchronously.
    /// Handles caching, running the update pipeline, and delegating to the Web GUI if requested.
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
        if (_runtimeConfig is not null && !string.IsNullOrWhiteSpace(settings.Type))
        {
            _runtimeConfig.ComponentFilter = settings.Type;
        }

        var args = string.IsNullOrWhiteSpace(settings.SptPath) ? Array.Empty<string>() : new[] { settings.SptPath };
        IReadOnlyList<Mod>? currentMods = null;

        while (true)
        {
            var contextResult = await _orchestrator.RunPipelineAsync(args, cancellationToken);
            if (contextResult?.SptPath is null || contextResult.IsInvalidSptInstallation)
            {
                return ExitCodes.InvalidPath;
            }

            currentMods = contextResult.Mods;

            if (currentMods is not null)
            {
                var endOfRunChoice = await _ignoredUpdateWorkflow.RunAsync(currentMods, cancellationToken);

                if (endOfRunChoice == EndOfRunChoice.InstallSafeUpdates)
                {
                    if (_installerService is not null && contextResult.SptPath is not null)
                    {
                        var safeUpdates = currentMods
                            .Where(m => m.IsEligibleForInstall())
                            .GroupBy(m => m.Api.ApiModId.HasValue ? (object)m.Api.ApiModId.Value : m.GetHashCode())
                            .Select(g => g.First())
                            .ToList();

                        var options = new ModInstallOptions(
                            ComponentFilter: string.IsNullOrWhiteSpace(settings.Type) ? "all" : settings.Type
                        );
                        var results = new List<ModInstallResult>();
                        foreach (var mod in safeUpdates)
                        {
                            var result = await _installerService.InstallModUpdateAsync(
                                mod,
                                contextResult.SptPath,
                                options,
                                cancellationToken
                            );
                            results.Add(result);
                        }

                        UpdateModsCommand.RenderResults(results, _runtimeConfig?.Format ?? "table");
                    }

                    _pluginScanCache.Clear();
                    _cacheManager.Clear();
                    continue;
                }

                if (endOfRunChoice == EndOfRunChoice.Rescan)
                {
                    _pluginScanCache.Clear();
                    _cacheManager.Clear();
                    continue;
                }

                if (endOfRunChoice == EndOfRunChoice.LaunchWebGui)
                {
                    return ExitCodes.LaunchWebGui;
                }

                if (endOfRunChoice == EndOfRunChoice.Exit)
                {
                    var failCode = DetermineFailOnExitCode(currentMods, settings.FailOn);
                    if (failCode != ExitCodes.Success)
                    {
                        return failCode;
                    }

                    return ExitCodes.ExitRequested;
                }
            }

            break;
        }

        var resultFailCode = DetermineFailOnExitCode(currentMods, settings.FailOn);
        if (resultFailCode != ExitCodes.Success)
        {
            return resultFailCode;
        }

        return ExitCodes.Success;
    }

    private static int DetermineFailOnExitCode(IReadOnlyList<Mod>? mods, string? failOn)
    {
        if (mods is null || string.IsNullOrWhiteSpace(failOn))
        {
            return ExitCodes.Success;
        }

        var failOnIncompatible = string.Equals(failOn, "incompatible", StringComparison.OrdinalIgnoreCase);
        var failOnOutdated = string.Equals(failOn, "outdated", StringComparison.OrdinalIgnoreCase);

        if (!failOnIncompatible && !failOnOutdated)
        {
            return ExitCodes.Success;
        }

        var hasIncompatible = mods.Any(HasIncompatibleIssues);
        if (hasIncompatible)
        {
            return ExitCodes.IncompatibleMods;
        }

        if (failOnOutdated)
        {
            var hasOutdated = mods.Any(m =>
                !m.Update.UpdateSuppressed && m.Update.UpdateStatus == UpdateStatus.UpdateAvailable
            );
            if (hasOutdated)
            {
                return ExitCodes.UpdatesAvailable;
            }
        }

        return ExitCodes.Success;
    }

    private static bool HasIncompatibleIssues(Mod mod)
    {
        if (mod.Update.UpdateStatus == UpdateStatus.Incompatible || mod.Update.IsLocalSptIncompatible)
        {
            return true;
        }

        if (!mod.Update.UpdateSuppressed && mod.Update.UpdateDependencyChanges is { } delta)
        {
            if (delta.Added.Any(d => d.InstallState == DependencyInstallState.NotInstalled || d.Conflict))
            {
                return true;
            }
        }

        return false;
    }
}
