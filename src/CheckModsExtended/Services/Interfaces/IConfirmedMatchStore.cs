using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Persistent store for user-confirmed low-confidence mod matches.
/// Maps local mod GUIDs to their confirmed Forge API mod IDs.
/// </summary>
public interface IConfirmedMatchStore
{
    /// <summary>
    /// Loads all confirmed matches from disk.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A dictionary mapping local mod GUIDs to Forge API mod IDs.</returns>
    Task<IReadOnlyDictionary<string, int>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a confirmed match between a local mod GUID and a Forge API mod ID.
    /// </summary>
    /// <param name="localGuid">The local mod GUID.</param>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    Task SaveConfirmationAsync(string localGuid, int apiModId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a previously confirmed match for the specified local mod GUID.
    /// </summary>
    /// <param name="localGuid">The local mod GUID to unlink.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>True if a confirmed match was found and removed; otherwise false.</returns>
    Task<bool> RemoveConfirmationAsync(string localGuid, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears the in-memory confirmed matches cache so the next load reads from disk.
    /// </summary>
    void ClearCache();
}
