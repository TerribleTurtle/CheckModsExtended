using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Fetches the optional community-maintained remote base ignore list over HTTP.
/// </summary>
public interface IRemoteIgnoreFileClient
{
    /// <summary>Whether a remote URL is configured. When false, no fetch should be attempted or offered.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Fetches and parses the remote list, returning null on any failure.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The parsed list of well-formed <see cref="IgnoredUpdate"/> entries, or <see langword="null"/> on failure or when unconfigured.</returns>
    Task<IReadOnlyList<IgnoredUpdate>?> FetchAsync(CancellationToken cancellationToken = default);
}
