using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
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
        [FromServices] IModDependencyService? dependencyService = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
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
            dependencyService,
            ignoredStore,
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
        [FromServices] IModDependencyService? dependencyService = null,
        [FromServices] IIgnoredUpdateStore? ignoredStore = null,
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
            dependencyService,
            ignoredStore,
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
        IModDependencyService? dependencyService,
        IIgnoredUpdateStore? ignoredStore,
        CancellationToken cancellationToken
    )
    {
        await WebEndpoints.WorkspaceLock.WaitAsync(cancellationToken);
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
                cancellationToken,
                ignoredStore
            );

            var req = request ?? new UpdateModsRequest();
            var mods = pendingScanState.Mods;
            if (mods == null || mods.Count == 0)
            {
                return Results.BadRequest(new ErrorResponse("No scan state available or no mods found."));
            }

            var eligibleMods = mods.Where(IsModEligibleForUpdate);
            var candidateMods = ModTargetSelector.FilterByIdsOrNames(eligibleMods, req.ModIds, req.ModNames);
            var targetMods = ModTargetSelector.Deduplicate(candidateMods, collapseSharedApiModId: true);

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

            progressTracker.StartNewRun(
                WebScanPhase.Updating,
                dryRun ? "Planning mod updates..." : "Installing mod updates..."
            );
            try
            {
                var results = new List<ModInstallResult>();
                for (var i = 0; i < targetMods.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var mod = targetMods[i];
                    var currentStep = i + 1;
                    var totalSteps = targetMods.Count;
                    var actionVerb = dryRun ? "Planning update for" : "Updating";

                    progressTracker.ReportStep(
                        phase: WebScanPhase.Updating,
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
                            !result.AuthorUnbumpedVersionWarning
                            && mod.Update.IsLocalSptIncompatible
                            && !string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString)
                            && string.Equals(
                                result.NewVersion,
                                mod.Update.CompatibleVersionString,
                                StringComparison.OrdinalIgnoreCase
                            );
                        var updatedMod = result.AuthorUnbumpedVersionWarning
                            ? mod with
                            {
                                Local = mod.Local with { LocalVersion = mod.Local.LocalVersion },
                            }
                            : mod with
                            {
                                Local = mod.Local with { LocalVersion = result.NewVersion },
                                Update = mod.Update with
                                {
                                    LatestVersion = installedCompat ? result.NewVersion : mod.Update.LatestVersion,
                                    CompatibleVersionString = installedCompat
                                        ? null
                                        : mod.Update.CompatibleVersionString,
                                    UpdateStatus = UpdateStatus.UpToDate,
                                    IsLocalSptIncompatible = false,
                                    IncompatibilityReason = null,
                                    UpdateDependencyChanges = null,
                                    UpdateSuppressed = false,
                                    UpdateSuppressedSource = null,
                                },
                            };
                        pendingScanState.UpdateMod(updatedMod);
                    }
                }

                if (!dryRun && results.Any(r => r.Success))
                {
                    if (dependencyService != null)
                    {
                        var sptVer = pendingScanState.SptVersion;
                        if (sptVer == null && sptInstall != null)
                        {
                            sptVer = await sptInstall.GetAndValidateSptVersionAsync(sptPath, cancellationToken);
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

                        if (sptVer != null)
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
                                cancellationToken: cancellationToken
                            );

                            foreach (var analyzed in analyzedMods)
                            {
                                pendingScanState.UpdateMod(analyzed);
                            }
                        }
                    }

                    await WebEndpoints.SavePendingStateToCacheAsync(
                        pendingScanState,
                        cacheService,
                        cmdArgs,
                        sptPath,
                        cancellationToken
                    );
                }

                progressTracker.ReportStep(
                    phase: WebScanPhase.Updating,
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
                progressTracker.CompleteRun();
            }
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
