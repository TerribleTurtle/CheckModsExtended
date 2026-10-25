using System.Threading;
using System.Threading.Tasks;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Handles application initialization tasks such as validation and cleanup.
/// </summary>
public interface IInitializationService
{
    /// <summary>
    /// Removes the legacy API key file written by previous versions. Best-effort: any failure is logged and ignored.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task RemoveLegacyApiKeyFileAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and returns the SPT installation path from arguments or current directory, reporting status to the UI.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>Validated SPT path or null if validation failed.</returns>
    string? GetValidatedSptPath(string[] args);

    /// <summary>
    /// Resolves and validates the SPT installation path silently without printing CLI banners or headings.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>Validated SPT path or null if validation failed.</returns>
    string? ResolveSptPath(string[] args);
}
