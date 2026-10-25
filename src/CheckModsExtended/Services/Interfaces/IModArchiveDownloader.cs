using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using OneOf;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Downloads mod archives and verifies their format integrity before extraction.
/// </summary>
public interface IModArchiveDownloader
{
    /// <summary>
    /// Downloads an archive from the specified URL, verifying magic bytes to ensure it is a valid archive container.
    /// </summary>
    /// <param name="downloadUrl">The remote URL of the mod archive.</param>
    /// <param name="destinationDirectory">The local directory where the downloaded file will be placed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A <see cref="OneOf{T0, T1, T2, T3}"/> containing:
    /// <list type="bullet">
    ///   <item><see cref="DownloadedArchive"/> on successful download and format validation.</item>
    ///   <item><see cref="UnsupportedDownloadHost"/> if the URL returns HTML or points to an unsupported hosting page.</item>
    ///   <item><see cref="CorruptArchive"/> if the file is empty or lacks recognized archive magic bytes.</item>
    ///   <item><see cref="ApiError"/> if an HTTP or network error occurs.</item>
    /// </list>
    /// </returns>
    Task<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>> DownloadArchiveAsync(
        string downloadUrl,
        string destinationDirectory,
        CancellationToken cancellationToken = default
    );
}
