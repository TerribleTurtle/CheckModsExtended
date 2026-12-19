using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// File-backed <see cref="IIgnoredUpdateStore"/>. Stores the ignored-updates list as JSON under the app-data folder and
/// caches it in memory for the lifetime of the run.
/// </summary>
public sealed class IgnoredUpdateStore(
    IOptions<IgnoredUpdateOptions> options,
    IOptions<AppPaths> appPaths,
    IFileSystem fileSystem,
    ILogger<IgnoredUpdateStore>? logger = null
) : IIgnoredUpdateStore, IDisposable
{
    private readonly string _resolvedFilePath = Path.IsPathRooted(
        string.IsNullOrWhiteSpace(options.Value.FilePath) ? "ignored-updates.json" : options.Value.FilePath
    )
        ? (string.IsNullOrWhiteSpace(options.Value.FilePath) ? "ignored-updates.json" : options.Value.FilePath)
        : Path.Combine(
            appPaths.Value.AppDataDirectory,
            string.IsNullOrWhiteSpace(options.Value.FilePath) ? "ignored-updates.json" : options.Value.FilePath
        );
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly ILogger<IgnoredUpdateStore> _logger = logger ?? NullLogger<IgnoredUpdateStore>.Instance;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private List<IgnoredUpdate>? _cache;

    /// <inheritdoc />
    public async Task<IReadOnlyList<IgnoredUpdate>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_cache is null)
            {
                _cache = await ReadFromDiskAsync(cancellationToken);
            }

            return _cache.ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> IsIgnoredAsync(Mod mod, CancellationToken cancellationToken = default)
    {
        if (!mod.Api.ApiModId.HasValue || mod.Update.LatestVersion is null)
        {
            return false;
        }

        return await IsIgnoredAsync(
            mod.Api.ApiModId.Value,
            mod.Local.LocalVersion,
            mod.Update.LatestVersion,
            cancellationToken
        );
    }

    /// <summary>Value-based overload of <see cref="IsIgnoredAsync(Mod, CancellationToken)"/>.</summary>
    internal async Task<bool> IsIgnoredAsync(
        int apiModId,
        string localVersion,
        string latestVersion,
        CancellationToken cancellationToken = default
    )
    {
        return await GetIgnoredUpdateAsync(apiModId, localVersion, latestVersion, cancellationToken) is not null;
    }

    /// <inheritdoc />
    public async Task<IgnoredUpdate?> GetIgnoredUpdateAsync(Mod mod, CancellationToken cancellationToken = default)
    {
        if (!mod.Api.ApiModId.HasValue || mod.Update.LatestVersion is null)
        {
            return null;
        }

        return await GetIgnoredUpdateAsync(
            mod.Api.ApiModId.Value,
            mod.Local.LocalVersion,
            mod.Update.LatestVersion,
            cancellationToken
        );
    }

    /// <summary>Value-based overload of <see cref="GetIgnoredUpdateAsync(Mod, CancellationToken)"/>.</summary>
    internal async Task<IgnoredUpdate?> GetIgnoredUpdateAsync(
        int apiModId,
        string localVersion,
        string latestVersion,
        CancellationToken cancellationToken = default
    )
    {
        var entries = await LoadAsync(cancellationToken);

        var key = MakeKey(apiModId, localVersion, latestVersion);
        var exactMatch = entries.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
        if (exactMatch is not null)
        {
            return exactMatch;
        }

        return entries.FirstOrDefault(x =>
            x.ApiModId == apiModId
            && SemVer.AreVersionsEquivalent(x.LocalVersion, localVersion)
            && SemVer.AreVersionsEquivalent(x.IgnoredLatestVersion, latestVersion)
        );
    }

    /// <inheritdoc />
    public async Task SaveAsync(IReadOnlyList<IgnoredUpdate> entries, CancellationToken cancellationToken = default)
    {
        var list = entries.ToList();

        await _lock.WaitAsync(cancellationToken);
        try
        {
            await WriteToDiskAsync(list, cancellationToken);
            _cache = list;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> MergeWithoutOverwriteAsync(
        IReadOnlyList<IgnoredUpdate> incoming,
        CancellationToken cancellationToken = default
    )
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_cache is null)
            {
                _cache = await ReadFromDiskAsync(cancellationToken);
            }

            var current = _cache.ToList();
            var keys = current.Select(e => e.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var added = 0;
            foreach (var entry in incoming)
            {
                // Skip entries already present by key or semantic version equivalence.
                if (
                    !keys.Add(entry.Key)
                    || current.Any(e =>
                        e.ApiModId == entry.ApiModId
                        && SemVer.AreVersionsEquivalent(e.LocalVersion, entry.LocalVersion)
                        && SemVer.AreVersionsEquivalent(e.IgnoredLatestVersion, entry.IgnoredLatestVersion)
                    )
                )
                {
                    continue;
                }

                current.Add(
                    entry with
                    {
                        Source = IgnoreSource.Remote,
                        DismissedUtc = entry.DismissedUtc ?? DateTimeOffset.UtcNow,
                    }
                );
                added++;
            }

            if (added > 0)
            {
                await WriteToDiskAsync(current, cancellationToken);
                _cache = current;
            }

            return added;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> SyncRemoteIgnoresAsync(
        IReadOnlyList<IgnoredUpdate> remoteList,
        CancellationToken cancellationToken = default
    )
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_cache is null)
            {
                _cache = await ReadFromDiskAsync(cancellationToken);
            }

            var current = _cache.Where(e => e.Source == IgnoreSource.User).ToList();
            var userKeys = current.Select(e => e.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var added = 0;
            foreach (var entry in remoteList)
            {
                if (
                    userKeys.Contains(entry.Key)
                    || current.Any(e =>
                        e.ApiModId == entry.ApiModId
                        && SemVer.AreVersionsEquivalent(e.LocalVersion, entry.LocalVersion)
                        && SemVer.AreVersionsEquivalent(e.IgnoredLatestVersion, entry.IgnoredLatestVersion)
                    )
                )
                {
                    continue;
                }

                current.Add(
                    entry with
                    {
                        Source = IgnoreSource.Remote,
                        DismissedUtc = entry.DismissedUtc ?? DateTimeOffset.UtcNow,
                    }
                );
                added++;
            }

            await WriteToDiskAsync(current, cancellationToken);
            _cache = current;

            return added;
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
            _cache = null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<IgnoredUpdate>> ReadFromDiskAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!_fileSystem.FileExists(_resolvedFilePath))
            {
                return [];
            }

            var json = await _fileSystem.ReadAllTextAsync(_resolvedFilePath, cancellationToken);
            if (string.IsNullOrWhiteSpace(json))
            {
                return [];
            }

            var file = JsonSerializer.Deserialize(
                json,
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.IgnoredUpdatesFile
            );
            if (file?.Ignored is null)
            {
                return [];
            }

            // Keep only well-formed entries.
            return file.Ignored.Where(e => e.IsWellFormed).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(
                ex,
                "Could not read ignored updates file at {Path}; treating as empty",
                _resolvedFilePath
            );
            return [];
        }
    }

    private async Task WriteToDiskAsync(List<IgnoredUpdate> entries, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_resolvedFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            _fileSystem.CreateDirectory(directory);
        }

        var file = new IgnoredUpdatesFile(IgnoredUpdatesFile.CurrentSchemaVersion, entries);
        var json = JsonSerializer.Serialize(
            file,
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.IgnoredUpdatesFile
        );

        // Atomic write: stage to a unique temp file then move into place.
        var tempPath = $"{_resolvedFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await _fileSystem.WriteAllTextAsync(tempPath, json, cancellationToken);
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
                _logger.LogDebug(ex, "Failed to delete temporary ignored updates file {TempPath}", tempPath);
            }
        }
    }

    private static string MakeKey(int apiModId, string localVersion, string latestVersion)
    {
        return $"{apiModId}|{localVersion}|{latestVersion}";
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
    }
}
