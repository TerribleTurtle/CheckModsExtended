using System;
using System.Linq;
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
/// Registers the REST API endpoints for mod backups and rollbacks.
/// </summary>
public static class BackupEndpoints
{
    /// <summary>
    /// Maps the backup endpoints to the provided route group builder.
    /// </summary>
    /// <param name="api">The route group builder.</param>
    public static void MapBackupEndpoints(RouteGroupBuilder api)
    {
        api.MapGet("/backups", GetBackupsAsync);
        api.MapPost("/backups/restore", RestoreBackupAsync);
    }

    private static async Task<IResult> GetBackupsAsync(
        [FromQuery] string? mod,
        [FromServices] IModBackupService backupService,
        CancellationToken token
    )
    {
        var backups = await backupService.GetBackupsAsync(mod, token);
        return Results.Ok(new BackupsResponse(backups));
    }

    private static async Task<IResult> RestoreBackupAsync(
        [FromBody] RestoreBackupRequest? request,
        [FromServices] IModBackupService backupService,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        CancellationToken token
    )
    {
        if (
            request == null
            || (string.IsNullOrWhiteSpace(request.BackupZipPath) && string.IsNullOrWhiteSpace(request.ModIdOrName))
        )
        {
            return Results.BadRequest(new ErrorResponse("Either BackupZipPath or ModIdOrName must be specified."));
        }

        var sptPath = initService.ResolveSptPath(cmdArgs.Args);
        if (string.IsNullOrWhiteSpace(sptPath))
        {
            return Results.BadRequest(new ErrorResponse("SPT installation path could not be resolved."));
        }

        var backups = await backupService.GetBackupsAsync(request.ModIdOrName, token);
        ModBackupEntry? targetBackup;

        if (!string.IsNullOrWhiteSpace(request.BackupZipPath))
        {
            targetBackup = backups.FirstOrDefault(b =>
                string.Equals(b.BackupZipPath, request.BackupZipPath, StringComparison.OrdinalIgnoreCase)
            );
        }
        else
        {
            targetBackup = backups.OrderByDescending(b => b.CreatedAtUtc).FirstOrDefault();
        }

        if (targetBackup == null)
        {
            return Results.NotFound(new ErrorResponse("No matching backup archive found."));
        }

        var result = await backupService.RestoreBackupAsync(targetBackup, sptPath, token);
        return result.Match<IResult>(
            _ =>
                Results.Ok(
                    new RestoreBackupResponse(
                        targetBackup.ModName,
                        targetBackup.Version,
                        targetBackup.BackupZipPath,
                        $"Restored {targetBackup.ModName} to v{targetBackup.Version}."
                    )
                ),
            err => Results.BadRequest(new ErrorResponse(err.Message))
        );
    }
}
