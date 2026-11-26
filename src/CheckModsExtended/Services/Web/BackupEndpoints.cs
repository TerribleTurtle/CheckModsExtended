using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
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
        [FromServices] IInitializationService? initService = null,
        [FromServices] CommandLineArgs? cmdArgs = null,
        CancellationToken token = default
    )
    {
        var sptPath = initService != null && cmdArgs != null ? initService.ResolveSptPath(cmdArgs.Args) : null;
        var backups = await backupService.GetBackupsAsync(mod, sptPath, token);
        return Results.Ok(new BackupsResponse(backups));
    }

    private static async Task<IResult> RestoreBackupAsync(
        [FromBody] RestoreBackupRequest? request,
        [FromServices] IModBackupService backupService,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IPendingScanState? pendingScanState = null,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] ICompatibilityValidationService? compatibilityService = null,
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

        await WebEndpoints.WorkspaceLock.WaitAsync(token);
        try
        {
            var sptPath = initService.ResolveSptPath(cmdArgs.Args);
            if (string.IsNullOrWhiteSpace(sptPath))
            {
                return Results.BadRequest(new ErrorResponse("SPT installation path could not be resolved."));
            }

            var backups = await backupService.GetBackupsAsync(request.ModIdOrName, sptPath, token);
            ModBackupEntry? targetBackup;

            if (!string.IsNullOrWhiteSpace(request.BackupZipPath))
            {
                targetBackup = backups.FirstOrDefault(b =>
                    string.Equals(b.BackupZipPath, request.BackupZipPath, StringComparison.OrdinalIgnoreCase)
                );
                if (targetBackup == null && !string.IsNullOrWhiteSpace(request.ModIdOrName))
                {
                    var allBackups = await backupService.GetBackupsAsync(null, sptPath, token);
                    targetBackup = allBackups.FirstOrDefault(b =>
                        string.Equals(b.BackupZipPath, request.BackupZipPath, StringComparison.OrdinalIgnoreCase)
                    );
                }
            }
            else
            {
                targetBackup = backups.OrderByDescending(b => b.CreatedAtUtc).FirstOrDefault();
            }

            if (targetBackup == null)
            {
                return Results.NotFound(new ErrorResponse("No matching backup archive found."));
            }

            if (
                !string.IsNullOrWhiteSpace(targetBackup.SptPath)
                && !ModPathUtils.ArePathsEquivalent(targetBackup.SptPath, sptPath)
            )
            {
                return Results.BadRequest(new ErrorResponse("Backup belongs to a different SPT installation."));
            }

            var result = await backupService.RestoreBackupAsync(targetBackup, sptPath, token);
            if (result.TryPickT1(out var err, out _))
            {
                return Results.BadRequest(new ErrorResponse(err.Message));
            }

            if (pendingScanState != null)
            {
                await WebEndpoints.EnsurePendingStateHydratedAsync(
                    pendingScanState,
                    cacheService,
                    sptInstall,
                    sptPath,
                    token
                );

                var match = pendingScanState.Mods.FirstOrDefault(m =>
                    (targetBackup.ApiModId.HasValue && m.Api.ApiModId == targetBackup.ApiModId.Value)
                    || string.Equals(m.DisplayName, targetBackup.ModName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Local.LocalName, targetBackup.ModName, StringComparison.OrdinalIgnoreCase)
                );
                if (match == null && !string.IsNullOrWhiteSpace(request.ModIdOrName))
                {
                    var hasFilterId = int.TryParse(request.ModIdOrName, out var filterId);
                    match = pendingScanState.Mods.FirstOrDefault(m =>
                        (hasFilterId && m.Api.ApiModId == filterId)
                        || string.Equals(m.DisplayName, request.ModIdOrName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.Local.LocalName, request.ModIdOrName, StringComparison.OrdinalIgnoreCase)
                    );
                }

                if (match != null)
                {
                    UpdateStatus nextStatus;
                    if (!string.IsNullOrWhiteSpace(match.Update.BlockReason))
                    {
                        nextStatus = UpdateStatus.UpdateBlocked;
                    }
                    else if (string.IsNullOrWhiteSpace(match.Update.LatestVersion))
                    {
                        nextStatus = UpdateStatus.Unknown;
                    }
                    else if (SemVer.AreVersionsEquivalent(targetBackup.Version, match.Update.LatestVersion))
                    {
                        nextStatus = UpdateStatus.UpToDate;
                    }
                    else if (SemVer.CompareVersions(targetBackup.Version, match.Update.LatestVersion) > 0)
                    {
                        nextStatus = UpdateStatus.NewerInstalled;
                    }
                    else
                    {
                        nextStatus = UpdateStatus.UpdateAvailable;
                    }

                    var updatedMod = match with
                    {
                        Local = match.Local with { LocalVersion = targetBackup.Version, LocalSptVersion = null },
                        Update = match.Update with
                        {
                            UpdateStatus = nextStatus,
                            IsLocalSptIncompatible = false,
                            IncompatibilityReason = null,
                        },
                    };

                    var sptVer = pendingScanState.SptVersion;
                    if (compatibilityService != null && sptVer != null)
                    {
                        var (checkedMods, _) = compatibilityService.CheckModVersionCompatibility([updatedMod], sptVer);
                        if (checkedMods.Count > 0)
                        {
                            updatedMod = checkedMods[0];
                        }
                    }

                    pendingScanState.UpdateMod(updatedMod);
                }
            }

            await WebEndpoints.SavePendingStateToCacheAsync(pendingScanState, cacheService, cmdArgs, sptPath, token);

            return Results.Ok(
                new RestoreBackupResponse(
                    targetBackup.ModName,
                    targetBackup.Version,
                    targetBackup.BackupZipPath,
                    $"Restored {targetBackup.ModName} to v{targetBackup.Version}."
                )
            );
        }
        finally
        {
            WebEndpoints.WorkspaceLock.Release();
        }
    }

    private static async Task<IResult> CreateBackupsAsync(
        [FromBody] CreateBackupRequest? request,
        [FromServices] IModBackupService backupService,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IFileSystem? fileSystem = null,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        CancellationToken token = default
    )
    {
        await WebEndpoints.WorkspaceLock.WaitAsync(token);
        try
        {
            var sptPath = initService.ResolveSptPath(cmdArgs.Args);
            if (string.IsNullOrWhiteSpace(sptPath))
            {
                return Results.BadRequest(new ErrorResponse("SPT installation path could not be resolved."));
            }

            await WebEndpoints.EnsurePendingStateHydratedAsync(
                pendingScanState,
                cacheService,
                sptInstall,
                sptPath,
                token
            );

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
        finally
        {
            WebEndpoints.WorkspaceLock.Release();
        }
    }
}
