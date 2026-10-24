using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace CheckModsExtended.Services;

public sealed class CacheManager(IMemoryCache memoryCache) : ICacheManager
{
    public void Clear()
    {
        if (memoryCache is MemoryCache concreteCache)
        {
            concreteCache.Clear();
        }
    }
}
