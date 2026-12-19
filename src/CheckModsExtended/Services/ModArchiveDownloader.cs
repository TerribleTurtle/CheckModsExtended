using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using OneOf;

namespace CheckModsExtended.Services;

/// <summary>
/// Downloads mod archives and verifies their format integrity before staging for installation.
/// </summary>
public sealed class ModArchiveDownloader(
    HttpClient httpClient,
    IFileSystem fileSystem,
    ILogger<ModArchiveDownloader> logger
) : IModArchiveDownloader
{
    private const int HeaderBufferSize = 256;

    /// <summary>
    /// Default maximum allowed archive download size in bytes (1 GiB).
    /// </summary>
    public const long DefaultMaxDownloadBytes = 1024L * 1024 * 1024;

    internal long MaxDownloadBytes { get; init; } = DefaultMaxDownloadBytes;

    /// <inheritdoc />
    public async Task<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>> DownloadArchiveAsync(
        string downloadUrl,
        string destinationDirectory,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!SecurityHelper.TryGetSafeHttpUri(downloadUrl, out var requestUri))
        {
            logger.LogWarning("Blocked archive download from unsafe URL {DownloadUrl}", downloadUrl);
            return new UnsupportedDownloadHost(
                downloadUrl,
                "Download URL must use HTTPS (HTTP is only permitted for loopback addresses)."
            );
        }

        fileSystem.CreateDirectory(destinationDirectory);

        string? tempFilePath = null;
        HttpResponseMessage? response = null;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (
                response.RequestMessage?.RequestUri is { } finalUri
                && !SecurityHelper.TryGetSafeHttpUri(finalUri.AbsoluteUri, out _)
            )
            {
                logger.LogWarning("Blocked redirected archive download to unsafe URL {FinalUrl}", finalUri);
                return new UnsupportedDownloadHost(
                    finalUri.AbsoluteUri,
                    "Redirected download URL must use HTTPS (HTTP is only permitted for loopback addresses)."
                );
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Download request for {DownloadUrl} failed with status {StatusCode}",
                    downloadUrl,
                    response.StatusCode
                );
                return new ApiError(
                    $"HTTP error {(int)response.StatusCode}: {response.ReasonPhrase}",
                    (int)response.StatusCode
                );
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null && mediaType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning(
                    "Download URL {DownloadUrl} returned HTML content type {MediaType}",
                    downloadUrl,
                    mediaType
                );
                return new UnsupportedDownloadHost(
                    downloadUrl,
                    "The download URL returned an HTML landing page instead of a binary archive."
                );
            }

            if (response.Content.Headers.ContentLength is long declaredLength && declaredLength > MaxDownloadBytes)
            {
                logger.LogWarning(
                    "Download URL {DownloadUrl} declared Content-Length {ContentLength} exceeding limit {MaxDownloadBytes}",
                    downloadUrl,
                    declaredLength,
                    MaxDownloadBytes
                );
                return new CorruptArchive(
                    downloadUrl,
                    $"The archive size ({declaredLength} bytes) exceeds the maximum allowed limit ({MaxDownloadBytes} bytes)."
                );
            }

            tempFilePath = Path.Combine(destinationDirectory, $"{Guid.NewGuid():N}.download.tmp");
            var exceededCap = false;

            await using (var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (
                var fileStream = fileSystem.Open(tempFilePath, FileMode.Create, FileAccess.Write, FileShare.None)
            )
            {
                var copyBuffer = new byte[81920];
                long totalCopied = 0;
                while (true)
                {
                    var read = await contentStream.ReadAsync(copyBuffer, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    totalCopied += read;
                    if (totalCopied > MaxDownloadBytes)
                    {
                        exceededCap = true;
                        break;
                    }

                    await fileStream.WriteAsync(copyBuffer.AsMemory(0, read), cancellationToken);
                }
            }

            if (exceededCap)
            {
                DeleteTempFile(tempFilePath);
                logger.LogWarning(
                    "Downloaded stream from {DownloadUrl} exceeded maximum allowed limit {MaxDownloadBytes}",
                    downloadUrl,
                    MaxDownloadBytes
                );
                return new CorruptArchive(
                    tempFilePath,
                    $"The downloaded archive exceeds the maximum allowed size limit ({MaxDownloadBytes} bytes)."
                );
            }

            var (format, isHtml, bytesRead) = InspectFileHeader(tempFilePath);

            if (bytesRead == 0)
            {
                DeleteTempFile(tempFilePath);
                logger.LogWarning("Downloaded archive from {DownloadUrl} was empty", downloadUrl);
                return new CorruptArchive(tempFilePath, "The downloaded archive file is empty (0 bytes).");
            }

            if (isHtml)
            {
                DeleteTempFile(tempFilePath);
                logger.LogWarning(
                    "Downloaded archive from {DownloadUrl} contained HTML landing page markup",
                    downloadUrl
                );
                return new UnsupportedDownloadHost(
                    downloadUrl,
                    "The downloaded content begins with HTML markup instead of an archive container."
                );
            }

            if (format == ArchiveFormat.Unknown)
            {
                DeleteTempFile(tempFilePath);
                logger.LogWarning(
                    "Downloaded archive from {DownloadUrl} lacked recognized archive magic bytes",
                    downloadUrl
                );
                return new CorruptArchive(
                    tempFilePath,
                    "The downloaded file does not match any recognized archive format (ZIP, 7z, RAR)."
                );
            }

            var extension = format switch
            {
                ArchiveFormat.Zip => ".zip",
                ArchiveFormat.SevenZip => ".7z",
                ArchiveFormat.Rar => ".rar",
                _ => ".bin",
            };

            var finalFilePath = Path.Combine(destinationDirectory, $"{Guid.NewGuid():N}{extension}");
            fileSystem.MoveFile(tempFilePath, finalFilePath, overwrite: true);
            var size = fileSystem.GetFileLength(finalFilePath);

            logger.LogInformation(
                "Successfully downloaded {Format} archive ({SizeBytes} bytes) from {DownloadUrl}",
                format,
                size,
                downloadUrl
            );

            return new DownloadedArchive(finalFilePath, format, size);
        }
        catch (OperationCanceledException ex)
        {
            DeleteTempFile(tempFilePath);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogWarning(ex, "Download timed out for '{DownloadUrl}'", downloadUrl);
            return new ApiError($"Download timed out for '{downloadUrl}'.", null, ex);
        }
        catch (HttpRequestException ex)
        {
            DeleteTempFile(tempFilePath);
            logger.LogError(ex, "HTTP request exception downloading archive from {DownloadUrl}", downloadUrl);
            return new ApiError(ex.Message, (int?)ex.StatusCode, ex);
        }
        catch (Exception ex)
        {
            DeleteTempFile(tempFilePath);
            logger.LogError(ex, "Unexpected error downloading archive from {DownloadUrl}", downloadUrl);
            return new ApiError(ex.Message, (int?)response?.StatusCode, ex);
        }
        finally
        {
            response?.Dispose();
        }
    }

    private (ArchiveFormat Format, bool IsHtml, int BytesRead) InspectFileHeader(string filePath)
    {
        var buffer = new byte[HeaderBufferSize];
        int bytesRead;

        using (var stream = fileSystem.OpenRead(filePath))
        {
            bytesRead = stream.Read(buffer, 0, buffer.Length);
        }

        if (bytesRead == 0)
        {
            return (ArchiveFormat.Unknown, false, 0);
        }

        if (IsHtml(buffer, bytesRead))
        {
            return (ArchiveFormat.Unknown, true, bytesRead);
        }

        var format = DetectArchiveFormat(buffer, bytesRead);
        return (format, false, bytesRead);
    }

    private static bool IsHtml(byte[] buffer, int count)
    {
        var text = Encoding.UTF8.GetString(buffer, 0, count).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return text.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    private static ArchiveFormat DetectArchiveFormat(byte[] buffer, int count)
    {
        if (count >= 4)
        {
            if (
                buffer[0] == 0x50
                && buffer[1] == 0x4B
                && ((buffer[2] == 0x03 && buffer[3] == 0x04) || (buffer[2] == 0x05 && buffer[3] == 0x06))
            )
            {
                return ArchiveFormat.Zip;
            }
        }

        if (count >= 6)
        {
            if (
                buffer[0] == 0x37
                && buffer[1] == 0x7A
                && buffer[2] == 0xBC
                && buffer[3] == 0xAF
                && buffer[4] == 0x27
                && buffer[5] == 0x1C
            )
            {
                return ArchiveFormat.SevenZip;
            }

            if (
                buffer[0] == 0x52
                && buffer[1] == 0x61
                && buffer[2] == 0x72
                && buffer[3] == 0x21
                && buffer[4] == 0x1A
                && buffer[5] == 0x07
            )
            {
                return ArchiveFormat.Rar;
            }
        }

        return ArchiveFormat.Unknown;
    }

    private void DeleteTempFile(string? path)
    {
        if (!string.IsNullOrEmpty(path) && fileSystem.FileExists(path))
        {
            try
            {
                fileSystem.DeleteFile(path);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to clean up temporary download file {TempFilePath}", path);
            }
        }
    }
}
