using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services.Decorators;

/// <summary>
/// A decorator for IModDependencyService that caches dependency analysis results.
/// </summary>
public sealed class CachedModDependencyService(
    IModDependencyService inner,
    IMemoryCache cache,
    ILogger<CachedModDependencyService> logger
) : IModDependencyService
{
    private static readonly MemoryCacheEntryOptions _cacheEntryOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10),
    };

    /// <inheritdoc />
    public async Task<(IReadOnlyList<Mod> UpdatedMods, DependencyAnalysisResult Result)> AnalyzeDependenciesAsync(
        IEnumerable<Mod> mods,
        ISet<string> installedModGuids,
        IProgress<int>? progress = null,
        SemanticVersioning.Version? sptVersion = null,
        CancellationToken cancellationToken = default
    )
    {
        // Sort items for deterministic cache key (include match/update/suppression state so confirmations invalidate)
        var modKey = string.Join(
            ",",
            mods.Select(m =>
                    $"{m.Local.Guid}_{m.Local.LocalVersion}_{m.Api.ApiModId}_{m.Status}_{m.Update.UpdateStatus}_{m.Update.CompatibleVersionString ?? m.Update.LatestVersion}_{m.Update.UpdateSuppressed}"
                )
                .OrderBy(x => x)
        );
        var installedKey = string.Join(",", installedModGuids.OrderBy(x => x));
        var key = $"ModDeps_{modKey}_{installedKey}_{sptVersion}";

        if (
            cache.TryGetValue(key, out (IReadOnlyList<Mod> UpdatedMods, DependencyAnalysisResult Result)? cachedValue)
            && cachedValue is not null
        )
        {
            logger.LogDebug("Cache hit for dependency analysis");
            progress?.Report(1);
            return cachedValue.Value;
        }

        logger.LogDebug("Cache miss for dependency analysis");
        var result = await inner.AnalyzeDependenciesAsync(
            mods,
            installedModGuids,
            progress,
            sptVersion,
            cancellationToken
        );

        if (!result.Result.HadApiError)
        {
            cache.Set(key, result, _cacheEntryOptions);
        }

        return result;
    }
}
