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
}
