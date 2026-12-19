using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IIgnoreService"/>.
/// </summary>
public sealed class IgnoreService : IIgnoreService
{
    private static readonly SemaphoreSlim _mutationLock = new(1, 1);
    private readonly IIgnoredUpdateStore _store;
    private readonly IScanCacheService? _scanCacheService;
    private readonly IModSearchClient? _modSearchClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="IgnoreService"/> class.
    /// </summary>
    public IgnoreService(
        IIgnoredUpdateStore store,
        IScanCacheService? scanCacheService = null,
        IModSearchClient? modSearchClient = null
    )
    {
        _store = store;
        _scanCacheService = scanCacheService;
        _modSearchClient = modSearchClient;
    }

    /// <inheritdoc />
    public Task<bool> AddIgnoreAsync(
        int apiModId,
        string localVersion,
        string latestVersion,
        CancellationToken cancellationToken = default
    )
    {
        return AddIgnoreAsync(apiModId, localVersion, latestVersion, name: null, guid: null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> AddIgnoreAsync(
        int apiModId,
        string localVersion,
        string latestVersion,
        string? name,
        string? guid = null,
        CancellationToken cancellationToken = default
    )
    {
        if (apiModId <= 0 || string.IsNullOrWhiteSpace(localVersion) || string.IsNullOrWhiteSpace(latestVersion))
        {
            return false;
        }

        var trimmedLocalVersion = localVersion.Trim();
        var trimmedLatestVersion = latestVersion.Trim();

        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            var ignores = (await _store.LoadAsync(cancellationToken)).ToList();
            var resolvedName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            var resolvedGuid = string.IsNullOrWhiteSpace(guid) ? null : guid.Trim();

            if (resolvedName is null || resolvedGuid is null)
            {
                var prior = ignores.FirstOrDefault(i =>
                    i.ApiModId == apiModId && (!string.IsNullOrWhiteSpace(i.Name) || !string.IsNullOrWhiteSpace(i.Guid))
                );
                if (prior is not null)
                {
                    resolvedName ??= string.IsNullOrWhiteSpace(prior.Name) ? null : prior.Name;
                    resolvedGuid ??= string.IsNullOrWhiteSpace(prior.Guid) ? null : prior.Guid;
                }
            }

            if ((resolvedName is null || resolvedGuid is null) && _scanCacheService is not null)
            {
                var cached = await _scanCacheService.LoadCacheAsync(cancellationToken);
                var cachedMod = cached?.Response?.Mods?.FirstOrDefault(m =>
                    m.Id == apiModId || m.CandidateApiModId == apiModId
                );
                if (cachedMod is not null)
                {
                    if (resolvedName is null && !string.IsNullOrWhiteSpace(cachedMod.Name))
                    {
                        resolvedName = cachedMod.Name;
                    }

                    if (resolvedGuid is null && !string.IsNullOrWhiteSpace(cachedMod.LocalGuid))
                    {
                        resolvedGuid = cachedMod.LocalGuid;
                    }
                }
            }

            if (resolvedName is null && _modSearchClient is not null)
            {
                var modResult = await _modSearchClient.GetModByIdAsync(apiModId, cancellationToken);
                if (modResult.TryPickT0(out var foundMod, out _))
                {
                    if (!string.IsNullOrWhiteSpace(foundMod.Name))
                    {
                        resolvedName = foundMod.Name;
                    }

                    if (resolvedGuid is null && !string.IsNullOrWhiteSpace(foundMod.Guid))
                    {
                        resolvedGuid = foundMod.Guid;
                    }
                }
            }

            var existingIndex = ignores.FindIndex(i =>
                i.ApiModId == apiModId
                && CheckModsExtended.Utils.SemVer.AreVersionsEquivalent(i.LocalVersion, trimmedLocalVersion)
                && CheckModsExtended.Utils.SemVer.AreVersionsEquivalent(i.IgnoredLatestVersion, trimmedLatestVersion)
            );

            if (existingIndex >= 0)
            {
                var existing = ignores[existingIndex];
                var updatedName = string.IsNullOrWhiteSpace(existing.Name) ? resolvedName : existing.Name;
                var updatedGuid = string.IsNullOrWhiteSpace(existing.Guid) ? resolvedGuid : existing.Guid;
                if (updatedName != existing.Name || updatedGuid != existing.Guid)
                {
                    ignores[existingIndex] = existing with { Name = updatedName, Guid = updatedGuid };
                    await _store.SaveAsync(ignores, cancellationToken);
                }

                await SyncScanCacheIgnoresAsync(ignores, cancellationToken);
                return false;
            }

            var newIgnore = new IgnoredUpdate(
                ApiModId: apiModId,
                LocalVersion: trimmedLocalVersion,
                IgnoredLatestVersion: trimmedLatestVersion,
                Name: resolvedName,
                Guid: resolvedGuid,
                Source: IgnoreSource.User,
                DismissedUtc: DateTimeOffset.UtcNow
            );

            if (!newIgnore.IsWellFormed)
            {
                return false;
            }

            ignores.Add(newIgnore);
            await _store.SaveAsync(ignores, cancellationToken);
            await SyncScanCacheIgnoresAsync(ignores, cancellationToken);
            return true;
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> RemoveIgnoreAsync(int apiModId, CancellationToken cancellationToken = default)
    {
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            var ignores = (await _store.LoadAsync(cancellationToken)).ToList();
            var removedCount = ignores.RemoveAll(i => i.ApiModId == apiModId);

            if (removedCount > 0)
            {
                await _store.SaveAsync(ignores, cancellationToken);
                await SyncScanCacheIgnoresAsync(ignores, cancellationToken);
            }

            return removedCount;
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    private async Task SyncScanCacheIgnoresAsync(
        IReadOnlyList<IgnoredUpdate> ignores,
        CancellationToken cancellationToken
    )
    {
        if (_scanCacheService is null)
        {
            return;
        }

        await _scanCacheService.UpdateAllCachesAsync(
            cached => ApplyIgnoresToCacheRecord(cached, ignores),
            cancellationToken
        );
    }

    private static ScanCacheRecord? ApplyIgnoresToCacheRecord(
        ScanCacheRecord cached,
        IReadOnlyList<IgnoredUpdate> ignores
    )
    {
        if (cached.Response?.Mods is not { Count: > 0 } cachedMods)
        {
            return null;
        }

        var updatedMods = new List<ModDto>(cachedMods.Count);
        var changed = false;

        foreach (var dto in cachedMods)
        {
            if (
                dto.Id is > 0
                && string.Equals(dto.Status, nameof(UpdateStatus.UpdateAvailable), StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(dto.LatestVersion)
                && !string.Equals(dto.LatestVersion.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase)
            )
            {
                var match = ignores.FirstOrDefault(i =>
                    i.ApiModId == dto.Id.Value
                    && CheckModsExtended.Utils.SemVer.AreVersionsEquivalent(i.LocalVersion, dto.LocalVersion)
                    && CheckModsExtended.Utils.SemVer.AreVersionsEquivalent(i.IgnoredLatestVersion, dto.LatestVersion)
                );
                var nextIgnored = match is not null;
                var nextSource = match?.Source.ToString();
                if (
                    dto.IsIgnored != nextIgnored
                    || !string.Equals(dto.IgnoreSource, nextSource, StringComparison.OrdinalIgnoreCase)
                )
                {
                    updatedMods.Add(dto with { IsIgnored = nextIgnored, IgnoreSource = nextSource });
                    changed = true;
                    continue;
                }
            }

            updatedMods.Add(dto);
        }

        if (!changed)
        {
            return null;
        }

        return cached with
        {
            CachedAtUtc = DateTimeOffset.UtcNow,
            Response = cached.Response with { Mods = updatedMods },
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<IgnoredUpdate>> GetIgnoresAsync(CancellationToken cancellationToken = default)
    {
        return await _store.LoadAsync(cancellationToken);
    }
}
