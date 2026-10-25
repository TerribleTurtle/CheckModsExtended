using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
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
        api.MapPost("/backups/create", CreateBackupsAsync);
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
        [FromServices] IPendingScanState? pendingScanState = null,
        CancellationToken token = default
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
            {
                if (pendingScanState != null)
                {
                    var match = pendingScanState.Mods.FirstOrDefault(m =>
                        (targetBackup.ApiModId.HasValue && m.Api.ApiModId == targetBackup.ApiModId.Value)
                        || string.Equals(m.DisplayName, targetBackup.ModName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.Local.LocalName, targetBackup.ModName, StringComparison.OrdinalIgnoreCase)
                    );
                    if (match != null)
                    {
                        var isUpToDate =
                            !string.IsNullOrWhiteSpace(match.Update.LatestVersion)
                            && string.Equals(
                                targetBackup.Version,
                                match.Update.LatestVersion,
                                StringComparison.OrdinalIgnoreCase
                            );
                        var updatedMod = match with
                        {
                            Local = match.Local with { LocalVersion = targetBackup.Version },
                            Update = match.Update with
                            {
                                UpdateStatus = isUpToDate ? UpdateStatus.UpToDate : UpdateStatus.UpdateAvailable,
                            },
                        };
                        pendingScanState.UpdateMod(updatedMod);
                    }
                }

                return Results.Ok(
                    new RestoreBackupResponse(
                        targetBackup.ModName,
                        targetBackup.Version,
                        targetBackup.BackupZipPath,
                        $"Restored {targetBackup.ModName} to v{targetBackup.Version}."
                    )
                );
            },
            err => Results.BadRequest(new ErrorResponse(err.Message))
        );
    }

    private static async Task<IResult> CreateBackupsAsync(
        [FromBody] CreateBackupRequest? request,
        [FromServices] IModBackupService backupService,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IFileSystem? fileSystem = null,
        CancellationToken token = default
    )
    {
        var sptPath = initService.ResolveSptPath(cmdArgs.Args);
        if (string.IsNullOrWhiteSpace(sptPath))
        {
            return Results.BadRequest(new ErrorResponse("SPT installation path could not be resolved."));
        }

        var req = request ?? new CreateBackupRequest();
        var mods = pendingScanState.Mods;
        if (mods == null || mods.Count == 0)
        {
            return Results.BadRequest(new ErrorResponse("No scan state available or no mods found."));
        }

        var hasIdFilter = req.ModIds is { Count: > 0 };
        var hasNameFilter = req.ModNames is { Count: > 0 };

        IEnumerable<Mod> candidateMods;
        if (req.AllMods || (!hasIdFilter && !hasNameFilter))
        {
            candidateMods = mods;
        }
        else
        {
            candidateMods = mods.Where(m =>
            {
                var idMatch = hasIdFilter && m.Api.ApiModId.HasValue && req.ModIds!.Contains(m.Api.ApiModId.Value);
                var nameMatch =
                    hasNameFilter
                    && req.ModNames!.Any(name =>
                        string.Equals(name, m.DisplayName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, m.Local?.LocalName, StringComparison.OrdinalIgnoreCase)
                    );
                return idMatch || nameMatch;
            });
        }

        var seenMods = new HashSet<Mod>(ReferenceEqualityComparer.Instance);
        var targetMods = new List<Mod>();
        foreach (var mod in candidateMods)
        {
            if (seenMods.Add(mod))
            {
                targetMods.Add(mod);
            }
        }

        if (targetMods.Count == 0)
        {
            return Results.BadRequest(new ErrorResponse("No matching mods found to back up."));
        }

        var created = new List<ModBackupEntry>();
        var errors = new List<string>();

        foreach (var mod in targetMods)
        {
            var relPaths = ModBackupService.CollectModRelativePaths(mod, sptPath, fileSystem);
            if (relPaths.Count == 0 && !string.IsNullOrWhiteSpace(mod.Local?.FilePath))
            {
                relPaths = [Path.GetRelativePath(sptPath, mod.Local.FilePath)];
            }

            var result = await backupService.CreateBackupAsync(mod, sptPath, relPaths, token);
            result.Switch(
                entry =>
                {
                    created.Add(entry);
                },
                error =>
                {
                    errors.Add($"{mod.DisplayName}: {error.Message}");
                }
            );
        }

        var message = created.Count > 0 ? $"Created {created.Count} backup(s)." : "No backups were created.";
        if (errors.Count > 0)
        {
            message += $" ({errors.Count} error(s))";
        }

        return Results.Ok(new CreateBackupResponse(created, errors, message));
    }
}
