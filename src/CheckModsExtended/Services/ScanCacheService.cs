using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// File-backed <see cref="IScanCacheService"/> storing scan snapshots in <c>scan_cache.json</c> and per-installation cache files.
/// </summary>
public sealed class ScanCacheService : IScanCacheService, IDisposable
{
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<ScanCacheService> _logger;
    private readonly string _appDataDirectory;
    private readonly string _resolvedFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="ScanCacheService"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system abstraction used for reading and writing cache files.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="appPaths">The application data directory options.</param>
    public ScanCacheService(IFileSystem fileSystem, ILogger<ScanCacheService> logger, IOptions<AppPaths> appPaths)
    {
        _fileSystem = fileSystem;
        _logger = logger;
        _appDataDirectory = appPaths.Value.AppDataDirectory;
        _resolvedFilePath = Path.Combine(_appDataDirectory, "scan_cache.json");
    }

    /// <inheritdoc />
    public async Task SaveCacheAsync(ScanCacheRecord record, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(_resolvedFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                _fileSystem.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(
                record,
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ScanCacheRecord
            );

            await WriteFileAtomicallyAsync(_resolvedFilePath, json, cancellationToken);

            if (!string.IsNullOrWhiteSpace(record.SptPath))
            {
                var perPathFile = GetPerPathCacheFilePath(record.SptPath);
                var perPathDir = Path.GetDirectoryName(perPathFile);
                if (!string.IsNullOrEmpty(perPathDir))
                {
                    _fileSystem.CreateDirectory(perPathDir);
                }

                await WriteFileAtomicallyAsync(perPathFile, json, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not write scan cache file at {Path}", _resolvedFilePath);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task WriteFileAtomicallyAsync(string targetPath, string json, CancellationToken cancellationToken)
    {
        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await _fileSystem.WriteAllTextAsync(tempPath, json, cancellationToken);
            _fileSystem.MoveFile(tempPath, targetPath, true);
        }
        finally
        {
            try
            {
                if (_fileSystem.FileExists(tempPath))
                {
                    _fileSystem.DeleteFile(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Failed to delete temporary scan cache file {TempPath}", tempPath);
            }
        }
    }

    /// <inheritdoc />
    public async Task<ScanCacheRecord?> LoadCacheAsync(CancellationToken cancellationToken = default)
    {
        return await LoadFromFileAsync(_resolvedFilePath, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ScanCacheRecord?> LoadCacheForPathAsync(
        string? sptPath,
        CancellationToken cancellationToken = default
    )
    {
        var primary = await LoadFromFileAsync(_resolvedFilePath, cancellationToken);
        if (string.IsNullOrWhiteSpace(sptPath))
        {
            return primary;
        }

        if (
            primary != null
            && (
                string.IsNullOrWhiteSpace(primary.SptPath)
                || string.Equals(
                    NormalizePathKey(primary.SptPath),
                    NormalizePathKey(sptPath),
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
        {
            return primary;
        }

        var perPathFile = GetPerPathCacheFilePath(sptPath);
        return await LoadFromFileAsync(perPathFile, cancellationToken);
    }

    private async Task<ScanCacheRecord?> LoadFromFileAsync(string filePath, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!_fileSystem.FileExists(filePath))
            {
                return null;
            }

            var json = await _fileSystem.ReadAllTextAsync(filePath, cancellationToken);
            return JsonSerializer.Deserialize(
                json,
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ScanCacheRecord
            );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not read scan cache file at {Path}; treating as empty", filePath);
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private string GetPerPathCacheFilePath(string sptPath)
    {
        var normalized = NormalizePathKey(sptPath).ToUpperInvariant();
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var hashHex = Convert.ToHexStringLower(hashBytes)[..16];
        return Path.Combine(_appDataDirectory, "scan_caches", $"scan_cache_{hashHex}.json");
    }

    private static string NormalizePathKey(string path)
    {
        return path.Trim().TrimEnd('/', '\\');
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
    }
}
