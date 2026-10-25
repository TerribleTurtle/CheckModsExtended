using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using OneOf;
using SemanticVersioning;

namespace CheckModsExtended.Services.Decorators;

/// <summary>
/// A decorator for IModSearchClient that caches method results.
/// </summary>
public sealed class CachedModSearchClient(
    IModSearchClient inner,
    IMemoryCache cache,
    ILogger<CachedModSearchClient> logger
) : IModSearchClient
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

        if (result.Value is not ApiError)
        {
            cache.Set(key, result, _cacheEntryOptions);
        }

        return result;
    }

    /// <inheritdoc />
    public Task<OneOf<List<ModSearchResult>, ApiError>> SearchModsAsync(
        string modName,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var key = $"ForgeApi_SearchMods_{modName}_{sptVersion}";
        return GetCachedAsync(key, () => inner.SearchModsAsync(modName, sptVersion, cancellationToken));
    }

    /// <inheritdoc />
    public Task<OneOf<List<ModSearchResult>, ApiError>> SearchClientModsAsync(
        string modName,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var key = $"ForgeApi_SearchClientMods_{modName}_{sptVersion}";
        return GetCachedAsync(key, () => inner.SearchClientModsAsync(modName, sptVersion, cancellationToken));
    }

    /// <inheritdoc />
    public Task<OneOf<ModSearchResult, NotFound, InvalidInput, ApiError>> GetModByIdAsync(
        int modId,
        CancellationToken cancellationToken = default
    )
    {
        var key = $"ForgeApi_GetModById_{modId}";
        return GetCachedAsync(key, () => inner.GetModByIdAsync(modId, cancellationToken));
    }

    /// <inheritdoc />
    public Task<OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>> GetModByGuidAsync(
        string modGuid,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedGuid = modGuid?.Trim().ToLowerInvariant() ?? string.Empty;
        var key = $"ForgeApi_GetModByGuid_{normalizedGuid}_{sptVersion}";
        return GetCachedAsync(
            key,
            () => inner.GetModByGuidAsync(modGuid ?? string.Empty, sptVersion, cancellationToken)
        );
    }

    /// <inheritdoc />
    public async Task<
        OneOf<Dictionary<string, OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>>, ApiError>
    > GetModsByGuidsAsync(
        IEnumerable<string> modGuids,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var results = new Dictionary<string, OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>>(
            System.StringComparer.OrdinalIgnoreCase
        );
        var uncached = new List<string>();

        foreach (
            var guid in modGuids
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Select(g => g.Trim())
                .Distinct(System.StringComparer.OrdinalIgnoreCase)
        )
        {
            var key = $"ForgeApi_GetModByGuid_{guid.ToLowerInvariant()}_{sptVersion}";
            if (cache.TryGetValue(key, out OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError> cachedValue))
            {
                results[guid] = cachedValue;
            }
            else
            {
                uncached.Add(guid);
            }
        }

        if (uncached.Count == 0)
        {
            return results;
        }

        var batchResult = await inner.GetModsByGuidsAsync(uncached, sptVersion, cancellationToken);
        if (batchResult.TryPickT1(out var error, out var fetchedDict))
        {
            return error;
        }

        foreach (var (guid, outcome) in fetchedDict)
        {
            results[guid] = outcome;
            if (outcome.Value is not ApiError)
            {
                var key = $"ForgeApi_GetModByGuid_{guid.Trim().ToLowerInvariant()}_{sptVersion}";
                cache.Set(key, outcome, _cacheEntryOptions);
            }
        }

        return results;
    }
}
