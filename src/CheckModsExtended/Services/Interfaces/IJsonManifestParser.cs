using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Parses SPT server mod <c>package.json</c> manifest files.
/// </summary>
public interface IJsonManifestParser
{
    /// <summary>
    /// Parses a server mod <c>package.json</c> file into structured manifest metadata.
    /// </summary>
    /// <param name="packagePath">The absolute path to the <c>package.json</c> file.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The parsed <see cref="ServerModManifestInfo"/>, or <see langword="null"/> if invalid or unreadable.</returns>
    Task<ServerModManifestInfo?> ParseServerModManifestAsync(
        string packagePath,
        CancellationToken cancellationToken = default
    );
}
