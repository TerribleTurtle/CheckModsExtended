using System.Collections.Generic;
using System.Threading;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Tests.Fakes;

/// <summary>
/// Fake implementation of <see cref="IWebProgressTracker"/> for testing.
/// </summary>
public sealed class FakeWebProgressTracker : IWebProgressTracker
{
    /// <summary>
    /// Gets the most recently reported status message.
    /// </summary>
    public string? LastReportedStatus { get; private set; }

    /// <summary>
    /// Gets the most recently reported progress percentage.
    /// </summary>
    public double? LastReportedProgress { get; private set; }

    /// <summary>
    /// Gets the most recently reported phase.
    /// </summary>
    public string? LastReportedPhase { get; private set; }

    /// <summary>
    /// Gets the most recently reported current index.
    /// </summary>
    public int? LastReportedCurrent { get; private set; }

    /// <summary>
    /// Gets the most recently reported total count.
    /// </summary>
    public int? LastReportedTotal { get; private set; }

    /// <summary>
    /// Gets the most recently reported active item.
    /// </summary>
    public string? LastReportedActiveItem { get; private set; }

    /// <summary>
    /// Gets whether a rate limit cooldown was reported.
    /// </summary>
    public bool LastReportedIsRateLimited { get; private set; }

    /// <summary>
    /// Gets the most recently reported rate limit retry cooldown in seconds.
    /// </summary>
    public int? LastReportedRateLimitRetrySeconds { get; private set; }

    /// <summary>
    /// Gets the number of times status was reported.
    /// </summary>
    public int ReportStatusCallCount { get; private set; }

    /// <summary>
    /// Gets the number of times progress was reported.
    /// </summary>
    public int ReportProgressCallCount { get; private set; }

    /// <summary>
    /// Gets the number of times a structured step was reported.
    /// </summary>
    public int ReportStepCallCount { get; private set; }

    /// <summary>
    /// Gets the number of times a rate limit was reported.
    /// </summary>
    public int ReportRateLimitCallCount { get; private set; }

    /// <summary>
    /// Gets the current run identifier.
    /// </summary>
    public long CurrentRunId { get; private set; }

    /// <summary>
    /// Gets the number of times a new run was started.
    /// </summary>
    public int StartNewRunCallCount { get; private set; }

    /// <summary>
    /// Gets the number of times the active run was marked completed.
    /// </summary>
    public int CompleteRunCallCount { get; private set; }

    /// <summary>
    /// Gets whether the current run is marked completed.
    /// </summary>
    public bool IsCurrentRunCompleted { get; private set; }

    /// <inheritdoc />
    public long StartNewRun(string phase, string text)
    {
        CurrentRunId++;
        StartNewRunCallCount++;
        IsCurrentRunCompleted = false;
        LastReportedPhase = phase;
        LastReportedStatus = text;
        LastReportedProgress = 0;
        LastReportedCurrent = null;
        LastReportedTotal = null;
        LastReportedActiveItem = null;
        LastReportedIsRateLimited = false;
        LastReportedRateLimitRetrySeconds = null;
        return CurrentRunId;
    }

    /// <inheritdoc />
    public void CompleteRun()
    {
        CompleteRunCallCount++;
        IsCurrentRunCompleted = true;
    }

    /// <inheritdoc />
    public void ReportStatus(string text)
    {
        LastReportedStatus = text;
        LastReportedIsRateLimited = false;
        LastReportedRateLimitRetrySeconds = null;
        ReportStatusCallCount++;
    }

    /// <inheritdoc />
    public void ReportProgress(double progress)
    {
        LastReportedProgress = progress;
        ReportProgressCallCount++;
    }

    /// <inheritdoc />
    public void ReportStep(
        string phase,
        string text,
        int? current = null,
        int? total = null,
        string? activeItem = null,
        double? progress = null
    )
    {
        LastReportedPhase = phase;
        LastReportedStatus = text;
        LastReportedCurrent = current;
        LastReportedTotal = total;
        LastReportedActiveItem = activeItem;
        LastReportedIsRateLimited = false;
        LastReportedRateLimitRetrySeconds = null;

        if (progress.HasValue)
        {
            LastReportedProgress = progress.Value;
        }
        else if (current.HasValue && total.HasValue && total.Value > 0)
        {
            LastReportedProgress = (current.Value * 100.0) / total.Value;
        }

        ReportStepCallCount++;
        ReportStatusCallCount++;
    }

    /// <inheritdoc />
    public void ReportRateLimit(int retrySeconds, string text)
    {
        LastReportedIsRateLimited = true;
        LastReportedRateLimitRetrySeconds = retrySeconds;
        LastReportedStatus = text;
        ReportRateLimitCallCount++;
        ReportStatusCallCount++;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ScanProgress> SubscribeAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        await System.Threading.Tasks.Task.Yield();
        yield break;
    }
}
