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
using SPTarkov.DI.Annotations;

namespace CheckModsExtended.Services;

[Injectable(InjectionType.Singleton)]
public sealed class ConfirmedMatchStore : IConfirmedMatchStore, IDisposable
{
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<ConfirmedMatchStore> _logger;
    private readonly string _resolvedFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile IReadOnlyDictionary<string, int>? _cachedConfirmedMatches;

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
                _cachedConfirmedMatches = new Dictionary<string, int>();
                return _cachedConfirmedMatches;
            }

            var json = await _fileSystem.ReadAllTextAsync(_resolvedFilePath, cancellationToken);
            _cachedConfirmedMatches =
                JsonSerializer.Deserialize(json, CheckModsExtendedJsonSerializerContext.Default.DictionaryStringInt32)
                ?? new Dictionary<string, int>();

            return _cachedConfirmedMatches;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(
                ex,
                "Could not read confirmed matches file at {Path}; treating as empty",
                _resolvedFilePath
            );
            _cachedConfirmedMatches = new Dictionary<string, int>();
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
            var matches = new Dictionary<string, int>();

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

            matches[localGuid] = apiModId;

            var directory = Path.GetDirectoryName(_resolvedFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                _fileSystem.CreateDirectory(directory);
            }

            var outJson = JsonSerializer.Serialize(
                matches,
                CheckModsExtendedJsonSerializerContext.Default.DictionaryStringInt32
            );

            var tempPath = _resolvedFilePath + ".tmp";
            await _fileSystem.WriteAllTextAsync(tempPath, outJson, cancellationToken);
            _fileSystem.MoveFile(tempPath, _resolvedFilePath, true);

            _cachedConfirmedMatches = matches;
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

    public void Dispose()
    {
        _lock.Dispose();
    }
}
