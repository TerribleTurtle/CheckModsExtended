using System.Collections.Concurrent;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Service responsible for analyzing mod dependencies and building a dependency tree.
/// </summary>
public sealed class ModDependencyService(IModUpdateClient forgeApiService, ILogger<ModDependencyService> logger)
    : IModDependencyService
{
    /// <inheritdoc />
    public async Task<(IReadOnlyList<Mod> UpdatedMods, DependencyAnalysisResult Result)> AnalyzeDependenciesAsync(
        IEnumerable<Mod> mods,
        ISet<string> installedModGuids,
        IProgress<int>? progress = null,
        SemanticVersioning.Version? sptVersion = null,
        CancellationToken cancellationToken = default
    )
    {
        logger.LogDebug("Analyzing mod dependencies");

        var modList = mods.ToList();
        var result = new DependencyAnalysisResult();

        // Only analyze mods that are matched with the API
        var matchedMods = modList.Where(m => m.IsMatched && m.Api.ApiModId.HasValue).ToList();
        if (matchedMods.Count == 0)
        {
            logger.LogDebug("No matched mods to analyze for dependencies");
            // No matched mods, return all as roots with no children
            result.RootMods.AddRange(modList.Select(m => new DependencyNode { Mod = m }));
            return (modList, result);
        }
        logger.LogDebug("Analyzing dependencies for {ModCount} matched mods", matchedMods.Count);

        // Build lookup maps for finding installed mods (include both primary and alternate GUIDs)
        var modByGuid = new Dictionary<string, Mod>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in modList)
        {
            if (!string.IsNullOrWhiteSpace(mod.Local.Guid))
            {
                modByGuid.TryAdd(mod.Local.Guid, mod);
            }
        }
        foreach (var mod in modList)
        {
            foreach (var altGuid in mod.Local.AlternateGuids)
            {
                if (!string.IsNullOrWhiteSpace(altGuid))
                {
                    modByGuid.TryAdd(altGuid, mod);
                }
            }
        }

        var modById = matchedMods
            .Where(m => m.Api.ApiModId.HasValue)
            .GroupBy(m => m.Api.ApiModId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        // Track all missing dependencies and conflicts across all mods
        var missingDeps = new Dictionary<string, MissingDependency>(StringComparer.OrdinalIgnoreCase);
        List<DependencyConflict> conflicts = [];

        // Fetch dependencies for all matched mods in a batch request
        var modDependencyCache = new ConcurrentDictionary<int, List<ModDependency>>();

        // Get unique mods to fetch (by mod ID)
        var uniqueModsToFetch = matchedMods
            .Where(m => m.Api.ApiModId.HasValue)
            .GroupBy(m => m.Api.ApiModId!.Value)
            .Select(g => g.First())
            .ToList();

        // Mods eligible for an update get a second dependency fetch at the proposed version. Dedupe by API mod ID
        // (paired server/client components share an ID).
        var updatableGroups = modList
            .Where(m =>
                m.IsMatched
                && m.Api.ApiModId.HasValue
                && m.HasUpdateCandidate()
                && !string.IsNullOrWhiteSpace(m.Update.CompatibleVersionString ?? m.Update.LatestVersion)
            )
            .GroupBy(m => m.Api.ApiModId!.Value)
            .ToList();

        var fetchedCount = 0;

        if (uniqueModsToFetch.Count > 0)
        {
            var installedQueries = uniqueModsToFetch
                .Select(mod =>
                {
                    var modId = mod.Api.ApiModId!.Value;
                    var version = SemVer.NormalizeForApiQuery(mod.Local.LocalVersion);
                    return (
                        ModId: modId,
                        Key: $"{modId}:{version}",
                        Pair: (Identifier: modId.ToString(), Version: version)
                    );
                })
                .ToList();

            var depsResult = await forgeApiService.GetModDependenciesAsync(
                installedQueries.Select(q => q.Pair),
                sptVersion,
                cancellationToken
            );

            if (depsResult.Value is ApiError)
            {
                result.HadApiError = true;
            }

            var depsByModVersion = depsResult.Match(
                dependencies => dependencies,
                _ => new Dictionary<string, List<ModDependency>>(StringComparer.OrdinalIgnoreCase),
                _ => new Dictionary<string, List<ModDependency>>(StringComparer.OrdinalIgnoreCase),
                _ => new Dictionary<string, List<ModDependency>>(StringComparer.OrdinalIgnoreCase)
            );

            foreach (var query in installedQueries)
            {
                if (
                    !depsByModVersion.TryGetValue(query.Key, out var deps)
                    && !depsByModVersion.TryGetValue(query.ModId.ToString(), out deps)
                    && !depsByModVersion.TryGetValue(string.Empty, out deps)
                )
                {
                    deps = [];
                }

                modDependencyCache[query.ModId] = deps;
                var current = Interlocked.Increment(ref fetchedCount);
                progress?.Report(current);
            }
        }

        // Store updates to apply sequentially
        var updateDeltas = new ConcurrentBag<(List<Mod> GroupMods, UpdateDependencyDelta Delta)>();

        // Second pass: fetch dependencies at the proposed versions in a batch request and diff them against the
        // installed version's dependencies (already cached above).
        if (updatableGroups.Count > 0)
        {
            var targetQueries = updatableGroups
                .Select(group =>
                {
                    var modId = group.Key;
                    var first = group.First();
                    var targetVersion = SemVer.NormalizeForApiQuery(
                        first.Update.CompatibleVersionString ?? first.Update.LatestVersion!
                    );
                    return (
                        Group: group,
                        ModId: modId,
                        Key: $"{modId}:{targetVersion}",
                        Pair: (Identifier: modId.ToString(), Version: targetVersion)
                    );
                })
                .ToList();

            var targetResult = await forgeApiService.GetModDependenciesAsync(
                targetQueries.Select(q => q.Pair),
                sptVersion,
                cancellationToken
            );

            if (targetResult.Value is ApiError)
            {
                result.HadApiError = true;
            }

            var targetDepsByModVersion = targetResult.Match(
                dependencies => (Dictionary<string, List<ModDependency>>?)dependencies,
                _ => null,
                _ => null,
                _ => null
            );

            foreach (var query in targetQueries)
            {
                var current = Interlocked.Increment(ref fetchedCount);
                progress?.Report(current);

                if (targetDepsByModVersion is null)
                {
                    continue;
                }

                if (
                    !targetDepsByModVersion.TryGetValue(query.Key, out var targetDeps)
                    && !targetDepsByModVersion.TryGetValue(query.ModId.ToString(), out targetDeps)
                    && !targetDepsByModVersion.TryGetValue(string.Empty, out targetDeps)
                )
                {
                    targetDeps = [];
                }

                var installedDeps = modDependencyCache.GetValueOrDefault(query.ModId, []);
                var delta = DependencyGraphBuilder.BuildUpdateDependencyDelta(
                    installedDeps,
                    targetDeps,
                    modByGuid,
                    modById,
                    installedModGuids
                );
                if (delta.HasChanges)
                {
                    updateDeltas.Add((query.Group.ToList(), delta));
                }
            }
        }

        // Apply deltas
        var guidToIndices = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < modList.Count; i++)
        {
            var guid = modList[i].Local.Guid;
            if (!string.IsNullOrEmpty(guid))
            {
                if (!guidToIndices.TryGetValue(guid, out var indices))
                {
                    indices = [];
                    guidToIndices[guid] = indices;
                }

                indices.Add(i);
            }
        }

        foreach (var (groupMods, delta) in updateDeltas)
        {
            var updatedIndices = new HashSet<int>();
            foreach (var mod in groupMods)
            {
                if (!string.IsNullOrEmpty(mod.Local.Guid) && guidToIndices.TryGetValue(mod.Local.Guid, out var indices))
                {
                    foreach (var idx in indices)
                    {
                        if (updatedIndices.Add(idx))
                        {
                            modList[idx] = modList[idx].WithUpdateDependencyChanges(delta);
                        }
                    }
                }
                else
                {
                    for (var i = 0; i < modList.Count; i++)
                    {
                        if (modList[i].Equals(mod))
                        {
                            if (updatedIndices.Add(i))
                            {
                                modList[i] = modList[i].WithUpdateDependencyChanges(delta);
                            }
                        }
                    }
                }
            }
        }

        // Build the tree for each mod
        foreach (var mod in modList)
        {
            // Get dependencies for this mod (if it's matched)
            List<ModDependency> modDeps = [];
            if (mod.Api.ApiModId.HasValue && modDependencyCache.TryGetValue(mod.Api.ApiModId.Value, out var cachedDeps))
            {
                modDeps = cachedDeps;
            }

            // Build the dependency subtree for this mod
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mod.Local.Guid };
            var children = modDeps
                .Select(dep =>
                    DependencyGraphBuilder.BuildDependencySubtree(
                        dep,
                        modByGuid,
                        modById,
                        installedModGuids,
                        missingDeps,
                        conflicts,
                        visited
                    )
                )
                .Where(node => node is not null)
                .Cast<DependencyNode>()
                .ToList();

            result.RootMods.Add(
                new DependencyNode
                {
                    Mod = mod,
                    DependencyInfo = null,
                    IsInstalled = true,
                    Children = children,
                }
            );
        }

        result.Conflicts.AddRange(conflicts);
        result.MissingDependencies.AddRange(missingDeps.Values);

        logger.LogDebug(
            "Dependency analysis complete. Conflicts: {ConflictCount}, Missing: {MissingCount}",
            conflicts.Count,
            missingDeps.Count
        );

        return (modList, result);
    }
}
