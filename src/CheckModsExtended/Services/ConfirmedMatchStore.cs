using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// File-backed <see cref="IConfirmedMatchStore"/> persisting user-confirmed local GUID to Forge API mod ID mappings.
/// </summary>
public sealed class ConfirmedMatchStore : IConfirmedMatchStore, IDisposable
{
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<ConfirmedMatchStore> _logger;
    private readonly string _resolvedFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile IReadOnlyDictionary<string, int>? _cachedConfirmedMatches;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfirmedMatchStore"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system abstraction used for reading and writing the store file.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="appPaths">The application data directory options.</param>
    public ConfirmedMatchStore(IFileSystem fileSystem, ILogger<ConfirmedMatchStore> logger, IOptions<AppPaths> appPaths)
    {
        _fileSystem = fileSystem;
        _logger = logger;
        _resolvedFilePath = Path.Combine(appPaths.Value.AppDataDirectory, "confirmed_matches.json");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedConfirmedMatches != null)
        {
            return _cachedConfirmedMatches;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_cachedConfirmedMatches != null)
            {
                return _cachedConfirmedMatches;
            }

            if (!_fileSystem.FileExists(_resolvedFilePath))
            {
                _cachedConfirmedMatches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                return _cachedConfirmedMatches;
            }

            var json = await _fileSystem.ReadAllTextAsync(_resolvedFilePath, cancellationToken);
            var deserialized = JsonSerializer.Deserialize(
                json,
                CheckModsExtendedJsonSerializerContext.Default.DictionaryStringInt32
            );
            _cachedConfirmedMatches =
                deserialized != null
                    ? new Dictionary<string, int>(deserialized, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            return _cachedConfirmedMatches;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(
                ex,
                "Could not read confirmed matches file at {Path}; treating as empty",
                _resolvedFilePath
            );
            _cachedConfirmedMatches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            return _cachedConfirmedMatches;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveConfirmationAsync(
        string localGuid,
        int apiModId,
        CancellationToken cancellationToken = default
    )
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var matches = await LoadMatchesInternalAsync(cancellationToken);
            matches[localGuid] = apiModId;
            await PersistMatchesInternalAsync(matches, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not write confirmed matches file at {Path}", _resolvedFilePath);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> RemoveConfirmationAsync(string localGuid, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(localGuid))
        {
            return false;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var matches = await LoadMatchesInternalAsync(cancellationToken);
            if (!matches.Remove(localGuid))
            {
                return false;
            }

            await PersistMatchesInternalAsync(matches, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Could not update confirmed matches file at {Path}", _resolvedFilePath);
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public void ClearCache()
    {
        _lock.Wait();
        try
        {
            _cachedConfirmedMatches = null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<Dictionary<string, int>> LoadMatchesInternalAsync(CancellationToken cancellationToken)
    {
        var matches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (_cachedConfirmedMatches != null)
        {
            foreach (var kvp in _cachedConfirmedMatches)
            {
                matches[kvp.Key] = kvp.Value;
            }
        }
        else if (_fileSystem.FileExists(_resolvedFilePath))
        {
            try
            {
                var json = await _fileSystem.ReadAllTextAsync(_resolvedFilePath, cancellationToken);
                var loadedMatches = JsonSerializer.Deserialize(
                    json,
                    CheckModsExtendedJsonSerializerContext.Default.DictionaryStringInt32
                );
                if (loadedMatches != null)
                {
                    foreach (var kvp in loadedMatches)
                    {
                        matches[kvp.Key] = kvp.Value;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _logger.LogWarning(
                    ex,
                    "Could not read confirmed matches file at {Path} before saving; overwriting",
                    _resolvedFilePath
                );
            }
        }

        return matches;
    }

    private async Task PersistMatchesInternalAsync(Dictionary<string, int> matches, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_resolvedFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            _fileSystem.CreateDirectory(directory);
        }

        var outJson = JsonSerializer.Serialize(
            matches,
            CheckModsExtendedJsonSerializerContext.Default.DictionaryStringInt32
        );

        var tempPath = $"{_resolvedFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await _fileSystem.WriteAllTextAsync(tempPath, outJson, cancellationToken);
            _fileSystem.MoveFile(tempPath, _resolvedFilePath, true);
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
                _logger.LogDebug(ex, "Failed to delete temporary confirmed matches file {TempPath}", tempPath);
            }
        }

        _cachedConfirmedMatches = matches;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
    }
}
