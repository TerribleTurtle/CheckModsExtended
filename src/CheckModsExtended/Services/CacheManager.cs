using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace CheckModsExtended.Services;

/// <summary>
/// Default <see cref="ICacheManager"/> implementation backed by <see cref="IMemoryCache"/>.
/// </summary>
public sealed class CacheManager(IMemoryCache memoryCache) : ICacheManager
{
    /// <inheritdoc />
    public void Clear()
    {
        if (memoryCache is MemoryCache concreteCache)
        {
            concreteCache.Clear();
        }
    }
}
