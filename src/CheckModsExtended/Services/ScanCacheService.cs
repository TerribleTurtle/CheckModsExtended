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

    /// <inheritdoc />
    public async Task UpdateAllCachesAsync(
        Func<ScanCacheRecord, ScanCacheRecord?> transform,
        CancellationToken cancellationToken = default
    )
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            string? primaryPerPathFile = null;
            if (_fileSystem.FileExists(_resolvedFilePath))
            {
                var primary = await TryReadRecordUnlockedAsync(_resolvedFilePath, cancellationToken);
                if (primary is not null)
                {
                    if (!string.IsNullOrWhiteSpace(primary.SptPath))
                    {
                        primaryPerPathFile = GetPerPathCacheFilePath(primary.SptPath);
                    }

                    var updatedPrimary = transform(primary);
                    if (updatedPrimary is not null)
                    {
                        var primaryJson = JsonSerializer.Serialize(
                            updatedPrimary,
                            CheckModsExtendedJsonSerializerContext.Default.ScanCacheRecord
                        );
                        await WriteFileAtomicallyAsync(_resolvedFilePath, primaryJson, cancellationToken);

                        if (!string.IsNullOrWhiteSpace(primaryPerPathFile))
                        {
                            var perPathDir = Path.GetDirectoryName(primaryPerPathFile);
                            if (!string.IsNullOrEmpty(perPathDir))
                            {
                                _fileSystem.CreateDirectory(perPathDir);
                            }

                            await WriteFileAtomicallyAsync(primaryPerPathFile, primaryJson, cancellationToken);
                        }
                    }
                }
            }

            var cachesDir = Path.Combine(_appDataDirectory, "scan_caches");
            if (!_fileSystem.DirectoryExists(cachesDir))
            {
                return;
            }

            foreach (var file in _fileSystem.GetFiles(cachesDir, "scan_cache_*.json", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (
                    !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || (
                        !string.IsNullOrWhiteSpace(primaryPerPathFile)
                        && string.Equals(file, primaryPerPathFile, StringComparison.OrdinalIgnoreCase)
                    )
                )
                {
                    continue;
                }

                var record = await TryReadRecordUnlockedAsync(file, cancellationToken);
                if (record is null)
                {
                    continue;
                }

                var updatedRecord = transform(record);
                if (updatedRecord is not null)
                {
                    var perPathJson = JsonSerializer.Serialize(
                        updatedRecord,
                        CheckModsExtendedJsonSerializerContext.Default.ScanCacheRecord
                    );
                    await WriteFileAtomicallyAsync(file, perPathJson, cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not update scan cache files in {Directory}", _appDataDirectory);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<ScanCacheRecord?> TryReadRecordUnlockedAsync(
        string filePath,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (!_fileSystem.FileExists(filePath))
            {
                return null;
            }

            var json = await _fileSystem.ReadAllTextAsync(filePath, cancellationToken);
            return JsonSerializer.Deserialize(json, CheckModsExtendedJsonSerializerContext.Default.ScanCacheRecord);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not read scan cache file at {Path}; treating as empty", filePath);
            return null;
        }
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
