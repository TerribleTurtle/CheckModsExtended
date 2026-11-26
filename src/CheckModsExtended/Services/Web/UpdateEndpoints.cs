using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Registers the REST API endpoints for mod update planning and installation.
/// </summary>
public static class UpdateEndpoints
{
    /// <summary>
    /// Maps the update endpoints to the provided route group builder.
    /// </summary>
    /// <param name="api">The route group builder.</param>
    public static void MapUpdateEndpoints(RouteGroupBuilder api)
    {
        api.MapPost("/updates/plan", PlanUpdatesAsync);
        api.MapPost("/updates/install", InstallUpdatesAsync);
    }

    private static async Task<IResult> PlanUpdatesAsync(
        [FromBody] UpdateModsRequest? request,
        [FromServices] IModInstallerService installerService,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IWebProgressTracker progressTracker,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        CancellationToken cancellationToken = default
    )
    {
        return await ExecuteUpdatesAsync(
            request,
            dryRun: true,
            installerService,
            pendingScanState,
            initService,
            cmdArgs,
            progressTracker,
            cacheService,
            sptInstall,
            cancellationToken
        );
    }

    private static async Task<IResult> InstallUpdatesAsync(
        [FromBody] UpdateModsRequest? request,
        [FromServices] IModInstallerService installerService,
        [FromServices] IPendingScanState pendingScanState,
        [FromServices] IInitializationService initService,
        [FromServices] CommandLineArgs cmdArgs,
        [FromServices] IWebProgressTracker progressTracker,
        [FromServices] IScanCacheService? cacheService = null,
        [FromServices] ISptInstallationService? sptInstall = null,
        CancellationToken cancellationToken = default
    )
    {
        return await ExecuteUpdatesAsync(
            request,
            dryRun: false,
            installerService,
            pendingScanState,
            initService,
            cmdArgs,
            progressTracker,
            cacheService,
            sptInstall,
            cancellationToken
        );
    }

    private static async Task<IResult> ExecuteUpdatesAsync(
        UpdateModsRequest? request,
        bool dryRun,
        IModInstallerService installerService,
        IPendingScanState pendingScanState,
        IInitializationService initService,
        CommandLineArgs cmdArgs,
        IWebProgressTracker progressTracker,
        IScanCacheService? cacheService,
        ISptInstallationService? sptInstall,
        CancellationToken cancellationToken
    )
    {
        await WebEndpoints.WorkspaceLock.WaitAsync(cancellationToken);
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
                cancellationToken
            );

            var req = request ?? new UpdateModsRequest();
            var mods = pendingScanState.Mods;
            if (mods == null || mods.Count == 0)
            {
                return Results.BadRequest(new ErrorResponse("No scan state available or no mods found."));
            }

            var hasIdFilter = req.ModIds is { Count: > 0 };
            var hasNameFilter = req.ModNames is { Count: > 0 };

            IEnumerable<Mod> candidateMods;
            if (hasIdFilter || hasNameFilter)
            {
                candidateMods = mods.Where(m =>
                {
                    var idMatch = hasIdFilter && m.Api.ApiModId.HasValue && req.ModIds!.Contains(m.Api.ApiModId.Value);
                    var nameMatch =
                        hasNameFilter
                        && req.ModNames!.Any(name =>
                            string.Equals(name, m.DisplayName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(name, m.Local.LocalName, StringComparison.OrdinalIgnoreCase)
                        );
                    return (idMatch || nameMatch) && IsModEligibleForUpdate(m);
                });
            }
            else
            {
                candidateMods = mods.Where(IsModEligibleForUpdate);
            }

            var seenApiIds = new HashSet<int>();
            var seenMods = new HashSet<Mod>(ReferenceEqualityComparer.Instance);
            var targetMods = new List<Mod>();

            foreach (var mod in candidateMods)
            {
                if (mod.Api.ApiModId.HasValue)
                {
                    if (seenApiIds.Add(mod.Api.ApiModId.Value))
                    {
                        targetMods.Add(mod);
                    }
                }
                else
                {
                    if (seenMods.Add(mod))
                    {
                        targetMods.Add(mod);
                    }
                }
            }

            if (targetMods.Count == 0)
            {
                return Results.BadRequest(new ErrorResponse("No matching mods found for update."));
            }

            var options = new ModInstallOptions(
                ComponentFilter: string.IsNullOrWhiteSpace(req.ComponentFilter) ? "all" : req.ComponentFilter,
                DryRun: dryRun,
                KeepExtraFiles: req.KeepExtraFiles,
                CreateBackup: req.CreateBackup
            );

            var results = new List<ModInstallResult>();
            for (var i = 0; i < targetMods.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var mod = targetMods[i];
                var currentStep = i + 1;
                var totalSteps = targetMods.Count;
                var actionVerb = dryRun ? "Planning update for" : "Updating";

                progressTracker.ReportStep(
                    phase: "Update",
                    text: $"{actionVerb} {mod.DisplayName} ({currentStep}/{totalSteps})",
                    current: currentStep,
                    total: totalSteps,
                    activeItem: mod.DisplayName,
                    progress: (double)i / totalSteps * 100.0
                );

                var result = await installerService.InstallModUpdateAsync(mod, sptPath, options, cancellationToken);
                results.Add(result);

                if (!dryRun && result.Success)
                {
                    var installedCompat =
                        mod.Update.IsLocalSptIncompatible
                        && !string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString)
                        && string.Equals(
                            result.NewVersion,
                            mod.Update.CompatibleVersionString,
                            StringComparison.OrdinalIgnoreCase
                        );
                    var updatedMod = mod with
                    {
                        Local = mod.Local with { LocalVersion = result.NewVersion },
                        Update = mod.Update with
                        {
                            LatestVersion = installedCompat ? result.NewVersion : mod.Update.LatestVersion,
                            CompatibleVersionString = installedCompat ? null : mod.Update.CompatibleVersionString,
                            UpdateStatus = UpdateStatus.UpToDate,
                            IsLocalSptIncompatible = false,
                            IncompatibilityReason = null,
                        },
                    };
                    pendingScanState.UpdateMod(updatedMod);
                }
            }

            if (!dryRun && results.Any(r => r.Success))
            {
                await WebEndpoints.SavePendingStateToCacheAsync(
                    pendingScanState,
                    cacheService,
                    cmdArgs,
                    sptPath,
                    cancellationToken
                );
            }

            progressTracker.ReportStep(
                phase: "Update",
                text: dryRun ? "Update planning complete." : "Updates complete.",
                current: targetMods.Count,
                total: targetMods.Count,
                activeItem: null,
                progress: 100.0
            );

            return Results.Ok(new UpdateModsResponse(results));
        }
        finally
        {
            WebEndpoints.WorkspaceLock.Release();
        }
    }

    private static bool IsModEligibleForUpdate(Mod m)
    {
        return m.IsEligibleForInstall();
    }
}
