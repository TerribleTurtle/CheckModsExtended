using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using SemanticVersioning;

namespace CheckModsExtended.Services;

public sealed class SpectreModCheckReporter : IModCheckReporter
{
    public bool IsInteractive
    {
        get { return !System.Console.IsInputRedirected; }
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
    private string _activeHeading = string.Empty;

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
        return _runtimeConfig.Format.Equals("table", StringComparison.OrdinalIgnoreCase);
    }

    public void Banner()
    {
        if (ShouldRender())
        {
            _textRenderer.Banner();
        }
    }

    public void Rule()
    {
        if (ShouldRender())
        {
            _textRenderer.Rule();
        }
    }

    public void Blank()
    {
        if (ShouldRender())
        {
            _textRenderer.Blank();
        }
    }

    public void Heading(string text)
    {
        _activeHeading = text;
        var phase = DeterminePhase(text);
        _webProgressTracker?.ReportStep(phase, text);
        if (ShouldRender())
        {
            _textRenderer.Heading(text);
        }
    }

    public void Status(string text)
    {
        _webProgressTracker?.ReportStatus(text);
        if (ShouldRender())
        {
            _textRenderer.Status(text);
        }
    }

    public void Success(string text)
    {
        if (ShouldRender())
        {
            _textRenderer.Success(text);
        }
    }

    public void Warning(string text)
    {
        if (ShouldRender())
        {
            _textRenderer.Warning(text);
        }
    }

    public void ApiError(ApiError error)
    {
        if (ShouldRender())
        {
            _textRenderer.ApiError(error);
        }
    }

    public void Error(string text)
    {
        if (ShouldRender())
        {
            _textRenderer.Error(text);
        }
    }

    public void Exception(Exception ex)
    {
        if (ShouldRender())
        {
            _textRenderer.Exception(ex);
        }
    }

    public void CouldNotReadModDll(string fileName, string reason)
    {
        if (ShouldRender())
        {
            _textRenderer.CouldNotReadModDll(fileName, reason);
        }
    }

    public void CouldNotReadSptVersion(string reason)
    {
        if (ShouldRender())
        {
            _textRenderer.CouldNotReadSptVersion(reason);
        }
    }

    public void PluginsDirectoryNotFound(string path)
    {
        if (ShouldRender())
        {
            _textRenderer.PluginsDirectoryNotFound(path);
        }
    }

    public Task RunForgeQueryProgressAsync(
        int total,
        Func<Action<int>, Task> work,
        CancellationToken cancellationToken = default
    )
    {
        var headingSnapshot = _activeHeading;
        var phase = DeterminePhase(headingSnapshot);
        var label = !string.IsNullOrWhiteSpace(headingSnapshot) ? headingSnapshot.TrimEnd('.') : "Processing";
        Func<Action<int>, Task> wrappedWork = async innerSet =>
        {
            await work(current =>
            {
                if (total > 0)
                {
                    var progress = (current * 100.0) / total;
                    var text = $"{label} ({current}/{total})...";
                    _webProgressTracker?.ReportStep(
                        phase: phase,
                        text: text,
                        current: current,
                        total: total,
                        progress: progress
                    );
                }
                innerSet(current);
            });
        };

        if (!ShouldRender())
        {
            return wrappedWork(_ => { });
        }
        return _progressRenderer.RunForgeQueryProgressAsync(total, wrappedWork, cancellationToken);
    }

    public Task<T> RunForgeQueryProgressAsync<T>(
        int total,
        Func<Action<int>, Task<T>> work,
        CancellationToken cancellationToken = default
    )
    {
        var headingSnapshot = _activeHeading;
        var phase = DeterminePhase(headingSnapshot);
        var label = !string.IsNullOrWhiteSpace(headingSnapshot) ? headingSnapshot.TrimEnd('.') : "Processing";
        Func<Action<int>, Task<T>> wrappedWork = async innerSet =>
        {
            return await work(current =>
            {
                if (total > 0)
                {
                    var progress = (current * 100.0) / total;
                    var text = $"{label} ({current}/{total})...";
                    _webProgressTracker?.ReportStep(
                        phase: phase,
                        text: text,
                        current: current,
                        total: total,
                        progress: progress
                    );
                }
                innerSet(current);
            });
        };

        if (!ShouldRender())
        {
            return wrappedWork(_ => { });
        }
        return _progressRenderer.RunForgeQueryProgressAsync(total, wrappedWork, cancellationToken);
    }

