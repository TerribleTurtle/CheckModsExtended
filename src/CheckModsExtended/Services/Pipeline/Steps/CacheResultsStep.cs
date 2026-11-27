using System;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;

namespace CheckModsExtended.Services.Pipeline.Steps;

/// <summary>
/// Caches the results of the pipeline scan for fast cold-starts.
/// </summary>
public sealed class CacheResultsStep : IWorkflowStep
{
    private readonly IScanCacheService _cacheService;

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheResultsStep"/> class.
    /// </summary>
    /// <param name="cacheService">The scan cache service used to persist scan snapshots.</param>
    public CacheResultsStep(IScanCacheService cacheService)
    {
        _cacheService = cacheService;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        if (context.IsCancelled)
        {
            return;
        }

        var response = ScanResponseMapper.Map(context);
        var record = new ScanCacheRecord(DateTimeOffset.UtcNow, context.SptPath, response);
        await _cacheService.SaveCacheAsync(record, cancellationToken);
    }
}
