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
        [FromServices] IPendingScanState? pendingScanState = null,
        CancellationToken token = default
    )
    {
        var sptPath =
            initService != null
                ? initService.ResolveSptPath(WebEndpoints.ResolveActiveArgs(cmdArgs, pendingScanState))
                : null;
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
        [FromServices] IUpdateOrchestrationService? updateOrchestrationService = null,
        [FromServices] IModDependencyService? dependencyService = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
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
            var sptPath = initService.ResolveSptPath(WebEndpoints.ResolveActiveArgs(cmdArgs, pendingScanState));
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
                if (ModBackupService.HasAmbiguousModTargets(backups))
                {
                    return Results.BadRequest(
                        new ErrorResponse(
                            $"Backup filter '{request.ModIdOrName}' matched multiple mods. Specify an exact mod name, API mod ID, or BackupZipPath."
                        )
                    );
                }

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

            Mod? restoredMod = null;
            if (pendingScanState != null)
            {
                await WebEndpoints.EnsurePendingStateHydratedAsync(
                    pendingScanState,
                    cacheService,
                    sptInstall,
                    sptPath,
                    ignoredStore,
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
                    if (
                        string.IsNullOrWhiteSpace(match.Update.LatestVersion)
                        || string.Equals(
                            match.Update.LatestVersion.Trim(),
                            "Unknown",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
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
                    else if (!string.IsNullOrWhiteSpace(match.Update.BlockReason))
                    {
                        nextStatus = UpdateStatus.UpdateBlocked;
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
                            UpdateSuppressed = false,
                            UpdateSuppressedSource = null,
                            UpdateDependencyChanges = null,
                        },
                    };

                    var sptVer = pendingScanState.SptVersion;
                    if (sptVer == null && sptInstall != null)
                    {
                        sptVer = await sptInstall.GetAndValidateSptVersionAsync(sptPath, token);
                        if (sptVer != null)
                        {
                            pendingScanState.UpdateState(
                                pendingScanState.Mods,
                                pendingScanState.PendingConfirmations,
                                sptVer,
                                pendingScanState.MisplacedReport
                            );
                        }
                    }

                    if (compatibilityService != null && sptVer != null)
                    {
                        var (checkedMods, _) = compatibilityService.CheckModVersionCompatibility([updatedMod], sptVer);
                        if (checkedMods.Count > 0)
                        {
                            updatedMod = checkedMods[0];
                        }
                    }

                    if (updateOrchestrationService != null)
                    {
                        var afterIgnores = await updateOrchestrationService.ApplyIgnoredUpdatesAsync(
                            [updatedMod],
                            token
                        );
                        if (afterIgnores.Count > 0)
                        {
                            updatedMod = afterIgnores[0];
                        }
                    }

                    pendingScanState.UpdateMod(updatedMod);

                    if (dependencyService != null && sptVer != null)
                    {
                        var installedGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var existing in pendingScanState.Mods)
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

                        var (analyzedMods, _) = await dependencyService.AnalyzeDependenciesAsync(
                            pendingScanState.Mods,
                            installedGuids,
                            progress: null,
                            sptVersion: sptVer,
                            cancellationToken: token
                        );

                        foreach (var analyzed in analyzedMods)
                        {
                            pendingScanState.UpdateMod(analyzed);
                        }

                        updatedMod = FindMatchingMod(pendingScanState.Mods, updatedMod) ?? updatedMod;
                    }

                    restoredMod = updatedMod;
                }
            }

            await WebEndpoints.SavePendingStateToCacheAsync(pendingScanState, cacheService, cmdArgs, sptPath, token);

            var updatedModDto = restoredMod?.ToDto(pendingScanState?.PendingConfirmations);

            return Results.Ok(
                new RestoreBackupResponse(
                    targetBackup.ModName,
                    targetBackup.Version,
                    targetBackup.BackupZipPath,
                    $"Restored {targetBackup.ModName} to v{targetBackup.Version}.",
                    updatedModDto
                )
            );
        }
        finally
        {
            WebEndpoints.WorkspaceLock.Release();
        }
    }

    private static Mod? FindMatchingMod(IReadOnlyList<Mod> mods, Mod target)
    {
        if (!string.IsNullOrWhiteSpace(target.Local.FilePath))
        {
            var byPath = mods.FirstOrDefault(m =>
                string.Equals(m.Local.Guid, target.Local.Guid, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.Local.FilePath, target.Local.FilePath, StringComparison.OrdinalIgnoreCase)
            );
            if (byPath != null)
            {
                return byPath;
            }
        }

        var byIdentity = mods.FirstOrDefault(m =>
            string.Equals(m.Local.Guid, target.Local.Guid, StringComparison.OrdinalIgnoreCase)
            && m.Local.IsServerMod == target.Local.IsServerMod
            && string.Equals(m.Local.LocalName, target.Local.LocalName, StringComparison.OrdinalIgnoreCase)
        );
        if (byIdentity != null)
        {
            return byIdentity;
        }

        return mods.FirstOrDefault(m =>
            string.Equals(m.Local.Guid, target.Local.Guid, StringComparison.OrdinalIgnoreCase)
        );
    }

    private static async Task<IResult> CreateBackupsAsync(
        [FromBody] CreateBackupRequest? request,
        [FromServices] IModBackupService backupService,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
        CancellationToken token = default
    )
    {
        await WebEndpoints.WorkspaceLock.WaitAsync(token);
        try
        {
            var sptPath = initService.ResolveSptPath(WebEndpoints.ResolveActiveArgs(cmdArgs, pendingScanState));
            if (string.IsNullOrWhiteSpace(sptPath))
            {
                return Results.BadRequest(new ErrorResponse("SPT installation path could not be resolved."));
            }

            await WebEndpoints.EnsurePendingStateHydratedAsync(
                pendingScanState,
                cacheService,
                sptInstall,
                sptPath,
                ignoredStore,
                token
            );

            var req = request ?? new CreateBackupRequest();
            var mods = pendingScanState.Mods;
            if (mods == null || mods.Count == 0)
            {
                return Results.BadRequest(new ErrorResponse("No scan state available or no mods found."));
            }

            var candidateMods = req.AllMods
                ? mods
                : ModTargetSelector.FilterByIdsOrNames(mods, req.ModIds, req.ModNames);

            var targetMods = ModTargetSelector.Deduplicate(candidateMods, collapseSharedApiModId: false);

            if (targetMods.Count == 0)
            {
                return Results.BadRequest(new ErrorResponse("No matching mods found to back up."));
            }

            var created = new List<ModBackupEntry>();
            var errors = new List<string>();

            foreach (var mod in targetMods)
            {
                var relPaths = backupService.CollectModRelativePaths(mod, sptPath);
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