    public void UsingPath(string path)
    {
        if (ShouldRender())
        {
            _textRenderer.UsingPath(path);
        }
    }

    public void DirectoryDoesNotExist(string path)
    {
        if (ShouldRender())
        {
            _textRenderer.DirectoryDoesNotExist(path);
        }
    }

    public void ValidatingSptVersion(string version)
    {
        _webProgressTracker?.ReportStep("validating", $"Validating SPT version: {version}", activeItem: version);
        if (ShouldRender())
        {
            _textRenderer.ValidatingSptVersion(version);
        }
    }

    public void SptVersionValidated(string version)
    {
        if (ShouldRender())
        {
            _textRenderer.SptVersionValidated(version);
        }
    }

    public void SptUpdateAvailable(SptVersionResult latest)
    {
        if (ShouldRender())
        {
            _textRenderer.SptUpdateAvailable(latest);
        }
    }

    public void CheckModsExtendedUpdate(CheckModsExtendedUpdateResult result, SemanticVersioning.Version sptVersion)
    {
        if (ShouldRender())
        {
            _textRenderer.CheckModsExtendedUpdate(result, sptVersion);
        }
    }

    public void NoModsFound()
    {
        if (ShouldRender())
        {
            _textRenderer.NoModsFound();
        }
    }

    public void VersionCompatibilityResults(List<Mod> mods, SemanticVersioning.Version sptVersion)
    {
        if (ShouldRender())
        {
            _versionTableRenderer.VersionCompatibilityResults(mods, sptVersion);
        }
    }

    public void LoadingWarnings(List<Mod> modsWithWarnings)
    {
        if (ShouldRender())
        {
            _reconciliationRenderer.LoadingWarnings(modsWithWarnings);
        }
    }

    public void ReconciliationResults(ModReconciliationResult result)
    {
        if (ShouldRender())
        {
            _reconciliationRenderer.ReconciliationResults(result);
        }
    }

    public void MisplacedMods(MisplacedModReport report)
    {
        if (ShouldRender())
        {
            _misplacedModRenderer.MisplacedMods(report);
        }
    }

    public void UnverifiedMods(List<Mod> mods)
    {
        if (ShouldRender())
        {
            _reconciliationRenderer.UnverifiedMods(mods);
        }
    }

    public void DependencyResults(DependencyAnalysisResult result)
    {
        if (ShouldRender())
        {
            _dependencyRenderer.DependencyResults(result);
        }
    }

    public void VersionTable(List<Mod> mods)
    {
        if (ShouldRender())
        {
            _versionTableRenderer.VersionTable(mods);
        }
    }

    public bool PromptFetchRemoteIgnores()
    {
        return _promptService.PromptFetchRemoteIgnores();
    }

    public void RemoteIgnoresMerged(int added)
    {
        if (ShouldRender())
        {
            _textRenderer.RemoteIgnoresMerged(added);
        }
    }

    public void RemoteIgnoresUnavailable()
    {
        if (ShouldRender())
        {
            _textRenderer.RemoteIgnoresUnavailable();
        }
    }

    public EndOfRunChoice PromptEndOfRun(int openableUpdateCount, bool canManageIgnoredUpdates)
    {
        return _promptService.PromptEndOfRun(openableUpdateCount, canManageIgnoredUpdates);
    }

    public IReadOnlyList<Mod> SelectUpdatesToIgnore(IReadOnlyList<Mod> candidates, ISet<int> preIgnoredApiModIds)
    {
        return _promptService.SelectUpdatesToIgnore(candidates, preIgnoredApiModIds);
    }

