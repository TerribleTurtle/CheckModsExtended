using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using CheckModsExtended.Utils;
using SemanticVersioning;

namespace CheckModsExtended.Services;

/// <summary>
/// Spectre.Console-backed <see cref="IModCheckReporter"/> that coordinates CLI output rendering, structured JSON/CSV serialization, and web progress tracking.
/// </summary>
public sealed class SpectreModCheckReporter : IModCheckReporter
{
    /// <inheritdoc />
    public bool IsInteractive
    {
        get
        {
            return !System.Console.IsInputRedirected
                && !System.Console.IsOutputRedirected
                && !_runtimeConfig.IsHeadless
                && !_runtimeConfig.SuppressPipelineOutput
                && !CliOutputFormatter.IsStructured(_runtimeConfig.Format);
        }
    }
    private readonly ITextRenderer _textRenderer;
    private readonly IVersionTableUiRenderer _versionTableRenderer;
    private readonly IReconciliationUiRenderer _reconciliationRenderer;
    private readonly IMisplacedModUiRenderer _misplacedModRenderer;
    private readonly IDependencyUiRenderer _dependencyRenderer;
    private readonly IMiscTableUiRenderer _miscTableRenderer;
    private readonly IUserPromptService _promptService;
    private readonly IProgressRenderer _progressRenderer;
    private readonly IWebProgressTracker _webProgressTracker;
    private readonly RuntimeConfig _runtimeConfig;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpectreModCheckReporter"/> class.
    /// </summary>
    /// <param name="textRenderer">The renderer for text messages and headings.</param>
    /// <param name="versionTableRenderer">The renderer for version and compatibility tables.</param>
    /// <param name="reconciliationRenderer">The renderer for reconciliation, loading warnings, and unverified mods.</param>
    /// <param name="misplacedModRenderer">The renderer for misplaced mod reports.</param>
    /// <param name="dependencyRenderer">The renderer for dependency analysis results.</param>
    /// <param name="miscTableRenderer">The renderer for ignored updates, pending confirmations, and installed mod tables.</param>
    /// <param name="promptService">The interactive console prompt service.</param>
    /// <param name="progressRenderer">The progress bar renderer.</param>
    /// <param name="webProgressTracker">The tracker that broadcasts progress to web SSE subscribers.</param>
    /// <param name="runtimeConfig">The active runtime configuration controlling output format and suppression.</param>
    public SpectreModCheckReporter(
        ITextRenderer textRenderer,
        IVersionTableUiRenderer versionTableRenderer,
        IReconciliationUiRenderer reconciliationRenderer,
        IMisplacedModUiRenderer misplacedModRenderer,
        IDependencyUiRenderer dependencyRenderer,
        IMiscTableUiRenderer miscTableRenderer,
        IUserPromptService promptService,
        IProgressRenderer progressRenderer,
        IWebProgressTracker webProgressTracker,
        RuntimeConfig runtimeConfig
    )
    {
        _textRenderer = textRenderer;
        _versionTableRenderer = versionTableRenderer;
        _reconciliationRenderer = reconciliationRenderer;
        _misplacedModRenderer = misplacedModRenderer;
        _dependencyRenderer = dependencyRenderer;
        _miscTableRenderer = miscTableRenderer;
        _promptService = promptService;
        _progressRenderer = progressRenderer;
        _webProgressTracker = webProgressTracker;
        _runtimeConfig = runtimeConfig;
    }

