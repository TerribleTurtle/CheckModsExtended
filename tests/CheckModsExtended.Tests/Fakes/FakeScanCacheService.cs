using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Tests.Fakes;

public class FakeScanCacheService : IScanCacheService
{
    private readonly Dictionary<string, ScanCacheRecord> _recordsByPath = new(StringComparer.OrdinalIgnoreCase);

    public ScanCacheRecord? SavedRecord { get; private set; }
    public bool ShouldThrow { get; set; } = false;

    public Task SaveCacheAsync(ScanCacheRecord record, CancellationToken cancellationToken = default)
    {
        SavedRecord = record;
        if (!string.IsNullOrWhiteSpace(record.SptPath))
        {
            _recordsByPath[record.SptPath] = record;
        }

        return Task.CompletedTask;
    }

    public Task<ScanCacheRecord?> LoadCacheAsync(CancellationToken cancellationToken = default)
    {
        if (ShouldThrow)
        {
            throw new Exception("Simulated exception from FakeScanCacheService");
        }

        return Task.FromResult(SavedRecord);
    }

    public Task<ScanCacheRecord?> LoadCacheForPathAsync(string? sptPath, CancellationToken cancellationToken = default)
    {
        if (ShouldThrow)
        {
            throw new Exception("Simulated exception from FakeScanCacheService");
        }

        if (!string.IsNullOrWhiteSpace(sptPath) && _recordsByPath.TryGetValue(sptPath, out var perPathRecord))
        {
            return Task.FromResult<ScanCacheRecord?>(perPathRecord);
        }

        return Task.FromResult(SavedRecord);
    }

    public Task UpdateAllCachesAsync(
        Func<ScanCacheRecord, ScanCacheRecord?> transform,
        CancellationToken cancellationToken = default
    )
    {
        if (ShouldThrow)
        {
            throw new Exception("Simulated exception from FakeScanCacheService");
        }

        if (SavedRecord is not null)
        {
            var updatedPrimary = transform(SavedRecord);
            if (updatedPrimary is not null)
            {
                SavedRecord = updatedPrimary;
                if (!string.IsNullOrWhiteSpace(updatedPrimary.SptPath))
                {
                    _recordsByPath[updatedPrimary.SptPath] = updatedPrimary;
                }
            }
        }

        foreach (var key in new List<string>(_recordsByPath.Keys))
        {
            var existing = _recordsByPath[key];
            var updated = transform(existing);
            if (updated is not null)
            {
                _recordsByPath[key] = updated;
                if (
                    SavedRecord is not null
                    && !string.IsNullOrWhiteSpace(SavedRecord.SptPath)
                    && string.Equals(SavedRecord.SptPath, key, StringComparison.OrdinalIgnoreCase)
                )
                {
                    SavedRecord = updated;
                }
            }
        }

        return Task.CompletedTask;
    }
}