    public void UpdatePagesOpened(int opened, int total)
    {
        if (ShouldRender())
        {
            _textRenderer.UpdatePagesOpened(opened, total);
        }
    }

    public bool PromptReportIgnores()
    {
        return _promptService.PromptReportIgnores();
    }

    public void IgnoreReportOpened(string url, bool browserOpened, bool prefilled)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreReportOpened(url, browserOpened, prefilled);
        }
    }

    public void ApplicationFooter(string version, string hash, string logFilePath)
    {
        if (ShouldRender())
        {
            _textRenderer.ApplicationFooter(version, hash, logFilePath);
        }
    }

    public void PendingConfirmationsSummary(IReadOnlyList<PendingConfirmation> pendingConfirmations)
    {
        if (ShouldRender())
        {
            _miscTableRenderer.PendingConfirmationsSummary(pendingConfirmations);
        }
    }

    public Task<bool> PromptForConfirmationAsync(PendingConfirmation confirmation)
    {
        return _promptService.PromptForConfirmationAsync(confirmation);
    }

    public bool PromptLoadFromCache(DateTimeOffset cacheTime)
    {
        return _promptService.PromptLoadFromCache(cacheTime);
    }

    public void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreAddAlreadyIgnored(apiModId, localVersion, latestVersion);
        }
    }

    public void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreAddSuccess(apiModId, localVersion, latestVersion);
        }
    }

    public void IgnoreRemoveNotFound(int apiModId)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreRemoveNotFound(apiModId);
        }
    }

    public void IgnoreRemoveSuccess(int removedCount, int apiModId)
    {
        if (ShouldRender())
        {
            _textRenderer.IgnoreRemoveSuccess(removedCount, apiModId);
        }
    }

    public void IgnoredUpdatesList(IReadOnlyList<IgnoredUpdate> ignores, ListFilterOptions? options = null)
    {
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
                    $"{ignore.ApiModId},{EscapeCsv(ignore.Name ?? "Unknown")},{EscapeCsv(ignore.LocalVersion)},{EscapeCsv(ignore.IgnoredLatestVersion)},{ignore.Source}"
                );
            }
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (ShouldRender())
        {
            _miscTableRenderer.IgnoredUpdatesList(ignores, options);
        }
    }

    public void InstalledModsList(
        IReadOnlyList<Mod> serverMods,
        IReadOnlyList<Mod> clientMods,
        ListFilterOptions? options = null
    )
    {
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
                    $"{EscapeCsv(item.Mod.DisplayName)},{EscapeCsv(item.Mod.DisplayAuthor ?? "Unknown")},{EscapeCsv(item.Mod.Local.LocalVersion)},{item.Type}"
                );
            }
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
        }
        else if (ShouldRender())
        {
            _miscTableRenderer.InstalledModsList(serverMods, clientMods, options);
        }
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

    private static string DeterminePhase(string? heading)
    {
        if (string.IsNullOrWhiteSpace(heading))
        {
            return "general";
        }

        var lower = heading.ToLowerInvariant();
        if (lower.Contains("validat"))
        {
            return "validating";
        }
        if (lower.Contains("load") || lower.Contains("scan"))
        {
            return "loading";
        }
        if (lower.Contains("reconcil"))
        {
            return "reconciling";
        }
        if (lower.Contains("verify") || lower.Contains("verifying"))
        {
            return "verifying";
        }
        if (lower.Contains("enrich"))
        {
            return "enriching";
        }
        if (lower.Contains("compatib"))
        {
            return "compatibility";
        }
        if (lower.Contains("dependenc"))
        {
            return "dependencies";
        }
        if (lower.Contains("ignore"))
        {
            return "community_ignores";
        }
        if (lower.Contains("checkmodsextended update"))
        {
            return "checking_app_update";
        }

        return heading.TrimEnd('.');
    }
}