    private bool ShouldRender()
    {
        return !_runtimeConfig.SuppressPipelineOutput
            && _runtimeConfig.Format.Equals("table", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public void Banner()
    {
        if (ShouldRender())
        {
            _textRenderer.Banner();
        }
    }

    /// <inheritdoc />
    public void Rule()
    {
        if (ShouldRender())
        {
            _textRenderer.Rule();
        }
    }

    /// <inheritdoc />
    public void Blank()
    {
        if (ShouldRender())
        {
            _textRenderer.Blank();
        }
    }

    /// <inheritdoc />
    public void Heading(string text, string? phase = null)
    {
        var resolvedPhase = string.IsNullOrWhiteSpace(phase) ? WebScanPhase.General : phase;
        _webProgressTracker?.ReportStep(resolvedPhase, text);
        if (ShouldRender())
        {
            _textRenderer.Heading(text);
        }
    }

    /// <inheritdoc />
    public void Status(string text)
    {
        _webProgressTracker?.ReportStatus(text);
        if (ShouldRender())
        {
            _textRenderer.Status(text);
        }
    }

    /// <inheritdoc />
    public void Success(string text)
    {
        if (ShouldRender())
        {
            _textRenderer.Success(text);
        }
    }

    /// <inheritdoc />
    public void Warning(string text)
    {
        if (ShouldRender())
        {
            _textRenderer.Warning(text);
        }
    }

    /// <inheritdoc />
    public void ApiError(ApiError error)
    {
        if (ShouldRender())
        {
            _textRenderer.ApiError(error);
        }
    }

    /// <inheritdoc />
    public void Error(string text)
    {
        if (ShouldRender())
        {
            _textRenderer.Error(text);
        }
    }

    /// <inheritdoc />
    public void Exception(Exception ex)
    {
        if (ShouldRender())
        {
            _textRenderer.Exception(ex);
        }
    }

    /// <inheritdoc />
    public void CouldNotReadModDll(string fileName, string reason)
    {
        if (ShouldRender())
        {
            _textRenderer.CouldNotReadModDll(fileName, reason);
        }
    }

    /// <inheritdoc />
    public void CouldNotReadSptVersion(string reason)
    {
        if (ShouldRender())
        {
            _textRenderer.CouldNotReadSptVersion(reason);
        }
    }

    /// <inheritdoc />
    public void PluginsDirectoryNotFound(string path)
    {
        if (ShouldRender())
        {
            _textRenderer.PluginsDirectoryNotFound(path);
        }
    }

    /// <inheritdoc />
    public async Task RunForgeQueryProgressAsync(
        int total,
        Func<Action<int>, Task> work,
        string? phase = null,
        string? label = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolvedPhase = string.IsNullOrWhiteSpace(phase) ? WebScanPhase.General : phase;
        var resolvedLabel = !string.IsNullOrWhiteSpace(label) ? label.TrimEnd('.') : "Processing";
        Func<Action<int>, Task> wrappedWork = async innerSet =>
        {
            await work(current =>
            {
                if (total > 0)
                {
                    var progress = (current * 100.0) / total;
                    var text = $"{resolvedLabel} ({current}/{total})...";
                    _webProgressTracker?.ReportStep(
                        phase: resolvedPhase,
                        text: text,
                        current: current,
                        total: total,
                        progress: progress
                    );
                }
                innerSet(current);
            });
        };

        if (!ShouldRender() || _runtimeConfig.IsHeadless || Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            await wrappedWork(_ => { });
            return;
        }
        await _progressRenderer.RunForgeQueryProgressAsync(total, wrappedWork, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<T> RunForgeQueryProgressAsync<T>(
        int total,
        Func<Action<int>, Task<T>> work,
        string? phase = null,
        string? label = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolvedPhase = string.IsNullOrWhiteSpace(phase) ? WebScanPhase.General : phase;
        var resolvedLabel = !string.IsNullOrWhiteSpace(label) ? label.TrimEnd('.') : "Processing";
        Func<Action<int>, Task<T>> wrappedWork = async innerSet =>
        {
            return await work(current =>
            {
                if (total > 0)
                {
                    var progress = (current * 100.0) / total;
                    var text = $"{resolvedLabel} ({current}/{total})...";
                    _webProgressTracker?.ReportStep(
                        phase: resolvedPhase,
                        text: text,
                        current: current,
                        total: total,
                        progress: progress
                    );
                }
                innerSet(current);
            });
        };

        if (!ShouldRender() || _runtimeConfig.IsHeadless || Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            return await wrappedWork(_ => { });
        }
        return await _progressRenderer.RunForgeQueryProgressAsync(total, wrappedWork, cancellationToken);
    }

    /// <inheritdoc />
    public void UsingPath(string path)
    {
        if (ShouldRender())
        {
            _textRenderer.UsingPath(path);
        }
    }

    /// <inheritdoc />
    public void DirectoryDoesNotExist(string path)
    {
        if (ShouldRender())
        {
            _textRenderer.DirectoryDoesNotExist(path);
        }
    }

    /// <inheritdoc />
    public void ValidatingSptVersion(string version)
    {
        _webProgressTracker?.ReportStep(
            WebScanPhase.Validating,
            $"Validating SPT version: {version}",
            activeItem: version
        );
        if (ShouldRender())
        {
            _textRenderer.ValidatingSptVersion(version);
        }
    }

    /// <inheritdoc />
    public void SptVersionValidated(string version)
    {
        if (ShouldRender())
        {
            _textRenderer.SptVersionValidated(version);
        }
    }

    /// <inheritdoc />
    public void SptUpdateAvailable(SptVersionResult latest)
    {
        if (ShouldRender())
        {
            _textRenderer.SptUpdateAvailable(latest);
        }
    }

    /// <inheritdoc />
    public void CheckModsExtendedUpdate(
        CheckModsExtendedUpdateResult result,
        SemanticVersioning.Version? sptVersion = null
    )
    {
        if (ShouldRender())
        {
            _textRenderer.CheckModsExtendedUpdate(result, sptVersion);
        }
    }

    /// <inheritdoc />
    public void NoModsFound()
    {
        if (ShouldRender())
        {
            _textRenderer.NoModsFound();
        }
    }

    /// <inheritdoc />
    public void VersionCompatibilityResults(List<Mod> mods, SemanticVersioning.Version sptVersion)
    {
        if (ShouldRender())
        {
            _versionTableRenderer.VersionCompatibilityResults(mods, sptVersion);
        }
    }

    /// <inheritdoc />
    public void LoadingWarnings(List<Mod> modsWithWarnings)
    {
        if (ShouldRender())
        {
            _reconciliationRenderer.LoadingWarnings(modsWithWarnings);
        }
    }

    /// <inheritdoc />
    public void ReconciliationResults(ModReconciliationResult result)
    {
        if (ShouldRender())
        {
            _reconciliationRenderer.ReconciliationResults(result);
        }
    }

    /// <inheritdoc />
    public void MisplacedMods(MisplacedModReport report)
    {
        if (ShouldRender())
        {
            _misplacedModRenderer.MisplacedMods(report);
        }
    }

    /// <inheritdoc />
    public void UnverifiedMods(List<Mod> mods)
    {
        if (ShouldRender())
        {
            _reconciliationRenderer.UnverifiedMods(mods);
        }
    }

    /// <inheritdoc />
    public void DependencyResults(DependencyAnalysisResult result)
    {
        if (ShouldRender())
        {
            _dependencyRenderer.DependencyResults(result);
        }
    }

    /// <inheritdoc />
    public void VersionTable(List<Mod> mods)
    {
        if (ShouldRender())
        {
            _versionTableRenderer.VersionTable(mods);
        }
    }

    /// <inheritdoc />
    public bool PromptFetchRemoteIgnores()
    {
        return _promptService.PromptFetchRemoteIgnores();
    }

    /// <inheritdoc />
    public void RemoteIgnoresMerged(int added)
    {
        if (ShouldRender())
        {
            _textRenderer.RemoteIgnoresMerged(added);
        }
    }

    /// <inheritdoc />
    public void RemoteIgnoresUnavailable()
    {
        if (ShouldRender())
        {
            _textRenderer.RemoteIgnoresUnavailable();
        }
    }

    /// <inheritdoc />
    public EndOfRunChoice PromptEndOfRun(
        int openableUpdateCount,
        bool canManageIgnoredUpdates,
        int installableUpdateCount = 0
    )
    {
        return _promptService.PromptEndOfRun(openableUpdateCount, canManageIgnoredUpdates, installableUpdateCount);
    }

    /// <inheritdoc />
    public bool PromptConfirmInstallUpdates(IReadOnlyList<Mod> targets)
    {
        return _promptService.PromptConfirmInstallUpdates(targets);
    }

    /// <inheritdoc />
    public ModBackupEntry? SelectBackupToRestore(IReadOnlyList<ModBackupEntry> backups)
    {
        return _promptService.SelectBackupToRestore(backups);
    }

    /// <inheritdoc />
    public bool PromptConfirmRollback(ModBackupEntry backup)
    {
        return _promptService.PromptConfirmRollback(backup);
    }

    /// <inheritdoc />
    public IReadOnlyList<Mod> SelectUpdatesToIgnore(IReadOnlyList<Mod> candidates, ISet<int> preIgnoredApiModIds)
    {
        return _promptService.SelectUpdatesToIgnore(candidates, preIgnoredApiModIds);
    }

    /// <inheritdoc />
    public void UpdatePagesOpened(int opened, int total)
    {
        if (ShouldRender())
        {
            _textRenderer.UpdatePagesOpened(opened, total);
        }
    }

    /// <inheritdoc />
    public bool PromptReportIgnores()
    {
        return _promptService.PromptReportIgnores();
    }

    /// <inheritdoc />
    public void IgnoreReportOpened(string url, bool browserOpened, bool prefilled)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreReportOpened(url, browserOpened, prefilled);
        }
    }

    /// <inheritdoc />
    public void ApplicationFooter(string version, string hash, string logFilePath)
    {
        if (ShouldRender())
        {
            _textRenderer.ApplicationFooter(version, hash, logFilePath);
        }
    }

    /// <inheritdoc />
    public void PendingConfirmationsSummary(IReadOnlyList<PendingConfirmation> pendingConfirmations)
    {
        if (ShouldRender())
        {
            _miscTableRenderer.PendingConfirmationsSummary(pendingConfirmations);
        }
    }

    /// <inheritdoc />
    public Task<bool> PromptForConfirmationAsync(
        PendingConfirmation confirmation,
        CancellationToken cancellationToken = default
    )
    {
        return _promptService.PromptForConfirmationAsync(confirmation, cancellationToken);
    }

    /// <inheritdoc />
    public bool PromptLoadFromCache(DateTimeOffset cacheTime)
    {
        return _promptService.PromptLoadFromCache(cacheTime);
    }

    /// <inheritdoc />
    public void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreAddAlreadyIgnored(apiModId, localVersion, latestVersion);
        }
    }

