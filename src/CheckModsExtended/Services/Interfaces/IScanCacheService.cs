using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Persists and loads cached scan results for SPT installations.
/// </summary>
public interface IScanCacheService
{
    /// <summary>
    /// Saves the scan cache record to disk (both legacy and per-installation cache files).
    /// </summary>
    /// <param name="record">The scan cache record to persist.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous save operation.</returns>
    Task SaveCacheAsync(ScanCacheRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the most recently saved scan cache record.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The cached <see cref="ScanCacheRecord"/>, or <see langword="null"/> if unavailable.</returns>
    Task<ScanCacheRecord?> LoadCacheAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the scan cache record associated with a specific SPT installation path.
    /// </summary>
    /// <param name="sptPath">The SPT installation directory path, or <see langword="null"/> for the default cache.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The cached <see cref="ScanCacheRecord"/> for the path, or <see langword="null"/> if unavailable.</returns>
    Task<ScanCacheRecord?> LoadCacheForPathAsync(string? sptPath, CancellationToken cancellationToken = default)
    {
        return LoadCacheAsync(cancellationToken);
    }

    /// <summary>
    /// Applies a transformation to all persisted scan cache records (both the primary cache and any per-installation caches),
    /// persisting changed records without altering which installation is stored as the primary cache.
    /// </summary>
    /// <param name="transform">A callback returning an updated <see cref="ScanCacheRecord"/>, or <see langword="null"/> if unchanged.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous update operation.</returns>
    async Task UpdateAllCachesAsync(
        System.Func<ScanCacheRecord, ScanCacheRecord?> transform,
        CancellationToken cancellationToken = default
    )
    {
        var primary = await LoadCacheAsync(cancellationToken);
        if (primary is not null)
        {
            var updated = transform(primary);
            if (updated is not null)
            {
                await SaveCacheAsync(updated, cancellationToken);
            }
        }
    }
}
