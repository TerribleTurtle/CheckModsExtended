namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Manages clearing in-memory API caches.
/// </summary>
public interface ICacheManager
{
    /// <summary>
    /// Removes all entries from the managed in-memory cache.
    /// </summary>
    void Clear();
}
