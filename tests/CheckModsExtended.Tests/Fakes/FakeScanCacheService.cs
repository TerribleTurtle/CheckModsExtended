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
}
