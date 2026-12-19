using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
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
    private static string? s_lastExportedDiagnosticsDirectory;

    internal static string? LastExportedDiagnosticsDirectory
    {
        get { return Volatile.Read(ref s_lastExportedDiagnosticsDirectory); }
        set { Volatile.Write(ref s_lastExportedDiagnosticsDirectory, value); }
    }

    /// <summary>
    /// Maps the system endpoints to the provided route group builder.
    /// </summary>
    /// <param name="api">The route group builder.</param>
    public static void MapSystemEndpoints(RouteGroupBuilder api)
    {
        api.MapPost("/system/path", SetSptPathAsync);
        api.MapPost("/system/pick-folder", PickFolderAsync);
        api.MapPost("/system/diag", ExportDiagnosticsAsync);
        api.MapGet("/system/diag/download", DownloadDiagnosticsAsync);
        api.MapPost("/system/clean", CleanAppDataAsync);
    }

    private static async Task<IResult> PickFolderAsync(
        HttpRequest httpRequest,
        [FromServices] IFolderPickerService folderPicker,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPendingScanState? pendingScanState = null,
        CancellationToken token = default
    )
    {
        PickFolderRequest? req = null;
        if (
            httpRequest.ContentLength is > 0
            || !string.IsNullOrWhiteSpace(httpRequest.ContentType)
            || httpRequest.Headers.ContainsKey("Transfer-Encoding")
        )
        {
            if (!httpRequest.HasJsonContentType())
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            if (httpRequest.ContentLength is null or > 0 || httpRequest.Headers.ContainsKey("Transfer-Encoding"))
            {
                try
                {
                    req = await httpRequest.ReadFromJsonAsync(
                        CheckModsExtendedJsonSerializerContext.Default.PickFolderRequest,
                        token
                    );
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (JsonException)
                {
                    // Ignore empty/malformed optional body
                }
            }
        }

        if (!folderPicker.IsNativeDialogSupported)
        {
            return Results.Ok(new PickFolderResponse(null, true, false));
        }

        var initialPath = req?.InitialPath?.Trim();
        if (string.IsNullOrWhiteSpace(initialPath))
        {
            var activeArgs = WebEndpoints.ResolveActiveArgs(cmdArgs, pendingScanState);
            initialPath =
                initService.ResolveSptPath(activeArgs) ?? WebEndpoints.ResolveSafePositionalFallback(activeArgs);
        }

        var selected = await folderPicker.PickFolderAsync(initialPath, token);
        if (string.IsNullOrWhiteSpace(selected))
        {
            return Results.Ok(new PickFolderResponse(null, true, true));
        }

        return Results.Ok(new PickFolderResponse(selected, false, true));
    }

    private static async Task<IResult> SetSptPathAsync(
        [FromBody] SetSptPathRequest? request,
        [FromServices] ISptInstallationService sptInstall,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] IFileSystem fileSystem,
        [FromServices] IInitializationService? initService = null,
        [FromServices] ICacheManager? cacheManager = null,
        CancellationToken token = default
    )
    {
        if (
            request == null
            || string.IsNullOrWhiteSpace(request.Path)
            || SecurityHelper.ContainsTraversalSegment(request.Path)
        )
        {
            return Results.BadRequest(new ErrorResponse("The specified path does not exist or is invalid."));
        }

        var safePath = SecurityHelper.GetSafePath(request.Path);
        if (safePath == null || !fileSystem.DirectoryExists(safePath))
        {
            return Results.BadRequest(new ErrorResponse("The specified path does not exist or is invalid."));
        }

        await WebEndpoints.WorkspaceLock.WaitAsync(token);
        try
        {
            var resolvedPath = initService?.ResolveSptPath([safePath]) ?? safePath;
            var sptVer = await sptInstall.GetAndValidateSptVersionAsync(resolvedPath, token);
            if (sptVer == null)
            {
                return Results.BadRequest(
                    new ErrorResponse("The specified directory is not a valid SPT installation.")
                );
            }

            pendingScanState.SetActiveSptPath(resolvedPath);
            cacheManager?.Clear();
            pluginScanCache.Clear();
            pendingScanState.UpdateState([], []);

            return Results.Ok(new SetSptPathResponse(resolvedPath, sptVer.ToString(), true));
        }
        finally
        {
            WebEndpoints.WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> ExportDiagnosticsAsync(
        HttpRequest httpRequest,
        [FromServices] IDiagnosticService diagnosticService,
        CancellationToken token
    )
    {
        DiagExportRequest? req = null;
        if (
            httpRequest.ContentLength is > 0
            || !string.IsNullOrWhiteSpace(httpRequest.ContentType)
            || httpRequest.Headers.ContainsKey("Transfer-Encoding")
        )
        {
            if (!httpRequest.HasJsonContentType())
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            if (httpRequest.ContentLength is null or > 0 || httpRequest.Headers.ContainsKey("Transfer-Encoding"))
            {
                try
                {
                    req = await httpRequest.ReadFromJsonAsync(
                        CheckModsExtendedJsonSerializerContext.Default.DiagExportRequest,
                        token
                    );
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (JsonException)
                {
                    // Ignore empty/malformed optional body and fall back to default output path
                }
            }
        }

        var requestedDest = req?.OutputDirectory?.Trim();
        string? safeDest = null;
        if (!string.IsNullOrWhiteSpace(requestedDest))
        {
            if (
                requestedDest.StartsWith(@"\\", StringComparison.Ordinal)
                || requestedDest.StartsWith("//", StringComparison.Ordinal)
                || SecurityHelper.ContainsTraversalSegment(requestedDest)
            )
            {
                return Results.BadRequest(
                    new ErrorResponse("Output path cannot be a UNC path or contain relative path traversal.")
                );
            }

            safeDest = SecurityHelper.GetSafePath(requestedDest);
            if (safeDest == null)
            {
                return Results.BadRequest(
                    new ErrorResponse("Output path cannot be a UNC path or contain relative path traversal.")
                );
            }
        }

        string? archivePath;
        try
        {
            archivePath = await diagnosticService.ExportLogsAsync(safeDest, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Results.BadRequest(
                new ErrorResponse($"Could not write diagnostic bundle to the specified path: {ex.Message}")
            );
        }

        if (string.IsNullOrWhiteSpace(archivePath))
        {
            return Results.BadRequest(
                new ErrorResponse("Failed to export diagnostic bundle: no logs found or export failed.")
            );
        }

        var exportedDir = Path.GetDirectoryName(Path.GetFullPath(archivePath));
        if (!string.IsNullOrWhiteSpace(exportedDir))
        {
            LastExportedDiagnosticsDirectory = exportedDir;
        }

        return Results.Ok(new DiagExportResponse(archivePath, $"Diagnostic bundle exported to {archivePath}."));
    }

    private static async Task<IResult> DownloadDiagnosticsAsync(
        [FromServices] IDiagnosticService diagnosticService,
        [FromServices] IFileSystem fileSystem,
        CancellationToken token
    )
    {
        var archivePath = await diagnosticService.ExportLogsAsync(Path.GetTempPath(), token);
        if (string.IsNullOrWhiteSpace(archivePath) || !fileSystem.FileExists(archivePath))
        {
            return Results.BadRequest(
                new ErrorResponse("Failed to export diagnostic bundle: no logs found or export failed.")
            );
        }

        var fileName = Path.GetFileName(archivePath);
        byte[] bytes;
        try
        {
            await using var sourceStream = fileSystem.OpenRead(archivePath);
            using var memoryStream = new MemoryStream();
            await sourceStream.CopyToAsync(memoryStream, token);
            bytes = memoryStream.ToArray();
        }
        finally
        {
            try
            {
                if (fileSystem.FileExists(archivePath))
                {
                    fileSystem.DeleteFile(archivePath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore cleanup failure on temporary zip
            }
        }

        return Results.File(bytes, "application/zip", fileName);
    }

    private static async Task<IResult> CleanAppDataAsync(
        [FromServices] IMaintenanceService maintenanceService,
        [FromServices] ICacheManager cacheManager,
        [FromServices] IPluginScanCache pluginScanCache,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IIgnoredUpdateStore? ignoredUpdateStore = null,
        [FromServices] IConfirmedMatchStore? confirmedMatchStore = null,
        CancellationToken token = default
    )
    {
        await WebEndpoints.WorkspaceLock.WaitAsync(token);
        try
        {
            var success = await maintenanceService.CleanAppDataAsync(token);
            pluginScanCache.Clear();
            cacheManager.Clear();
            pendingScanState.UpdateState([], []);
            ignoredUpdateStore?.ClearCache();
            confirmedMatchStore?.ClearCache();

            if (!success)
            {
                return Results.BadRequest(
                    new ErrorResponse("Application data directory does not exist or could not be cleaned.")
                );
            }

            return Results.Ok(new MessageResponse("Application cache and state cleared."));
        }
        finally
        {
            WebEndpoints.WorkspaceLock.Release();
        }
    }
}
