using System;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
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
    private readonly RuntimeConfig? _runtimeConfig;

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheResultsStep"/> class.
    /// </summary>
    /// <param name="cacheService">The scan cache service used to persist scan snapshots.</param>
    /// <param name="runtimeConfig">The optional runtime configuration controlling component filtering.</param>
    public CacheResultsStep(IScanCacheService cacheService, RuntimeConfig? runtimeConfig = null)
    {
        _cacheService = cacheService;
        _runtimeConfig = runtimeConfig;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        if (context.IsCancelled)
        {
            return;
        }

        if (
            _runtimeConfig is not null
            && !string.IsNullOrWhiteSpace(_runtimeConfig.ComponentFilter)
            && !string.Equals(_runtimeConfig.ComponentFilter, "all", StringComparison.OrdinalIgnoreCase)
        )
        {
            return;
        }

        var response = ScanResponseMapper.Map(context);
        var record = new ScanCacheRecord(DateTimeOffset.UtcNow, context.SptPath, response);
        await _cacheService.SaveCacheAsync(record, cancellationToken);
    }
}
