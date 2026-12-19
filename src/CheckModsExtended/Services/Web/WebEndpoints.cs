using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Registers the REST API endpoints for the Web Manager GUI.
/// </summary>
public static class WebEndpoints
{
    private static readonly SemaphoreSlim _statusLock = new(1, 1);
    internal static readonly SemaphoreSlim WorkspaceLock = new(1, 1);

    /// <summary>
    /// Maps the Web Manager endpoints to the provided application.
    /// </summary>
    /// <param name="app">The web application.</param>
    public static void MapEndpoints(WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api");

        api.AddEndpointFilter(
            async (invocationContext, next) =>
            {
                try
                {
                    return await next(invocationContext);
                }
                catch (OperationCanceledException)
                {
                    invocationContext.HttpContext.Abort();
                    throw;
                }
                catch (Exception ex)
                {
                    var loggerFactory = invocationContext.HttpContext.RequestServices.GetService<ILoggerFactory>();
                    var logger = loggerFactory?.CreateLogger("WebEndpoints");
                    logger?.LogError(
                        ex,
                        "Unhandled exception processing {Path}",
                        invocationContext.HttpContext.Request.Path
                    );
                    return Results.Json(
                        new ErrorResponse(
                            "An unexpected internal error occurred. Check the application logs for details."
                        ),
                        statusCode: StatusCodes.Status500InternalServerError
                    );
                }
            }
        );

        api.MapGet("/status", GetStatusAsync);
        api.MapGet("/cache", GetCacheAsync);
        api.MapGet("/local", GetLocalScanAsync);
        api.MapPost("/scan", PostScanAsync);
        api.MapGet("/scan/progress", GetScanProgressAsync);
        api.MapPost("/ignore", PostIgnoreAsync);
        api.MapGet("/ignores", GetIgnoresAsync);
        api.MapDelete("/ignore/{modId}", DeleteIgnoreAsync);
        api.MapPost("/confirm", PostConfirmAsync);
        api.MapGet("/confirmed-matches", GetConfirmedMatchesAsync);
        api.MapPost("/confirm/unlink", PostUnlinkConfirmAsync);
        SettingsEndpoints.MapSettingsEndpoints(api);
        UpdateEndpoints.MapUpdateEndpoints(api);
        BackupEndpoints.MapBackupEndpoints(api);
        SystemEndpoints.MapSystemEndpoints(api);
        api.MapPost("/system/open", PostSystemOpen);
    }

    private static async Task GetScanProgressAsync(
        [FromServices] IWebProgressTracker progressTracker,
        HttpContext context,
        CancellationToken token
    )
    {
        context.Response.Headers.Append("Content-Type", "text/event-stream");
        context.Response.Headers.Append("Cache-Control", "no-cache");
        context.Response.Headers.Append("Connection", "keep-alive");

        await foreach (var progress in progressTracker.SubscribeAsync(token))
        {
            var data = System.Text.Json.JsonSerializer.Serialize(
                progress,
                CheckModsExtendedJsonSerializerContext.Default.ScanProgress
            );
            await context.Response.WriteAsync($"data: {data}\n\n", token);
            await context.Response.Body.FlushAsync(token);
        }
    }

    internal static string[] ResolveActiveArgs(CommandLineArgs? cmdArgs, IPendingScanState? pendingScanState)
    {
        var activePath = pendingScanState?.ActiveSptPath;
        if (!string.IsNullOrWhiteSpace(activePath))
        {
            return [activePath];
        }

        return cmdArgs is not null && cmdArgs.Args.Count > 0 ? [.. cmdArgs.Args] : [];
    }

    internal static string? ResolveSafePositionalFallback(string[] activeArgs)
    {
        if (activeArgs.Length == 0 || SecurityHelper.ContainsTraversalSegment(activeArgs[0]))
        {
            return null;
        }

        return SecurityHelper.GetSafePath(activeArgs[0]);
    }

    private static async Task<IResult> GetStatusAsync(
        [FromServices] ISptInstallationService sptInstall,
        [FromServices] IUpdateCheckService updateCheck,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPendingScanState? pendingScanState = null,
        CancellationToken token = default
    )
    {
        await _statusLock.WaitAsync(token);
        try
        {
            var activeArgs = ResolveActiveArgs(cmdArgs, pendingScanState);
            var path =
                initService.ResolveSptPath(activeArgs)
                ?? ResolveSafePositionalFallback(activeArgs)
                ?? Environment.CurrentDirectory;
            var sptVer = await sptInstall.GetAndValidateSptVersionAsync(path, token);

            var updateInfo = await updateCheck.CheckAsync(token);
            var updateAvailable = updateInfo.Status == CheckModsExtendedUpdateStatus.UpdateAvailable;
            var latestAppVersion = updateInfo.LatestVersion;

            return Results.Ok(
                new StatusResponse(
                    "running",
                    VersionInfo.SemVer,
                    sptVer?.ToString(),
                    latestAppVersion,
                    updateAvailable,
                    path
                )
            );
        }
        finally
        {
            _statusLock.Release();
        }
    }