    /// <inheritdoc />
    public void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreAddSuccess(apiModId, localVersion, latestVersion);
        }
    }

    /// <inheritdoc />
    public void IgnoreRemoveNotFound(int apiModId)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreRemoveNotFound(apiModId);
        }
    }

    /// <inheritdoc />
    public void IgnoreRemoveSuccess(int removedCount, int apiModId)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreRemoveSuccess(removedCount, apiModId);
        }
    }

    /// <inheritdoc />
    public void IgnoredUpdatesList(IReadOnlyList<IgnoredUpdate> ignores, ListFilterOptions? options = null)
    {
        if (_runtimeConfig.SuppressPipelineOutput)
        {
            return;
        }

        if (_runtimeConfig.Format.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<IgnoredUpdate> filtered = MiscTableUiRenderer.FilterAndSortIgnores(ignores, options);
            var json = JsonSerializer.Serialize(
                filtered,
                CheckModsExtendedJsonSerializerContext.Default.IReadOnlyListIgnoredUpdate
            );
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine(json);
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (_runtimeConfig.Format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var filtered = MiscTableUiRenderer.FilterAndSortIgnores(ignores, options);
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine("ApiModId,Name,LocalVersion,IgnoredLatestVersion,Source");
            foreach (var ignore in filtered)
            {
                Console.WriteLine(
                    $"{ignore.ApiModId},{CsvFormatter.Escape(ignore.Name ?? "Unknown")},{CsvFormatter.Escape(ignore.LocalVersion)},{CsvFormatter.Escape(ignore.IgnoredLatestVersion)},{ignore.Source}"
                );
            }
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (ShouldRender())
        {
            _miscTableRenderer.IgnoredUpdatesList(ignores, options);
        }
    }

    /// <inheritdoc />
    public void InstalledModsList(
        IReadOnlyList<Mod> serverMods,
        IReadOnlyList<Mod> clientMods,
        ListFilterOptions? options = null
    )
    {
        if (_runtimeConfig.SuppressPipelineOutput)
        {
            return;
        }

        if (_runtimeConfig.Format.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<Mod> filtered = MiscTableUiRenderer
                .FilterAndSortMods(serverMods, clientMods, options)
                .Select(x => x.Mod)
                .ToList();
            var json = JsonSerializer.Serialize(
                filtered,
                CheckModsExtendedJsonSerializerContext.Default.IReadOnlyListMod
            );
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine(json);
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (_runtimeConfig.Format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var filtered = MiscTableUiRenderer.FilterAndSortMods(serverMods, clientMods, options);
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine("Name,Author,Version,Type");
            foreach (var item in filtered)
            {
                Console.WriteLine(
                    $"{CsvFormatter.Escape(item.Mod.DisplayName)},{CsvFormatter.Escape(item.Mod.DisplayAuthor ?? "Unknown")},{CsvFormatter.Escape(item.Mod.Local.LocalVersion)},{item.Type}"
                );
            }
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (ShouldRender())
        {
            _miscTableRenderer.InstalledModsList(serverMods, clientMods, options);
        }
    }
}
