using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Registers the REST API endpoints for system maintenance, diagnostics, and path configuration.
/// </summary>
public static class SystemEndpoints
{
    /// <summary>
    /// Maps the system endpoints to the provided route group builder.
    /// </summary>
    /// <param name="api">The route group builder.</param>
    public static void MapSystemEndpoints(RouteGroupBuilder api)
    {
        api.MapPost("/system/path", SetSptPathAsync);
        api.MapPost("/system/diag", ExportDiagnosticsAsync);
        api.MapPost("/system/clean", CleanAppDataAsync);
    }

    private static async Task<IResult> SetSptPathAsync(
        [FromBody] SetSptPathRequest? request,
        [FromServices] ISptInstallationService sptInstall,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IPluginScanCache pluginScanCache,
        CancellationToken token
    )
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Path) || !Directory.Exists(request.Path))
        {
            return Results.BadRequest(new ErrorResponse("The specified path does not exist or is invalid."));
        }

        var sptVer = await sptInstall.GetAndValidateSptVersionAsync(request.Path, token);
        if (sptVer == null)
        {
            return Results.BadRequest(new ErrorResponse("The specified directory is not a valid SPT installation."));
        }

        var fullPath = Path.GetFullPath(request.Path);
        cmdArgs.SetSptPath(fullPath);
        pluginScanCache.Clear();
        pendingScanState.UpdateState([], []);

        return Results.Ok(new SetSptPathResponse(fullPath, sptVer.ToString(), true));
    }

    private static async Task<IResult> ExportDiagnosticsAsync(
        [FromServices] IDiagnosticService diagnosticService,
        CancellationToken token
    )
    {
        var archivePath = await diagnosticService.ExportLogsAsync(token);
        if (string.IsNullOrWhiteSpace(archivePath))
        {
            return Results.BadRequest(
                new ErrorResponse("Failed to export diagnostic bundle: no logs found or export failed.")
            );
        }

        return Results.Ok(new DiagExportResponse(archivePath, $"Diagnostic bundle exported to {archivePath}."));
    }

    private static async Task<IResult> CleanAppDataAsync(
        [FromServices] IMaintenanceService maintenanceService,
        [FromServices] ICacheManager cacheManager,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] IPendingScanState pendingScanState,
        CancellationToken token
    )
    {
        pluginScanCache.Clear();
        cacheManager.Clear();
        pendingScanState.UpdateState([], []);

        var success = await maintenanceService.CleanAppDataAsync(token);
        if (!success)
        {
            return Results.BadRequest(
                new ErrorResponse("Application data directory does not exist or could not be cleaned.")
            );
        }

        return Results.Ok(new MessageResponse("Application cache and state cleared."));
    }
}
