using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using SemanticVersioning;

namespace CheckModsExtended.Services;

/// <summary>
/// Service responsible for enriching matched mods with additional API data such as version information.
/// </summary>
public sealed class ModEnrichmentService(
    IModUpdateClient forgeApiService,
    IGitHubReleaseClient gitHubReleaseClient,
    ILogger<ModEnrichmentService> logger,
    IModLinkResolverService linkResolver
) : IModEnrichmentService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<Mod>> EnrichAllWithVersionDataAsync(
        IEnumerable<Mod> mods,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        logger.LogDebug("Enriching mods with version data");

        var modList = mods.ToList();
        var matchedMods = modList
            .Select((mod, index) => (Mod: mod, Index: index))
            .Where(x => x.Mod.IsMatched && x.Mod.Api.ApiModId.HasValue)
            .ToList();

        // Group by API mod ID to deduplicate.
        var uniqueModsById = matchedMods
            .GroupBy(x => x.Mod.Api.ApiModId!.Value)
            .ToDictionary(
                g => g.Key,
                g =>
                    g.OrderByDescending(x =>
                            CheckModsExtended
                                .Utils.SemVer.TryParse(
                                    CheckModsExtended.Utils.SemVer.NormalizeForApiQuery(x.Mod.Local.LocalVersion),
                                    "ModEnrichment"
                                )
                                .Match(v => v, _ => new SemanticVersioning.Version(0, 0, 0))
                        )
                        .ToList()
            );

        if (uniqueModsById.Count == 0)
        {
            logger.LogDebug("No matched mods to enrich");
            return modList;
        }

        logger.LogDebug("Enriching {ModCount} unique mods", uniqueModsById.Count);

        var modUpdates = uniqueModsById
            .Select(kvp =>
                (
                    ModId: kvp.Key,
                    CurrentVersion: CheckModsExtended.Utils.SemVer.NormalizeForApiQuery(
                        kvp.Value[0].Mod.Local.LocalVersion
                    )
                )
            )
            .ToList();

        var updatesResult = await forgeApiService.GetModUpdatesAsync(modUpdates, sptVersion, cancellationToken);

        if (!updatesResult.TryPickT0(out var updatesData, out _))
        {
            return modList;
        }

        /// <summary>
        /// Processes updates for a generic collection of items in batches to avoid rate limits.
        /// </summary>
        void ProcessUpdates<T>(IEnumerable<T>? updates, Func<T, int> getModId, Func<Mod, T, Mod> updateAction)
        {
            if (updates is null)
            {
                return;
            }

            foreach (var update in updates)
            {
                var modId = getModId(update);
                if (!uniqueModsById.TryGetValue(modId, out var group))
                {
                    continue;
                }

                foreach (var (_, index) in group)
                {
                    modList[index] = updateAction(modList[index], update);
                }
            }
        }

        ProcessUpdates(updatesData.SafeToUpdate, u => u.ModId, (m, u) => m.WithSafeToUpdate(u));
        ProcessUpdates(updatesData.Blocked, b => b.ModId, (m, b) => m.WithBlocked(b));
        ProcessUpdates(
            updatesData.UpToDate,
            u => u.ModId,
            (m, u) => m.WithUpToDate(u, linkResolver.ResolveUpToDateLink(m, u))
        );
        ProcessUpdates(
            updatesData.Incompatible,
            i => i.ModId,
            (m, i) => m.WithIncompatible(i, linkResolver.ResolveIncompatibleLink(m, i))
        );

        // Fallback evaluation for matched mods omitted from all updates lists
        for (var i = 0; i < modList.Count; i++)
        {
            var mod = modList[i];
            if (
                !mod.IsMatched
                || mod.Update.UpdateStatus != UpdateStatus.Unknown
                || mod.Api.ApiVersions is not { Count: > 0 }
            )
            {
                continue;
            }

            var compatibleApiVersions = mod
                .Api.ApiVersions.Where(v => SemVer.SatisfiesRange(v.SptVersionConstraint, sptVersion))
                .OrderByDescending(v => v.Version.ParseOrDefault())
                .ToList();

            var installedApiVersion = mod.Api.ApiVersions.FirstOrDefault(v =>
                SemVer.AreVersionsEquivalent(v.Version, mod.Local.LocalVersion)
            );

            if (compatibleApiVersions.Count == 0)
            {
                var constraint =
                    installedApiVersion?.SptVersionConstraint ?? mod.Api.ApiVersions[0].SptVersionConstraint;
                var reason = !string.IsNullOrWhiteSpace(constraint)
                    ? $"Version {mod.Local.LocalVersion} requires SPT {constraint}"
                    : $"No version compatible with SPT {sptVersion}";

                modList[i] = mod.WithLocalSptIncompatible(reason);
            }
            else
            {
                var latestCompatible = compatibleApiVersions[0];
                var latestCompatibleVersion = latestCompatible.Version;
                var latestCompatibleLink = latestCompatible.Link;

                var isInstalledCompatible = true;
                string? incompatibleReason = null;

                if (installedApiVersion != null)
                {
                    if (
                        !string.IsNullOrWhiteSpace(installedApiVersion.SptVersionConstraint)
                        && !SemVer.SatisfiesRange(installedApiVersion.SptVersionConstraint, sptVersion)
                    )
                    {
                        isInstalledCompatible = false;
                        incompatibleReason =
                            $"Version {mod.Local.LocalVersion} requires SPT {installedApiVersion.SptVersionConstraint}";
                    }
                }
                else if (!string.IsNullOrWhiteSpace(mod.Local.LocalSptVersion))
                {
                    if (
                        SemanticVersioning.Range.TryParse(mod.Local.LocalSptVersion, out var localRange)
                        && !SemVer.SatisfiesRange(localRange, sptVersion)
                    )
                    {
                        isInstalledCompatible = false;
                        incompatibleReason =
                            $"Version {mod.Local.LocalVersion} requires SPT {mod.Local.LocalSptVersion}";
                    }
                }

                if (!isInstalledCompatible)
                {
                    modList[i] = mod.WithLocalSptIncompatible(
                        incompatibleReason!,
                        latestCompatibleVersion,
                        latestCompatibleLink
                    );
                }
                else if (SemVer.AreVersionsEquivalent(mod.Local.LocalVersion, latestCompatibleVersion))
                {
                    modList[i] = mod with
                    {
                        Update = mod.Update with
                        {
                            UpdateStatus = UpdateStatus.UpToDate,
                            LatestVersion = latestCompatibleVersion,
                            DownloadLink = latestCompatibleLink ?? mod.Update.DownloadLink,
                        },
                    };
                }
                else if (SemVer.CompareVersions(mod.Local.LocalVersion, latestCompatibleVersion) > 0)
                {
                    modList[i] = mod with
                    {
                        Update = mod.Update with
                        {
                            UpdateStatus = UpdateStatus.NewerInstalled,
                            LatestVersion = latestCompatibleVersion,
                            DownloadLink = latestCompatibleLink ?? mod.Update.DownloadLink,
                        },
                    };
                }
                else
                {
                    modList[i] = mod with
                    {
                        Update = mod.Update with
                        {
                            UpdateStatus = UpdateStatus.UpdateAvailable,
                            LatestVersion = latestCompatibleVersion,
                            DownloadLink = latestCompatibleLink ?? mod.Update.DownloadLink,
                        },
                    };
                }
            }
        }

        // GitHub API Fallback for missing download links
        for (var i = 0; i < modList.Count; i++)
        {
            var mod = modList[i];
            var sourceUrl = !string.IsNullOrWhiteSpace(mod.Api.ApiSourceCodeUrl)
                ? mod.Api.ApiSourceCodeUrl
                : mod.Local.Url;

            var targetVersion = mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion;
            var shouldFetchGitHubAsset =
                mod.Update.UpdateStatus == UpdateStatus.UpdateAvailable
                || mod.Update.UpdateStatus == UpdateStatus.UpToDate
                || (
                    mod.Update.UpdateStatus == UpdateStatus.Incompatible
                    && !string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString)
                );

            if (
                string.IsNullOrWhiteSpace(mod.Update.DownloadLink)
                && !string.IsNullOrWhiteSpace(sourceUrl)
                && shouldFetchGitHubAsset
                && !string.IsNullOrWhiteSpace(targetVersion)
            )
            {
                var assetUrl = await gitHubReleaseClient.TryGetLatestReleaseAssetUrlAsync(
                    sourceUrl,
                    targetVersion,
                    cancellationToken
                );
                if (!string.IsNullOrWhiteSpace(assetUrl))
                {
                    modList[i] = mod with { Update = mod.Update with { DownloadLink = assetUrl } };
                }
            }
        }

        // Fix duplicate mod statuses: if a mod is an older duplicate, it cannot be UpToDate.
        foreach (var group in uniqueModsById.Values.Where(g => g.Count > 1))
        {
            foreach (var (_, index) in group)
            {
                modList[index] = modList[index] with { IsDuplicate = true };
            }

            var highestMod = modList[group[0].Index];
            var latestVer = highestMod.Update.LatestVersion ?? highestMod.Local.LocalVersion;

            for (var i = 1; i < group.Count; i++)
            {
                var olderMod = modList[group[i].Index];

                var inheritedStatus = highestMod.Update.UpdateStatus;

                // If it's a duplicate, we only mark it as UpdateAvailable if its version is strictly older than the highest installed version.
                // Otherwise, if they are identical versions, it should just remain whatever the highest mod's status is (e.g. UpToDate).
                var isStrictlyOlder = !CheckModsExtended.Utils.SemVer.AreVersionsEquivalent(
                    olderMod.Local.LocalVersion,
                    highestMod.Local.LocalVersion
                );

                if (
                    isStrictlyOlder
                    && (inheritedStatus == UpdateStatus.UpToDate || inheritedStatus == UpdateStatus.Unknown)
                )
                {
                    inheritedStatus = UpdateStatus.UpdateAvailable;
                }

                modList[group[i].Index] = olderMod with
                {
                    Update = olderMod.Update with
                    {
                        UpdateStatus = inheritedStatus,
                        LatestVersion = latestVer,
                        BlockReason = highestMod.Update.BlockReason,
                        BlockingMods = highestMod.Update.BlockingMods,
                        IncompatibilityReason = highestMod.Update.IncompatibilityReason,
                    },
                };
            }
        }

        return modList;
    }
}
