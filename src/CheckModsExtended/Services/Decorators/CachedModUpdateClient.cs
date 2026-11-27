using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using OneOf;
using SemanticVersioning;

namespace CheckModsExtended.Services.Decorators;

/// <summary>
/// A decorator for IModUpdateClient that caches method results.
/// </summary>
public sealed class CachedModUpdateClient(
    IModUpdateClient inner,
    IMemoryCache cache,
    ILogger<CachedModUpdateClient> logger
) : IModUpdateClient
{
    private static readonly MemoryCacheEntryOptions _cacheEntryOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10),
    };

    private async Task<T> GetCachedAsync<T>(string key, Func<Task<T>> factory)
        where T : IOneOf
    {
        if (cache.TryGetValue(key, out T? cachedValue) && cachedValue is not null)
        {
            logger.LogDebug("Cache hit for {Key}", key);
            return cachedValue;
        }

        var result = await factory();

        if (result.Value is not ApiError and not InvalidSptVersion)
        {
            cache.Set(key, result, _cacheEntryOptions);
        }

        return result;
    }

    /// <inheritdoc />
    public Task<OneOf<ModUpdatesData, NotFound, ApiError>> GetModUpdatesAsync(
        IEnumerable<(int ModId, string CurrentVersion)> modUpdates,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var updatesList = modUpdates.ToList();
        var updatesKey = string.Join(",", updatesList.Select(m => $"{m.ModId}_{m.CurrentVersion}").OrderBy(x => x));
        var key = $"ForgeApi_GetModUpdates_{updatesKey}_{sptVersion}";

        return GetCachedAsync(key, () => inner.GetModUpdatesAsync(updatesList, sptVersion, cancellationToken));
    }

    /// <inheritdoc />
    public Task<
        OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>
    > GetModDependenciesAsync(
        IEnumerable<(string Identifier, string Version)> modVersions,
        SemanticVersioning.Version? sptVersion = null,
        CancellationToken cancellationToken = default
    )
    {
        var versionsList = modVersions.ToList();
        if (versionsList.Count == 0 || sptVersion is null)
        {
            return inner.GetModDependenciesAsync(versionsList, sptVersion, cancellationToken);
        }

        var versionsKey = string.Join(",", versionsList.Select(m => $"{m.Identifier}_{m.Version}").OrderBy(x => x));
        var key = $"ForgeApi_GetModDependencies_{versionsKey}_{sptVersion}";

        return GetCachedAsync(key, () => inner.GetModDependenciesAsync(versionsList, sptVersion, cancellationToken));
    }
}
