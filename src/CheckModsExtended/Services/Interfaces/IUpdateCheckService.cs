using CheckModsExtended.Models;
using SemanticVersioning;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Checks whether a newer version of Check Mods is available on GitHub Releases.
/// </summary>
public interface IUpdateCheckService
{
    /// <summary>
    /// Checks GitHub Releases for a newer version of Check Mods, relative to the running build.
    /// </summary>
    /// <param name="sptVersion">The installed SPT version, used for compatibility filtering by the Forge API.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The update status; API errors resolve to <see cref="CheckModsExtendedUpdateStatus.Unavailable"/>.</returns>
    Task<CheckModsExtendedUpdateResult> CheckAsync(
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    );
}