    internal static async Task<ScanCacheRecord?> LoadVerifiedCacheForPathAsync(
        IScanCacheService cacheService,
        string? activePath,
        SemanticVersioning.Version? activeSptVer,
        CancellationToken token
    )
    {
        var cache = !string.IsNullOrWhiteSpace(activePath)
            ? await cacheService.LoadCacheForPathAsync(activePath, token)
            : await cacheService.LoadCacheAsync(token);

        if (cache == null)
        {
            return null;
        }

        if (
            !string.IsNullOrWhiteSpace(activePath)
            && !string.IsNullOrWhiteSpace(cache.SptPath)
            && !string.Equals(
                activePath.TrimEnd('/', '\\'),
                cache.SptPath.TrimEnd('/', '\\'),
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return null;
        }

        if (
            activeSptVer != null
            && !string.IsNullOrWhiteSpace(cache.Response?.SptVersion)
            && !SemVer.AreVersionsEquivalent(activeSptVer.ToString(), cache.Response.SptVersion)
        )
        {
            return null;
        }

        return cache;
    }

    internal static async Task SavePendingStateToCacheAsync(
        IPendingScanState? pendingState,
        IScanCacheService? cacheService,
        CommandLineArgs? cmdArgs,
        string? activePath,
        CancellationToken token
    )
    {
        if (pendingState == null || cacheService == null || pendingState.Mods.Count == 0)
        {
            return;
        }

        var contextForMap = new UpdateWorkflowContext
        {
            Args = ResolveActiveArgs(cmdArgs, pendingState),
            Mods = pendingState.Mods.ToList(),
            PendingConfirmations = pendingState.PendingConfirmations.ToList(),
            SptPath = activePath,
            SptVersion = pendingState.SptVersion,
            MisplacedReport = pendingState.MisplacedReport,
        };

        var scanResponse = ScanResponseMapper.Map(contextForMap);
        await cacheService.SaveCacheAsync(new ScanCacheRecord(DateTimeOffset.UtcNow, activePath, scanResponse), token);
    }

    private static async Task<IResult> GetCacheAsync(
        [FromServices] IScanCacheService cacheService,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] IInitializationService? initService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        await WorkspaceLock.WaitAsync(token);
        try
        {
            var activeArgs = ResolveActiveArgs(cmdArgs, pendingScanState);
            var activePath = initService != null ? initService.ResolveSptPath(activeArgs) : null;
            SemanticVersioning.Version? activeSptVer = pendingScanState?.SptVersion;
            if (activeSptVer == null && !string.IsNullOrWhiteSpace(activePath) && sptInstall != null)
            {
                activeSptVer = await sptInstall.GetAndValidateSptVersionAsync(activePath, token);
            }

            var cache = await LoadVerifiedCacheForPathAsync(cacheService, activePath, activeSptVer, token);
            if (cache != null)
            {
                cache = await ApplyIgnoredStoreToCacheRecordAsync(cache, ignoredStore, token);
                if (
                    pendingScanState != null
                    && pendingScanState.Mods.Count == 0
                    && cache.Response?.Mods is { Count: > 0 }
                )
                {
                    HydratePendingStateFromCacheRecord(cache, pendingScanState);
                }

                return Results.Ok(cache);
            }

            return Results.NotFound(new ErrorResponse("No cache available"));
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    internal static async Task<ScanCacheRecord> ApplyIgnoredStoreToCacheRecordAsync(
        ScanCacheRecord cache,
        IIgnoredUpdateStore? ignoredStore,
        CancellationToken token
    )
    {
        if (ignoredStore is null || cache.Response?.Mods is not { Count: > 0 } mods)
        {
            return cache;
        }

        var ignores = await ignoredStore.LoadAsync(token);
        var updatedMods = new List<ModDto>(mods.Count);
        var changed = false;

        foreach (var dto in mods)
        {
            if (
                dto.Id is > 0
                && string.Equals(dto.Status, nameof(UpdateStatus.UpdateAvailable), StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(dto.LatestVersion)
            )
            {
                var match = ignores.FirstOrDefault(i =>
                    i.ApiModId == dto.Id.Value
                    && SemVer.AreVersionsEquivalent(i.LocalVersion, dto.LocalVersion)
                    && SemVer.AreVersionsEquivalent(i.IgnoredLatestVersion, dto.LatestVersion)
                );
                var nextIgnored = match is not null;
                var nextSource = match?.Source.ToString();
                if (
                    dto.IsIgnored != nextIgnored
                    || !string.Equals(dto.IgnoreSource, nextSource, StringComparison.OrdinalIgnoreCase)
                )
                {
                    updatedMods.Add(dto with { IsIgnored = nextIgnored, IgnoreSource = nextSource });
                    changed = true;
                    continue;
                }
            }

            updatedMods.Add(dto);
        }

        if (!changed)
        {
            return cache;
        }

        return cache with
        {
            Response = cache.Response with { Mods = updatedMods },
        };
    }

    internal static async Task EnsurePendingStateHydratedAsync(
        IPendingScanState? pendingScanState,
        IScanCacheService? cacheService,
        ISptInstallationService? sptInstall,
        string? activePath,
        IIgnoredUpdateStore? ignoredStore,
        CancellationToken token
    )
    {
        if (pendingScanState == null || cacheService == null || pendingScanState.Mods.Count > 0)
        {
            return;
        }

        SemanticVersioning.Version? activeSptVer = pendingScanState.SptVersion;
        if (activeSptVer == null && !string.IsNullOrWhiteSpace(activePath) && sptInstall != null)
        {
            activeSptVer = await sptInstall.GetAndValidateSptVersionAsync(activePath, token);
        }

        var cached = await LoadVerifiedCacheForPathAsync(cacheService, activePath, activeSptVer, token);
        if (cached != null)
        {
            cached = await ApplyIgnoredStoreToCacheRecordAsync(cached, ignoredStore, token);
            HydratePendingStateFromCacheRecord(cached, pendingScanState);
        }
    }

    private static void HydratePendingStateFromCacheRecord(ScanCacheRecord cache, IPendingScanState pendingScanState)
    {
        if (cache.Response?.Mods is not { Count: > 0 })
        {
            return;
        }

        SemanticVersioning.Version? sptVersion = null;
        if (!string.IsNullOrWhiteSpace(cache.Response.SptVersion))
        {
            _ = SemanticVersioning.Version.TryParse(cache.Response.SptVersion, out sptVersion);
        }

        var hydratedMods = new List<Mod>(cache.Response.Mods.Count);
        var hydratedConfirmations = new List<PendingConfirmation>();
        foreach (var dto in cache.Response.Mods)
        {
            var domainMod = dto.ToDomain();
            hydratedMods.Add(domainMod);
            var pendingConf = dto.ToPendingConfirmation(domainMod);
            if (pendingConf != null)
            {
                hydratedConfirmations.Add(pendingConf);
            }
        }

        var misplacedReport = cache.Response.MisplacedMods.ToDomain() ?? pendingScanState.MisplacedReport;

        pendingScanState.UpdateState(
            pendingScanState.Mods.Count > 0 ? pendingScanState.Mods : hydratedMods,
            hydratedConfirmations,
            sptVersion ?? pendingScanState.SptVersion,
            misplacedReport
        );
    }

    private static async Task<IResult> GetLocalScanAsync(
        [FromServices] IInitializationService initService,
        [FromServices] IModScannerService scannerService,
        [FromServices] IModReconciliationService reconciliationService,
        [FromServices] IMisplacedModAnalyzerService misplacedModAnalyzer,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] ICompatibilityValidationService? compatibilityService = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        await WorkspaceLock.WaitAsync(token);
        try
        {
            pluginScanCache.Clear();

            var sptPath = initService.ResolveSptPath(ResolveActiveArgs(cmdArgs, pendingScanState));
            if (sptPath == null)
            {
                return Results.Ok(new LocalScanResponse(new List<ModDto>()));
            }

            var misplacedReport = await scannerService.DetectMisplacedModsAsync(sptPath, token);
            var (serverMods, clientMods) = await misplacedModAnalyzer.ScanAndExcludeMisplacedAsync(
                scannerService,
                sptPath,
                misplacedReport,
                token
            );

            var result = reconciliationService.ReconcileMods(serverMods, clientMods);

            var activeSptVer =
                sptInstall != null ? await sptInstall.GetAndValidateSptVersionAsync(sptPath, token) : null;

            var mods = result.Mods;
            if (compatibilityService != null && activeSptVer != null)
            {
                var (compatibleMods, _) = compatibilityService.CheckModVersionCompatibility(mods, activeSptVer);
                mods = compatibleMods;
            }

            if (pendingScanState != null && pendingScanState.Mods.Count == 0 && mods.Count > 0)
            {
                var cached =
                    cacheService != null
                        ? await LoadVerifiedCacheForPathAsync(cacheService, sptPath, activeSptVer, token)
                        : null;
                if (cached != null)
                {
                    cached = await ApplyIgnoredStoreToCacheRecordAsync(cached, ignoredStore, token);
                }

                var cachedDtos = cached?.Response?.Mods;
                var hydratedConfirmations = new List<PendingConfirmation>();
                var hydrated = mods.Select(m =>
                    {
                        var dto = cachedDtos?.FirstOrDefault(c =>
                            (
                                !string.IsNullOrWhiteSpace(c.LocalGuid)
                                && string.Equals(c.LocalGuid, m.Local.Guid, StringComparison.OrdinalIgnoreCase)
                            ) || string.Equals(c.LocalName, m.Local.LocalName, StringComparison.OrdinalIgnoreCase)
                        );
                        if (dto == null || (dto.Id is null or <= 0 && !dto.NeedsConfirmation))
                        {
                            return m;
                        }

                        var cachedDomain = dto.ToDomain();
                        var preserveLocalIncompatible = m.Update.UpdateStatus == UpdateStatus.Incompatible;
                        var hydratedMod = m with
                        {
                            Status = dto.NeedsConfirmation ? ModStatus.NeedsConfirmation : cachedDomain.Status,
                            Api = m.Api with
                            {
                                ApiModId = cachedDomain.Api.ApiModId,
                                ApiName = string.IsNullOrWhiteSpace(cachedDomain.Api.ApiName)
                                    ? m.Api.ApiName
                                    : cachedDomain.Api.ApiName,
                                ApiAuthor = cachedDomain.Api.ApiAuthor ?? m.Api.ApiAuthor,
                                ApiUrl = cachedDomain.Api.ApiUrl ?? m.Api.ApiUrl,
                                ApiSourceCodeUrl = cachedDomain.Api.ApiSourceCodeUrl ?? m.Api.ApiSourceCodeUrl,
                            },
                            Update = cachedDomain.Update with
                            {
                                DownloadLink =
                                    preserveLocalIncompatible && !string.IsNullOrWhiteSpace(m.Update.DownloadLink)
                                        ? m.Update.DownloadLink
                                        : cachedDomain.Update.DownloadLink,
                                UpdateStatus = preserveLocalIncompatible
                                    ? UpdateStatus.Incompatible
                                    : cachedDomain.Update.UpdateStatus,
                                IsLocalSptIncompatible =
                                    preserveLocalIncompatible || cachedDomain.Update.IsLocalSptIncompatible,
                                IncompatibilityReason =
                                    preserveLocalIncompatible
                                    && !string.IsNullOrWhiteSpace(m.Update.IncompatibilityReason)
                                        ? m.Update.IncompatibilityReason
                                        : cachedDomain.Update.IncompatibilityReason,
                            },
                        };

                        var pendingConf = dto.ToPendingConfirmation(hydratedMod);
                        if (pendingConf != null)
                        {
                            hydratedConfirmations.Add(pendingConf);
                        }

                        return hydratedMod;
                    })
                    .ToList();

                SemanticVersioning.Version? sptVersionForState = activeSptVer;
                if (sptVersionForState == null && !string.IsNullOrWhiteSpace(cached?.Response?.SptVersion))
                {
                    _ = SemanticVersioning.Version.TryParse(cached.Response.SptVersion, out sptVersionForState);
                }

                pendingScanState.UpdateState(
                    hydrated,
                    hydratedConfirmations,
                    sptVersion: sptVersionForState,
                    misplacedReport: misplacedReport
                );
            }

            return Results.Ok(
                new LocalScanResponse(
                    mods.Select(m => m.ToDto(pendingScanState?.PendingConfirmations)).ToList(),
                    misplacedReport.ToDto()
                )
            );
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> PostScanAsync(
        [FromServices] IUpdateWorkflowOrchestrator orchestrator,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] ICacheManager cacheManager,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IWebProgressTracker progressTracker,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        await WorkspaceLock.WaitAsync(token);
        try
        {
            pluginScanCache.Clear();
            cacheManager.Clear();
            ignoredStore?.ClearCache();
            progressTracker.StartNewRun(WebScanPhase.Validating, "Validating SPT installation...");
            try
            {
                var activeArgs = ResolveActiveArgs(cmdArgs, pendingScanState);
                var activePathBefore = pendingScanState.ActiveSptPath;
                var context = await orchestrator.RunPipelineAsync(activeArgs, token);
                if (context.IsInvalidSptInstallation || (context.IsCancelled && context.SptPath is null))
                {
                    return Results.BadRequest(
                        new ErrorResponse("The active directory is not a valid SPT installation.")
                    );
                }

                if (string.Equals(pendingScanState.ActiveSptPath, activePathBefore, StringComparison.Ordinal))
                {
                    pendingScanState.UpdateState(
                        context.Mods,
                        context.PendingConfirmations,
                        context.SptVersion,
                        context.MisplacedReport
                    );
                }

                var response = ScanResponseMapper.Map(context);
                return Results.Ok(response);
            }
            finally
            {
                progressTracker.CompleteRun();
            }
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> PostIgnoreAsync(
        [FromBody] IgnoreRequest? req,
        [FromServices] IIgnoreService ignoreService,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] IInitializationService? initService = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        if (
            req != null
            && req.Id > 0
            && !string.IsNullOrWhiteSpace(req.LocalVersion)
            && !string.IsNullOrWhiteSpace(req.LatestVersion)
        )
        {
            var trimmedLocalVersion = req.LocalVersion.Trim();
            var trimmedLatestVersion = req.LatestVersion.Trim();

            await WorkspaceLock.WaitAsync(token);
            try
            {
                var activePath =
                    initService != null
                        ? initService.ResolveSptPath(ResolveActiveArgs(cmdArgs, pendingScanState))
                        : null;
                List<Mod> matches = [];
                if (pendingScanState != null)
                {
                    await EnsurePendingStateHydratedAsync(
                        pendingScanState,
                        cacheService,
                        sptInstall,
                        activePath,
                        ignoredStore,
                        token
                    );
                    matches = pendingScanState.Mods.Where(m => m.Api.ApiModId == req.Id).ToList();
                }

                var targetMatches = matches
                    .Where(m =>
                        m.Update.UpdateStatus == UpdateStatus.UpdateAvailable
                        && !string.IsNullOrWhiteSpace(m.Update.LatestVersion)
                        && SemVer.AreVersionsEquivalent(m.Local.LocalVersion, trimmedLocalVersion)
                        && SemVer.AreVersionsEquivalent(m.Update.LatestVersion, trimmedLatestVersion)
                    )
                    .ToList();

                var metadataMatch = targetMatches.FirstOrDefault() ?? matches.FirstOrDefault();
                var resolvedName = !string.IsNullOrWhiteSpace(req.Name) ? req.Name : metadataMatch?.DisplayName;
                var resolvedGuid = !string.IsNullOrWhiteSpace(req.LocalGuid)
                    ? req.LocalGuid
                    : metadataMatch?.Local.Guid;

                var added = await ignoreService.AddIgnoreAsync(
                    req.Id,
                    trimmedLocalVersion,
                    trimmedLatestVersion,
                    resolvedName,
                    resolvedGuid,
                    token
                );

                if (pendingScanState != null && targetMatches.Count > 0)
                {
                    var stateMutated = false;
                    foreach (var match in targetMatches)
                    {
                        var storedEntry =
                            ignoredStore != null ? await ignoredStore.GetIgnoredUpdateAsync(match, token) : null;
                        if (!added && storedEntry is null && !match.Update.UpdateSuppressed)
                        {
                            continue;
                        }

                        var effectiveSource =
                            storedEntry?.Source
                            ?? (
                                match.Update.UpdateSuppressed
                                && match.Update.UpdateSuppressedSource == IgnoreSource.Remote
                                    ? IgnoreSource.Remote
                                    : IgnoreSource.User
                            );

                        var updated = match with
                        {
                            Update = match.Update with
                            {
                                UpdateSuppressed = true,
                                UpdateSuppressedSource = effectiveSource,
                            },
                        };
                        pendingScanState.UpdateMod(updated);
                        stateMutated = true;
                    }

                    if (stateMutated)
                    {
                        await SavePendingStateToCacheAsync(pendingScanState, cacheService, cmdArgs, activePath, token);
                    }
                }

                return Results.Ok(new MessageResponse($"Ignored {req.Id}"));
            }
            finally
            {
                WorkspaceLock.Release();
            }
        }
        return Results.BadRequest(new ErrorResponse("Missing or invalid mod parameters"));
    }

    private static async Task<IResult> GetIgnoresAsync(
        [FromServices] IIgnoreService ignoreService,
        CancellationToken token
    )
    {
        IReadOnlyList<IgnoredUpdate> existing = await ignoreService.GetIgnoresAsync(token);
        return Results.Ok(existing);
    }

    private static async Task<IResult> DeleteIgnoreAsync(
        [FromRoute] int modId,
        [FromServices] IIgnoreService ignoreService,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] IInitializationService? initService = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        CancellationToken token = default
    )
    {
        await WorkspaceLock.WaitAsync(token);
        try
        {
            await ignoreService.RemoveIgnoreAsync(modId, token);
            var activePath =
                initService != null ? initService.ResolveSptPath(ResolveActiveArgs(cmdArgs, pendingScanState)) : null;
            if (pendingScanState != null)
            {
                await EnsurePendingStateHydratedAsync(
                    pendingScanState,
                    cacheService,
                    sptInstall,
                    activePath,
                    ignoredStore,
                    token
                );

                var matches = pendingScanState.Mods.Where(m => m.Api.ApiModId == modId).ToList();
                foreach (var match in matches)
                {
                    var remaining =
                        ignoredStore != null ? await ignoredStore.GetIgnoredUpdateAsync(match, token) : null;
                    var updated = match with
                    {
                        Update = match.Update with
                        {
                            UpdateSuppressed = remaining != null,
                            UpdateSuppressedSource = remaining?.Source,
                        },
                    };
                    pendingScanState.UpdateMod(updated);
                }

                await SavePendingStateToCacheAsync(pendingScanState, cacheService, cmdArgs, activePath, token);
            }

            return Results.Ok(new MessageResponse($"Removed ignore for {modId}"));
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> PostConfirmAsync(
        [FromBody] ConfirmMatchRequest? req,
        [FromServices] IPendingScanState pendingState,
        [FromServices] IConfirmedMatchStore confirmedStore,
        [FromServices] IScanCacheService cacheService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IInitializationService initService,
        [FromServices] IModEnrichmentService enrichmentService,
        [FromServices] IUpdateOrchestrationService updateOrchestrationService,
        [FromServices] IModDependencyService dependencyService,
        [FromServices] ISptInstallationService sptInstall,
        [FromServices] ICompatibilityValidationService compatibilityService,
        [FromServices] IModSearchClient? modSearchClient = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        if (req == null || string.IsNullOrWhiteSpace(req.LocalGuid))
        {
            return Results.BadRequest(new ErrorResponse("Invalid request"));
        }

        await WorkspaceLock.WaitAsync(token);
        try
        {
            var activeArgs = ResolveActiveArgs(cmdArgs, pendingState);
            var path =
                initService.ResolveSptPath(activeArgs)
                ?? ResolveSafePositionalFallback(activeArgs)
                ?? Environment.CurrentDirectory;

            await EnsurePendingStateHydratedAsync(pendingState, cacheService, sptInstall, path, ignoredStore, token);
            pendingState.TryGetConfirmation(req.LocalGuid, out var confirmation);

            if (confirmation == null && !(req.Accept && req.ApiModId is > 0))
            {
                return Results.NotFound(new ErrorResponse("Pending confirmation not found"));
            }

            var mod = pendingState.Mods.FirstOrDefault(m =>
                string.Equals(m.Local.Guid, req.LocalGuid, StringComparison.OrdinalIgnoreCase)
            );
            if (mod == null)
            {
                return Results.NotFound(new ErrorResponse("Mod not found in state"));
            }

            var sptVer = pendingState.SptVersion;

            if (req.Accept)
            {
                var targetApiModId = confirmation?.ApiMatch.Id ?? req.ApiModId!.Value;
                await confirmedStore.SaveConfirmationAsync(req.LocalGuid, targetApiModId, token);

                ModSearchResult? apiMatch = confirmation?.ApiMatch;
                if (
                    (apiMatch is null || apiMatch.Versions is null)
                    && modSearchClient is not null
                    && targetApiModId > 0
                )
                {
                    var fullMatchResult = await modSearchClient.GetModByIdAsync(targetApiModId, token);
                    if (fullMatchResult.TryPickT0(out var fullMatch, out _))
                    {
                        apiMatch = fullMatch;
                    }
                }

                apiMatch ??= new ModSearchResult(
                    Id: targetApiModId,
                    HubId: null,
                    Name: mod.DisplayName,
                    Slug: string.Empty,
                    Teaser: null,
                    Thumbnail: null,
                    Downloads: 0,
                    SourceCodeLinks: null,
                    DetailUrl: null,
                    Owner: mod.Api.ApiAuthor,
                    Versions: null,
                    Guid: mod.Local.Guid
                );

                mod = mod.WithApiMatch(apiMatch);
                pendingState.RemoveConfirmation(req.LocalGuid);
                pendingState.UpdateMod(mod);

                sptVer ??= await sptInstall.GetAndValidateSptVersionAsync(path, token);
                if (sptVer != null)
                {
                    if (pendingState.SptVersion == null)
                    {
                        pendingState.UpdateState(
                            pendingState.Mods,
                            pendingState.PendingConfirmations,
                            sptVer,
                            pendingState.MisplacedReport
                        );
                    }

                    mod = await EnrichConfirmedModAsync(
                        mod,
                        req.LocalGuid,
                        sptVer,
                        pendingState,
                        enrichmentService,
                        updateOrchestrationService,
                        dependencyService,
                        compatibilityService,
                        token
                    );
                }
            }
            else
            {
                mod = mod.MarkUnmatched();
                pendingState.RemoveConfirmation(req.LocalGuid);
                pendingState.UpdateMod(mod);
            }

            await SavePendingStateToCacheAsync(pendingState, cacheService, cmdArgs, path, token);

            return Results.Ok(mod.ToDto(pendingState.PendingConfirmations));
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> GetConfirmedMatchesAsync(
        [FromServices] IConfirmedMatchStore confirmedStore,
        [FromServices] IPendingScanState pendingState,
        [FromServices] IScanCacheService cacheService,
        [FromServices] IInitializationService? initService = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        CancellationToken token = default
    )
    {
        await WorkspaceLock.WaitAsync(token);
        try
        {
            var matches = await confirmedStore.LoadAsync(token);
            List<ModDto>? cachedDtos = null;
            if (pendingState.Mods.Count == 0 && matches.Count > 0)
            {
                var activePath =
                    initService != null ? initService.ResolveSptPath(ResolveActiveArgs(cmdArgs, pendingState)) : null;
                var activeSptVer = pendingState.SptVersion;
                if (activeSptVer == null && !string.IsNullOrWhiteSpace(activePath) && sptInstall != null)
                {
                    activeSptVer = await sptInstall.GetAndValidateSptVersionAsync(activePath, token);
                }

                var cached = await LoadVerifiedCacheForPathAsync(cacheService, activePath, activeSptVer, token);
                cachedDtos = cached?.Response?.Mods;
            }

            var list = new List<ConfirmedMatchDto>(matches.Count);
            foreach (var kvp in matches)
            {
                var mod = pendingState.Mods.FirstOrDefault(m =>
                    string.Equals(m.Local.Guid, kvp.Key, StringComparison.OrdinalIgnoreCase)
                );
                var dto =
                    mod == null && cachedDtos != null
                        ? cachedDtos.FirstOrDefault(c =>
                            !string.IsNullOrWhiteSpace(c.LocalGuid)
                            && string.Equals(c.LocalGuid, kvp.Key, StringComparison.OrdinalIgnoreCase)
                        )
                        : null;
                list.Add(
                    new ConfirmedMatchDto(
                        LocalGuid: kvp.Key,
                        ApiModId: kvp.Value,
                        LocalName: mod?.Local.LocalName ?? dto?.LocalName,
                        ApiName: mod?.Api.ApiName ?? dto?.Name ?? dto?.CandidateApiName
                    )
                );
            }

            return Results.Ok(list);
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> PostUnlinkConfirmAsync(
        [FromBody] UnlinkMatchRequest? req,
        [FromServices] IPendingScanState pendingState,
        [FromServices] IConfirmedMatchStore confirmedStore,
        [FromServices] IScanCacheService cacheService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IInitializationService initService,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        if (req == null || string.IsNullOrWhiteSpace(req.LocalGuid))
        {
            return Results.BadRequest(new ErrorResponse("Invalid request"));
        }

        await WorkspaceLock.WaitAsync(token);
        try
        {
            await confirmedStore.RemoveConfirmationAsync(req.LocalGuid, token);

            var activeArgs = ResolveActiveArgs(cmdArgs, pendingState);
            var path =
                initService.ResolveSptPath(activeArgs)
                ?? ResolveSafePositionalFallback(activeArgs)
                ?? Environment.CurrentDirectory;

            await EnsurePendingStateHydratedAsync(pendingState, cacheService, sptInstall, path, ignoredStore, token);

            var mod = pendingState.Mods.FirstOrDefault(m =>
                string.Equals(m.Local.Guid, req.LocalGuid, StringComparison.OrdinalIgnoreCase)
            );
            if (mod == null)
            {
                return Results.Ok(new MessageResponse($"Unlinked {req.LocalGuid}"));
            }

            mod = mod.MarkUnmatched();
            pendingState.RemoveConfirmation(req.LocalGuid);
            pendingState.UpdateMod(mod);

            await SavePendingStateToCacheAsync(pendingState, cacheService, cmdArgs, path, token);

            return Results.Ok(mod.ToDto(pendingState.PendingConfirmations));
        }
        finally
        {
            WorkspaceLock.Release();
        }
    }

    private static async Task<Mod> EnrichConfirmedModAsync(
        Mod mod,
        string localGuid,
        SemanticVersioning.Version sptVersion,
        IPendingScanState pendingState,
        IModEnrichmentService enrichmentService,
        IUpdateOrchestrationService updateOrchestrationService,
        IModDependencyService dependencyService,
        ICompatibilityValidationService compatibilityService,
        CancellationToken token
    )
    {
        var enriched = await enrichmentService.EnrichAllWithVersionDataAsync([mod], sptVersion, token);
        var (compatibleMods, _) = compatibilityService.CheckModVersionCompatibility(enriched, sptVersion);
        var ignored = await updateOrchestrationService.ApplyIgnoredUpdatesAsync(compatibleMods, token);
        mod = ignored.Count > 0 ? ignored[0] : (compatibleMods.Count > 0 ? compatibleMods[0] : mod);
        pendingState.UpdateMod(mod);

        var installedGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in pendingState.Mods)
        {
            if (!string.IsNullOrWhiteSpace(existing.Local.Guid))
            {
                installedGuids.Add(existing.Local.Guid);
            }

            foreach (var alt in existing.Local.AlternateGuids)
            {
                if (!string.IsNullOrWhiteSpace(alt))
                {
                    installedGuids.Add(alt);
                }
            }
        }

        var (updatedMods, _) = await dependencyService.AnalyzeDependenciesAsync(
            pendingState.Mods,
            installedGuids,
            progress: null,
            sptVersion: sptVersion,
            cancellationToken: token
        );

        foreach (var updated in updatedMods)
        {
            pendingState.UpdateMod(updated);
        }

        return pendingState.Mods.FirstOrDefault(m =>
                string.Equals(m.Local.Guid, localGuid, StringComparison.OrdinalIgnoreCase)
            ) ?? mod;
    }

    private static IResult PostSystemOpen(
        [FromBody] OpenSystemRequest req,
        [FromServices] IBrowserLauncher browserLauncher,
        [FromServices] CheckModsExtended.Utils.IFileSystem? fileSystem = null,
        [FromServices] IInitializationService? initService = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] Microsoft.Extensions.Options.IOptions<AppPaths>? appPaths = null
    )
    {
        if (string.IsNullOrWhiteSpace(req.Target))
        {
            return Results.BadRequest(new ErrorResponse("Target is required"));
        }

        string? canonicalTarget = null;
        if (SecurityHelper.TryGetSafeHttpUri(req.Target, out var uri))
        {
            canonicalTarget = uri.AbsoluteUri;
        }
        else
        {
            var allowedRoots = new List<string>();
            var activeArgs = ResolveActiveArgs(cmdArgs, pendingScanState);
            var activePath = initService != null ? initService.ResolveSptPath(activeArgs) : null;
            if (!string.IsNullOrWhiteSpace(activePath))
            {
                allowedRoots.Add(activePath);
                var clientBepInExRoot = ModPathUtils.TryResolveClientBepInExRoot(
                    activePath,
                    fileSystem ?? new FileSystem()
                );
                if (!string.IsNullOrWhiteSpace(clientBepInExRoot))
                {
                    allowedRoots.Add(clientBepInExRoot);
                }
            }

            if (!string.IsNullOrWhiteSpace(appPaths?.Value?.AppDataDirectory))
            {
                allowedRoots.Add(appPaths.Value.AppDataDirectory);
            }

            foreach (var root in allowedRoots)
            {
                if (
                    SecurityHelper.TryResolveSystemOpenTarget(
                        req.Target,
                        out var resolvedUnderRoot,
                        allowedBaseDirectory: root,
                        fileSystem: fileSystem
                    )
                )
                {
                    canonicalTarget = resolvedUnderRoot;
                    break;
                }
            }

            var lastDiagDir = SystemEndpoints.LastExportedDiagnosticsDirectory;
            if (
                canonicalTarget is null
                && !string.IsNullOrWhiteSpace(lastDiagDir)
                && SecurityHelper.TryResolveSystemOpenTarget(
                    req.Target,
                    out var resolvedDiagTarget,
                    allowedBaseDirectory: lastDiagDir,
                    fileSystem: fileSystem
                )
                && ModPathUtils.ArePathsEquivalent(resolvedDiagTarget, lastDiagDir)
            )
            {
                canonicalTarget = resolvedDiagTarget;
            }
        }

        if (canonicalTarget is null)
        {
            return Results.BadRequest(new ErrorResponse("Target path is not allowed or does not exist."));
        }

        OneOf.OneOf<OneOf.Types.Success, ApiError> result = browserLauncher.TryOpenUrl(canonicalTarget);
        return result.Match(
            success => Results.Ok(new MessageResponse("Opened target")),
            apiError => Results.BadRequest(new ErrorResponse(apiError.Message))
        );
    }
}
