using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Service for managing ignored mod updates.
/// </summary>
public interface IIgnoreService
{
    /// <summary>
    /// Adds a mod update to the ignore list.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="localVersion">The locally installed mod version.</param>
    /// <param name="latestVersion">The remote version to ignore.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True if added; false if an equivalent ignore entry already exists.</returns>
    Task<bool> AddIgnoreAsync(
        int apiModId,
        string localVersion,
        string latestVersion,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Adds a mod update to the ignore list with optional display name and GUID metadata.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="localVersion">The locally installed mod version.</param>
    /// <param name="latestVersion">The remote version to ignore.</param>
    /// <param name="name">Optional mod display name.</param>
    /// <param name="guid">Optional local mod GUID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True if added; false if an equivalent ignore entry already exists.</returns>
    Task<bool> AddIgnoreAsync(
        int apiModId,
        string localVersion,
        string latestVersion,
        string? name,
        string? guid = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Removes all ignored update entries for the specified Forge API mod ID.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of removed entries.</returns>
    Task<int> RemoveIgnoreAsync(int apiModId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all ignored update entries.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The list of ignored updates.</returns>
    Task<IReadOnlyList<IgnoredUpdate>> GetIgnoresAsync(CancellationToken cancellationToken = default);
}
