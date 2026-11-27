using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Checks whether a newer version of CheckModsExtended is available on GitHub Releases.
/// </summary>
public interface IUpdateCheckService
{
    /// <summary>
    /// Checks GitHub Releases for a newer version of CheckModsExtended, relative to the running build.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The update status; API errors resolve to <see cref="CheckModsExtendedUpdateStatus.Unavailable"/>.</returns>
    Task<CheckModsExtendedUpdateResult> CheckAsync(CancellationToken cancellationToken = default);
}
