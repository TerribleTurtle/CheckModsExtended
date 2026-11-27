using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using OneOf;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Service for reading and updating application settings.
/// </summary>
public interface ISettingsService
{
    /// <summary>
    /// Gets the application settings JSON.
    /// </summary>
    /// <param name="token">Cancellation token.</param>
    /// <returns>A JSON string of the settings, or an empty object if no settings exist.</returns>
    Task<string> GetSettingsAsync(CancellationToken token = default);

    /// <summary>
    /// Gets the persisted <c>appsettings.json</c> contents without falling back to <c>appsettings.example.json</c>.
    /// </summary>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The persisted settings JSON if <c>appsettings.json</c> exists; otherwise, <c>null</c>.</returns>
    Task<string?> GetPersistedSettingsAsync(CancellationToken token = default);

    /// <summary>
    /// Validates and updates the application settings JSON.
    /// </summary>
    /// <param name="jsonPayload">The new settings JSON string.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>A status message on success, or an <see cref="ApiError"/> if validation fails.</returns>
    Task<OneOf<string, ApiError>> UpdateSettingsAsync(string jsonPayload, CancellationToken token = default);

    /// <summary>
    /// Helper to programmatically update the ignored updates options.
    /// </summary>
    /// <param name="updateAction">Action to modify the options object.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>A status message on success, or an <see cref="ApiError"/> if validation fails.</returns>
    Task<OneOf<string, ApiError>> UpdateIgnoredUpdateOptionsAsync(
        System.Action<CheckModsExtended.Configuration.IgnoredUpdateOptions> updateAction,
        CancellationToken token = default
    );
}
