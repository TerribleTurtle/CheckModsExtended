using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Utils;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SemanticVersioning;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Registers the REST API endpoints for the Web Manager GUI.
/// </summary>
public static class WebEndpoints
{
    private static readonly SemaphoreSlim _statusLock = new(1, 1);
    private static readonly SemaphoreSlim _scanLock = new(1, 1);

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
                        new ErrorResponse(ex.Message),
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
        [FromServices] CheckModsExtended.Services.UI.IWebProgressTracker progressTracker,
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

    private static async Task<IResult> GetStatusAsync(
        [FromServices] ISptInstallationService sptInstall,
        [FromServices] IUpdateCheckService updateCheck,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        CancellationToken token
    )
    {
        await _statusLock.WaitAsync(token);
        try
        {
            var path =
                initService.ResolveSptPath(cmdArgs.Args)
                ?? (cmdArgs.Args.Length > 0 ? cmdArgs.Args[0] : Environment.CurrentDirectory);
            var sptVer = await sptInstall.GetAndValidateSptVersionAsync(path, token);

            bool updateAvailable = false;
            string? latestAppVersion = null;
            if (sptVer != null)
            {
                var updateInfo = await updateCheck.CheckAsync(sptVer, token);
                updateAvailable = updateInfo.Status == CheckModsExtendedUpdateStatus.UpdateAvailable;
                latestAppVersion = updateInfo.LatestVersion;
            }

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

    private static async Task<IResult> GetCacheAsync(
        [FromServices] IScanCacheService cacheService,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] IInitializationService? initService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        CancellationToken token = default
    )
    {
        ScanCacheRecord? cache = await cacheService.LoadCacheAsync(token);
        if (cache != null)
        {
            if (initService != null && cmdArgs != null)
            {
                var activePath = initService.ResolveSptPath(cmdArgs.Args);
                if (!string.IsNullOrWhiteSpace(activePath))
                {
                    if (
                        !string.IsNullOrWhiteSpace(cache.SptPath)
                        && !string.Equals(
                            activePath.TrimEnd('/', '\\'),
                            cache.SptPath.TrimEnd('/', '\\'),
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        return Results.NotFound(new ErrorResponse("No cache available"));
                    }

                    if (sptInstall != null && !string.IsNullOrWhiteSpace(cache.Response?.SptVersion))
                    {
                        var activeSptVer =
                            pendingScanState?.SptVersion
                            ?? await sptInstall.GetAndValidateSptVersionAsync(activePath, token);
                        if (
                            activeSptVer != null
                            && !SemVer.AreVersionsEquivalent(activeSptVer.ToString(), cache.Response.SptVersion)
                        )
                        {
                            return Results.NotFound(new ErrorResponse("No cache available"));
                        }
                    }
                }
            }

            if (
                pendingScanState != null
                && (pendingScanState.Mods.Count == 0 || pendingScanState.PendingConfirmations.Count == 0)
                && cache.Response?.Mods is { Count: > 0 }
            )
            {
                HydratePendingStateFromCacheRecord(cache, pendingScanState);
            }

            return Results.Ok(cache);
        }
        return Results.NotFound(new ErrorResponse("No cache available"));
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

        pendingScanState.UpdateState(
            pendingScanState.Mods.Count > 0 ? pendingScanState.Mods : hydratedMods,
            hydratedConfirmations,
            sptVersion ?? pendingScanState.SptVersion,
            pendingScanState.MisplacedReport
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
        CancellationToken token = default
    )
    {
        pluginScanCache.Clear();

        var sptPath = initService.ResolveSptPath(cmdArgs.Args);
        if (sptPath == null)
        {
            return Results.Ok(new LocalScanResponse(new List<ModDto>()));
        }

        var misplacedReport = await scannerService.DetectMisplacedModsAsync(sptPath, token);
        var (serverMods, clientMods) = await ScanAndReconcileModsStep.ScanAndExcludeMisplacedAsync(
            scannerService,
            misplacedModAnalyzer,
            sptPath,
            misplacedReport,
            token
        );

        var result = reconciliationService.ReconcileMods(serverMods, clientMods);

        var activeSptVer = sptInstall != null ? await sptInstall.GetAndValidateSptVersionAsync(sptPath, token) : null;

        var mods = result.Mods;
        if (compatibilityService != null && activeSptVer != null)
        {
            var (compatibleMods, _) = compatibilityService.CheckModVersionCompatibility(mods, activeSptVer);
            mods = compatibleMods;
        }

        if (pendingScanState != null && pendingScanState.Mods.Count == 0 && mods.Count > 0)
        {
            var cached = cacheService != null ? await cacheService.LoadCacheAsync(token) : null;
            var cacheMatches = cached != null;
            if (cacheMatches && !string.IsNullOrWhiteSpace(cached!.SptPath))
            {
                if (
                    !string.Equals(
                        sptPath.TrimEnd('/', '\\'),
                        cached.SptPath.TrimEnd('/', '\\'),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    cacheMatches = false;
                }
            }

            if (cacheMatches && activeSptVer != null && !string.IsNullOrWhiteSpace(cached!.Response?.SptVersion))
            {
                if (!SemVer.AreVersionsEquivalent(activeSptVer.ToString(), cached.Response.SptVersion))
                {
                    cacheMatches = false;
                }
            }

            var cachedDtos = cacheMatches ? cached?.Response?.Mods : null;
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

                    var parsedStatus = Enum.TryParse<UpdateStatus>(dto.Status, ignoreCase: true, out var us)
                        ? us
                        : UpdateStatus.Unknown;

                    var hydratedMod = m with
                    {
                        Status = dto.NeedsConfirmation ? ModStatus.NeedsConfirmation : ModStatus.Verified,
                        Api = m.Api with
                        {
                            ApiModId = dto.Id,
                            ApiName = string.IsNullOrWhiteSpace(dto.Name) ? m.Api.ApiName : dto.Name,
                            ApiUrl = dto.ModUrl ?? m.Api.ApiUrl,
                            ApiSourceCodeUrl = dto.SourceCodeUrl ?? m.Api.ApiSourceCodeUrl,
                        },
                        Update = m.Update with
                        {
                            LatestVersion = dto.LatestVersion == "Unknown" ? null : dto.LatestVersion,
                            DownloadLink =
                                m.Update.UpdateStatus == UpdateStatus.Incompatible
                                && !string.IsNullOrWhiteSpace(m.Update.DownloadLink)
                                    ? m.Update.DownloadLink
                                    : dto.DownloadUrl,
                            UpdateStatus =
                                m.Update.UpdateStatus == UpdateStatus.Incompatible
                                    ? UpdateStatus.Incompatible
                                    : parsedStatus,
                            UpdateSuppressed = dto.IsIgnored,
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
            if (sptVersionForState == null && cacheMatches && !string.IsNullOrWhiteSpace(cached?.Response?.SptVersion))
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
            new LocalScanResponse(mods.Select(m => m.ToDto(pendingScanState?.PendingConfirmations)).ToList())
        );
    }

    private static async Task<IResult> PostScanAsync(
        [FromServices] IUpdateWorkflowOrchestrator orchestrator,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] ICacheManager cacheManager,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] CheckModsExtended.Services.UI.IWebProgressTracker progressTracker,
        CancellationToken token
    )
    {
        await _scanLock.WaitAsync(token);
        try
        {
            pluginScanCache.Clear();
            cacheManager.Clear();
            progressTracker.ReportStep(phase: "validating", text: "Validating SPT installation...", progress: 0);

            var context = await orchestrator.RunPipelineAsync(cmdArgs.Args, token);
            pendingScanState.UpdateState(
                context.Mods,
                context.PendingConfirmations,
                context.SptVersion,
                context.MisplacedReport
            );
            var response = ScanResponseMapper.Map(context);
            return Results.Ok(response);
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private static async Task<IResult> PostIgnoreAsync(
        [FromServices] IIgnoreService ignoreService,
        HttpRequest request,
        [FromServices] IPendingScanState? pendingScanState = null,
        CancellationToken token = default
    )
    {
        IgnoreRequest? req =
            await request.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.IgnoreRequest,
                cancellationToken: token
            ) as IgnoreRequest;
        if (
            req != null
            && req.Id > 0
            && !string.IsNullOrEmpty(req.LocalVersion)
            && !string.IsNullOrEmpty(req.LatestVersion)
        )
        {
            await ignoreService.AddIgnoreAsync(req.Id, req.LocalVersion, req.LatestVersion, token);
            if (pendingScanState != null)
            {
                var match = pendingScanState.Mods.FirstOrDefault(m => m.Api.ApiModId == req.Id);
                if (match != null)
                {
                    var updated = match with
                    {
                        Update = match.Update with
                        {
                            UpdateSuppressed = true,
                            UpdateSuppressedSource = IgnoreSource.User,
                        },
                    };
                    pendingScanState.UpdateMod(updated);
                }
            }
            return Results.Ok(new MessageResponse($"Ignored {req.Id}"));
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
        CancellationToken token = default
    )
    {
        await ignoreService.RemoveIgnoreAsync(modId, token);
        if (pendingScanState != null)
        {
            var match = pendingScanState.Mods.FirstOrDefault(m => m.Api.ApiModId == modId);
            if (match != null)
            {
                var updated = match with
                {
                    Update = match.Update with { UpdateSuppressed = false, UpdateSuppressedSource = null },
                };
                pendingScanState.UpdateMod(updated);
            }
        }
        return Results.Ok(new MessageResponse($"Removed ignore for {modId}"));
    }

    private static async Task<IResult> PostConfirmAsync(
        HttpRequest request,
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
        CancellationToken token = default
    )
    {
        var req =
            await request.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.ConfirmMatchRequest,
                cancellationToken: token
            ) as ConfirmMatchRequest;

        if (req == null || string.IsNullOrWhiteSpace(req.LocalGuid))
        {
            return Results.BadRequest(new ErrorResponse("Invalid request"));
        }

        if (!pendingState.TryGetConfirmation(req.LocalGuid, out var confirmation) || confirmation == null)
        {
            var cached = await cacheService.LoadCacheAsync(token);
            if (cached?.Response?.Mods is { Count: > 0 })
            {
                HydratePendingStateFromCacheRecord(cached, pendingState);
                pendingState.TryGetConfirmation(req.LocalGuid, out confirmation);
            }
        }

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

        var path =
            initService.ResolveSptPath(cmdArgs.Args)
            ?? (cmdArgs.Args.Length > 0 ? cmdArgs.Args[0] : Environment.CurrentDirectory);

        var sptVer = pendingState.SptVersion;

        if (req.Accept)
        {
            var targetApiModId = confirmation?.ApiMatch.Id ?? req.ApiModId!.Value;
            await confirmedStore.SaveConfirmationAsync(req.LocalGuid, targetApiModId, token);

            ModSearchResult? apiMatch = confirmation?.ApiMatch;
            if ((apiMatch is null || apiMatch.Versions is null) && modSearchClient is not null && targetApiModId > 0)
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

        var contextForMap = new UpdateWorkflowContext
        {
            Args = cmdArgs.Args,
            Mods = pendingState.Mods.ToList(),
            PendingConfirmations = pendingState.PendingConfirmations.ToList(),
            SptPath = path,
            SptVersion = sptVer,
            MisplacedReport = pendingState.MisplacedReport,
        };

        var scanResponse = ScanResponseMapper.Map(contextForMap);
        await cacheService.SaveCacheAsync(new ScanCacheRecord(DateTimeOffset.UtcNow, path, scanResponse), token);

        return Results.Ok(mod.ToDto(pendingState.PendingConfirmations));
    }

    private static async Task<IResult> GetConfirmedMatchesAsync(
        [FromServices] IConfirmedMatchStore confirmedStore,
        [FromServices] IPendingScanState pendingState,
        [FromServices] IScanCacheService cacheService,
        CancellationToken token
    )
    {
        var matches = await confirmedStore.LoadAsync(token);
        if (pendingState.Mods.Count == 0 && matches.Count > 0)
        {
            var cached = await cacheService.LoadCacheAsync(token);
            if (cached?.Response?.Mods is { Count: > 0 })
            {
                HydratePendingStateFromCacheRecord(cached, pendingState);
            }
        }

        var list = new List<ConfirmedMatchDto>(matches.Count);
        foreach (var kvp in matches)
        {
            var mod = pendingState.Mods.FirstOrDefault(m =>
                string.Equals(m.Local.Guid, kvp.Key, StringComparison.OrdinalIgnoreCase)
            );
            list.Add(
                new ConfirmedMatchDto(
                    LocalGuid: kvp.Key,
                    ApiModId: kvp.Value,
                    LocalName: mod?.Local.LocalName,
                    ApiName: mod?.Api.ApiName
                )
            );
        }

        return Results.Ok(list);
    }

    private static async Task<IResult> PostUnlinkConfirmAsync(
        HttpRequest request,
        [FromServices] IPendingScanState pendingState,
        [FromServices] IConfirmedMatchStore confirmedStore,
        [FromServices] IScanCacheService cacheService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IInitializationService initService,
        CancellationToken token = default
    )
    {
        var req =
            await request.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.UnlinkMatchRequest,
                cancellationToken: token
            ) as UnlinkMatchRequest;

        if (req == null || string.IsNullOrWhiteSpace(req.LocalGuid))
        {
            return Results.BadRequest(new ErrorResponse("Invalid request"));
        }

        await confirmedStore.RemoveConfirmationAsync(req.LocalGuid, token);

        if (pendingState.Mods.Count == 0)
        {
            var cached = await cacheService.LoadCacheAsync(token);
            if (cached?.Response?.Mods is { Count: > 0 })
            {
                HydratePendingStateFromCacheRecord(cached, pendingState);
            }
        }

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

        var path =
            initService.ResolveSptPath(cmdArgs.Args)
            ?? (cmdArgs.Args.Length > 0 ? cmdArgs.Args[0] : Environment.CurrentDirectory);

        var contextForMap = new UpdateWorkflowContext
        {
            Args = cmdArgs.Args,
            Mods = pendingState.Mods.ToList(),
            PendingConfirmations = pendingState.PendingConfirmations.ToList(),
            SptPath = path,
            SptVersion = pendingState.SptVersion,
            MisplacedReport = pendingState.MisplacedReport,
        };

        var scanResponse = ScanResponseMapper.Map(contextForMap);
        await cacheService.SaveCacheAsync(new ScanCacheRecord(DateTimeOffset.UtcNow, path, scanResponse), token);

        return Results.Ok(mod.ToDto(pendingState.PendingConfirmations));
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
        var ignored = await updateOrchestrationService.ApplyIgnoredUpdatesAsync(enriched, token);
        mod = ignored.Count > 0 ? ignored[0] : mod;
        var (compatibleMods, _) = compatibilityService.CheckModVersionCompatibility([mod], sptVersion);
        mod = compatibleMods.Count > 0 ? compatibleMods[0] : mod;
        pendingState.UpdateMod(mod);

        var installedGuids = pendingState
            .Mods.Where(m => !string.IsNullOrWhiteSpace(m.Local.Guid))
            .Select(m => m.Local.Guid)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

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
        [FromServices] CheckModsExtended.Utils.IFileSystem? fileSystem = null
    )
    {
        if (
            string.IsNullOrWhiteSpace(req.Target)
            || !SecurityHelper.IsValidSystemOpenTarget(req.Target, fileSystem: fileSystem)
        )
        {
            return Results.BadRequest(new ErrorResponse("Target is required"));
        }

        OneOf.OneOf<OneOf.Types.Success, ApiError> result = browserLauncher.TryOpenUrl(req.Target);
        return result.Match(
            success => Results.Ok(new MessageResponse("Opened target")),
            apiError => Results.BadRequest(new ErrorResponse(apiError.Message))
        );
    }
}
