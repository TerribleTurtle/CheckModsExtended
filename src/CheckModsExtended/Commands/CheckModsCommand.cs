using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
using Spectre.Console;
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
    private readonly IIgnoredUpdateStore? _ignoredUpdateStore;
    private readonly IScanCacheService? _scanCacheService;
    private readonly IUserPromptService? _promptService;

    internal Func<bool> IsConsoleRedirected { get; set; } =
        static () => Console.IsInputRedirected || Console.IsOutputRedirected;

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
    /// <param name="ignoredUpdateStore">The store for persisted ignored updates.</param>
    /// <param name="scanCacheService">The scan cache service for persisting post-menu scan snapshots.</param>
    /// <param name="promptService">The interactive prompt service for confirming installations.</param>
    public CheckModsCommand(
        IUpdateWorkflowOrchestrator orchestrator,
        IIgnoredUpdateWorkflow ignoredUpdateWorkflow,
        IPluginScanCache pluginScanCache,
        ICacheManager cacheManager,
        RuntimeConfig? runtimeConfig = null,
        IModInstallerService? installerService = null,
        IIgnoredUpdateStore? ignoredUpdateStore = null,
        IScanCacheService? scanCacheService = null,
        IUserPromptService? promptService = null
    )
    {
        _orchestrator = orchestrator;
        _ignoredUpdateWorkflow = ignoredUpdateWorkflow;
        _pluginScanCache = pluginScanCache;
        _cacheManager = cacheManager;
        _runtimeConfig = runtimeConfig;
        _installerService = installerService;
        _ignoredUpdateStore = ignoredUpdateStore;
        _scanCacheService = scanCacheService;
        _promptService = promptService;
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
        DependencyAnalysisResult? currentDependencyAnalysis = null;

        while (true)
        {
            var contextResult = await _orchestrator.RunPipelineAsync(args, cancellationToken);
            if (contextResult?.SptPath is null || contextResult.IsInvalidSptInstallation)
            {
                return ExitCodes.InvalidPath;
            }

            currentMods = contextResult.Mods;
            currentDependencyAnalysis = contextResult.DependencyAnalysis;

            var resolvedFormat = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);
            var isHeadlessOrStructured =
                (_runtimeConfig?.IsHeadless == true)
                || settings.NoPrompt
                || IsConsoleRedirected()
                || CliOutputFormatter.IsStructured(resolvedFormat);

            if (currentMods is not null && !(contextResult.NoModsFound && isHeadlessOrStructured))
            {
                var shouldRescan = false;

                while (true)
                {
                    var endOfRunChoice = await _ignoredUpdateWorkflow.RunAsync(currentMods, cancellationToken);

                    if (_ignoredUpdateStore is not null)
                    {
                        var syncedMods = await IgnoredUpdateWorkflow.ApplyIgnoredUpdatesFromStoreAsync(
                            currentMods,
                            _ignoredUpdateStore,
                            cancellationToken
                        );
                        currentMods = syncedMods;
                        contextResult.Mods = syncedMods;
                    }

                    var isFullInstallScan =
                        string.IsNullOrWhiteSpace(_runtimeConfig?.ComponentFilter)
                        || string.Equals(_runtimeConfig.ComponentFilter, "all", StringComparison.OrdinalIgnoreCase);

                    if (_scanCacheService is not null && !contextResult.IsCancelled && isFullInstallScan)
                    {
                        await _scanCacheService.SaveCacheAsync(
                            new ScanCacheRecord(
                                DateTimeOffset.UtcNow,
                                contextResult.SptPath,
                                ScanResponseMapper.Map(contextResult)
                            ),
                            cancellationToken
                        );
                    }

                    if (endOfRunChoice == EndOfRunChoice.InstallSafeUpdates)
                    {
                        var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);
                        var isHeadless =
                            (_runtimeConfig?.IsHeadless == true)
                            || settings.NoPrompt
                            || IsConsoleRedirected()
                            || CliOutputFormatter.IsStructured(format);

                        if (_installerService is not null && contextResult.SptPath is not null)
                        {
                            var safeUpdates = ModTargetSelector.Deduplicate(
                                currentMods.Where(m => m.IsEligibleForInstall()),
                                collapseSharedApiModId: true
                            );

                            if (
                                safeUpdates.Count > 0
                                && _promptService is not null
                                && !isHeadless
                                && !_promptService.PromptConfirmInstallUpdates(safeUpdates)
                            )
                            {
                                continue;
                            }

                            var options = new ModInstallOptions(
                                ComponentFilter: string.IsNullOrWhiteSpace(settings.Type) ? "all" : settings.Type
                            );
                            var results = new List<ModInstallResult>();
                            if (!isHeadless && safeUpdates.Count > 0)
                            {
                                await AnsiConsole
                                    .Progress()
                                    .AutoClear(false)
                                    .StartAsync(async ctx =>
                                    {
                                        var progressTask = ctx.AddTask(
                                            "[cyan]Installing mod updates...[/]",
                                            maxValue: safeUpdates.Count
                                        );
                                        foreach (var mod in safeUpdates)
                                        {
                                            progressTask.Description =
                                                $"[cyan]Installing {mod.DisplayName.EscapeMarkup()}...[/]";
                                            var result = await _installerService.InstallModUpdateAsync(
                                                mod,
                                                contextResult.SptPath,
                                                options,
                                                cancellationToken
                                            );
                                            results.Add(result);
                                            progressTask.Increment(1);
                                        }

                                        progressTask.Description = "[green]Installed mod updates[/]";
                                    });
                            }
                            else
                            {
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
                            }

                            UpdateModsCommand.RenderResults(results, format);
                        }

                        _pluginScanCache.Clear();
                        _cacheManager.Clear();
                        _ignoredUpdateStore?.ClearCache();
                        shouldRescan = true;
                        break;
                    }

                    if (endOfRunChoice == EndOfRunChoice.Rescan)
                    {
                        _pluginScanCache.Clear();
                        _cacheManager.Clear();
                        _ignoredUpdateStore?.ClearCache();
                        shouldRescan = true;
                        break;
                    }

                    if (endOfRunChoice == EndOfRunChoice.LaunchWebGui)
                    {
                        return ExitCodes.LaunchWebGui;
                    }

                    if (endOfRunChoice == EndOfRunChoice.Exit)
                    {
                        var failCode = DetermineFailOnExitCode(currentMods, currentDependencyAnalysis, settings.FailOn);
                        if (failCode != ExitCodes.Success)
                        {
                            return failCode;
                        }

                        return ExitCodes.ExitRequested;
                    }

                    break;
                }

                if (shouldRescan)
                {
                    continue;
                }
            }

            break;
        }

        var resultFailCode = DetermineFailOnExitCode(currentMods, currentDependencyAnalysis, settings.FailOn);
        if (resultFailCode != ExitCodes.Success)
        {
            return resultFailCode;
        }

        return ExitCodes.Success;
    }

    private static int DetermineFailOnExitCode(
        IReadOnlyList<Mod>? mods,
        DependencyAnalysisResult? dependencyAnalysis,
        string? failOn
    )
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

        var hasIncompatible = mods.Any(HasIncompatibleIssues) || dependencyAnalysis?.HasIssues == true;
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
        return mod.Update.UpdateStatus == UpdateStatus.Incompatible || mod.Update.IsLocalSptIncompatible;
    }
}
