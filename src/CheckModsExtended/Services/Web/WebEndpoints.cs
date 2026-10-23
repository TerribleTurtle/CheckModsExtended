using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SemanticVersioning;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Registers the REST API endpoints for the Web Manager GUI.
/// </summary>
public static class WebEndpoints
{
    private static readonly SemaphoreSlim _statusLock = new(1, 1);

    /// <summary>
    /// Maps the Web Manager endpoints to the provided application.
    /// </summary>
    /// <param name="app">The web application.</param>
    /// <param name="args">Command line arguments.</param>
    public static void MapEndpoints(WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api");

        api.MapGet("/status", GetStatusAsync);
        api.MapGet("/cache", GetCacheAsync);
        api.MapGet("/local", GetLocalScanAsync);
        api.MapPost("/scan", PostScanAsync);
        api.MapGet("/scan/progress", GetScanProgressAsync);
        api.MapPost("/ignore", PostIgnoreAsync);
        api.MapGet("/ignores", GetIgnoresAsync);
        api.MapDelete("/ignore/{modId}", DeleteIgnoreAsync);
        api.MapPost("/confirm", PostConfirmAsync);
        SettingsEndpoints.MapSettingsEndpoints(api);
        app.MapPost("/api/system/open", PostSystemOpen);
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
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ScanProgress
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
                initService.GetValidatedSptPath(cmdArgs.Args)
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
                new StatusResponse("running", VersionInfo.SemVer, sptVer?.ToString(), latestAppVersion, updateAvailable)
            );
        }
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
        finally
        {
            _statusLock.Release();
        }
    }

    private static async Task<IResult> GetCacheAsync(
        [FromServices] IScanCacheService cacheService,
        CancellationToken token
    )
    {
        try
        {
            ScanCacheRecord? cache = await cacheService.LoadCacheAsync(token);
            if (cache != null)
            {
                return Results.Ok(cache);
            }
            return Results.NotFound(new ErrorResponse("No cache available"));
        }
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> GetLocalScanAsync(
        [FromServices] IInitializationService initService,
        [FromServices] IModScannerService scannerService,
        [FromServices] IModReconciliationService reconciliationService,
        [FromServices] CommandLineArgs cmdArgs,
        CancellationToken token
    )
    {
        try
        {
            string path = cmdArgs.Args.Length > 0 ? cmdArgs.Args[0] : Environment.CurrentDirectory;
            var sptPath = initService.GetValidatedSptPath(new[] { path });
            if (sptPath == null)
            {
                return Results.Ok(new LocalScanResponse(new System.Collections.Generic.List<ModDto>()));
            }

            var (serverMods, clientMods) = await scannerService.ScanAllModsAsync(sptPath, token);
            var result = reconciliationService.ReconcileMods(serverMods, clientMods);

            return Results.Ok(new LocalScanResponse(result.Mods.Select(m => m.ToDto()).ToList()));
        }
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> PostScanAsync(
        [FromServices] IUpdateWorkflowOrchestrator orchestrator,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] ICacheManager cacheManager,
        [FromServices] IPendingScanState pendingScanState,
        CancellationToken token
    )
    {
        try
        {
            pluginScanCache.Clear();
            cacheManager.Clear();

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
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> PostIgnoreAsync(
        [FromServices] IIgnoreService ignoreService,
        HttpRequest request,
        CancellationToken token
    )
    {
        try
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
                return Results.Ok(new MessageResponse($"Ignored {req.Id}"));
            }
            return Results.BadRequest(new ErrorResponse("Missing or invalid mod parameters"));
        }
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> GetIgnoresAsync(
        [FromServices] IIgnoreService ignoreService,
        CancellationToken token
    )
    {
        try
        {
            System.Collections.Generic.IReadOnlyList<IgnoredUpdate> existing = await ignoreService.GetIgnoresAsync(
                token
            );
            return Results.Ok(existing);
        }
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> DeleteIgnoreAsync(
        int modId,
        [FromServices] IIgnoreService ignoreService,
        CancellationToken token
    )
    {
        try
        {
            await ignoreService.RemoveIgnoreAsync(modId, token);
            return Results.Ok(new MessageResponse($"Removed ignore for {modId}"));
        }
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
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
        CancellationToken token
    )
    {
        try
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
                return Results.NotFound(new ErrorResponse("Pending confirmation not found"));
            }

            var mod = pendingState.Mods.FirstOrDefault(m => m.Local.Guid == req.LocalGuid);
            if (mod == null)
            {
                return Results.NotFound(new ErrorResponse("Mod not found in state"));
            }

            var path =
                initService.GetValidatedSptPath(cmdArgs.Args)
                ?? (cmdArgs.Args.Length > 0 ? cmdArgs.Args[0] : Environment.CurrentDirectory);

            var sptVer = pendingState.SptVersion;

            if (req.Accept)
            {
                await confirmedStore.SaveConfirmationAsync(req.LocalGuid, confirmation.ApiMatch.Id, token);
                mod = mod.WithApiMatch(confirmation.ApiMatch);
                pendingState.RemoveConfirmation(req.LocalGuid);
                pendingState.UpdateMod(mod);

                sptVer ??= await sptInstall.GetAndValidateSptVersionAsync(path, token);
                if (sptVer != null)
                {
                    var enriched = await enrichmentService.EnrichAllWithVersionDataAsync([mod], sptVer, token);
                    var ignored = await updateOrchestrationService.ApplyIgnoredUpdatesAsync(enriched, token);
                    mod = ignored.Count > 0 ? ignored[0] : mod;
                    pendingState.UpdateMod(mod);

                    var installedGuids = pendingState
                        .Mods.Where(m => !string.IsNullOrWhiteSpace(m.Local.Guid))
                        .Select(m => m.Local.Guid)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var (updatedMods, _) = await dependencyService.AnalyzeDependenciesAsync(
                        pendingState.Mods,
                        installedGuids,
                        progress: null,
                        cancellationToken: token
                    );

                    foreach (var updated in updatedMods)
                    {
                        pendingState.UpdateMod(updated);
                    }

                    mod = pendingState.Mods.FirstOrDefault(m => m.Local.Guid == req.LocalGuid) ?? mod;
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
        catch (Exception ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static IResult PostSystemOpen(OpenSystemRequest req, [FromServices] IBrowserLauncher browserLauncher)
    {
        if (string.IsNullOrWhiteSpace(req.Target))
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
