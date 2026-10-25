using System.Collections.Generic;
using System.Threading;

namespace CheckModsExtended.Services.UI;

/// <summary>
/// Represents the progress of a scan operation for web subscribers.
/// </summary>
/// <param name="Text">The human-readable description of current activity.</param>
/// <param name="Progress">The overall percentage of completion, if known.</param>
/// <param name="Phase">The high-level phase of the scan (e.g. validating, scanning, querying, dependencies).</param>
/// <param name="Current">The current step or item index within the active phase.</param>
/// <param name="Total">The total number of steps or items in the active phase.</param>
/// <param name="ActiveItem">The name or identifier of the active item being processed.</param>
/// <param name="IsRateLimited">Whether the scan is currently paused due to an API rate limit.</param>
/// <param name="RateLimitRetrySeconds">The cooldown duration in seconds before retrying.</param>
public sealed record ScanProgress(
    string Text,
    double? Progress,
    string? Phase = null,
    int? Current = null,
    int? Total = null,
    string? ActiveItem = null,
    bool IsRateLimited = false,
    int? RateLimitRetrySeconds = null
);

/// <summary>
/// Tracks and broadcasts scan progress updates to web clients.
/// </summary>
public interface IWebProgressTracker
{
    /// <summary>
    /// Reports a textual status update.
    /// </summary>
    /// <param name="text">The status message.</param>
    void ReportStatus(string text);

    /// <summary>
    /// Reports numeric progress percentage.
    /// </summary>
    /// <param name="progress">The progress percentage from 0 to 100.</param>
    void ReportProgress(double progress);

    /// <summary>
    /// Reports a structured step in the scanning workflow.
    /// </summary>
    /// <param name="phase">The high-level workflow phase.</param>
    /// <param name="text">The human-readable status text.</param>
    /// <param name="current">The current item or step index.</param>
    /// <param name="total">The total number of items or steps.</param>
    /// <param name="activeItem">The name of the item currently being processed.</param>
    /// <param name="progress">The overall percentage of completion, or null to auto-compute or keep existing.</param>
    void ReportStep(
        string phase,
        string text,
        int? current = null,
        int? total = null,
        string? activeItem = null,
        double? progress = null
    );

    /// <summary>
    /// Reports that an API rate limit cooldown is active.
    /// </summary>
    /// <param name="retrySeconds">The cooldown duration in seconds.</param>
    /// <param name="text">The message describing the rate limit state.</param>
    void ReportRateLimit(int retrySeconds, string text);

    /// <summary>
    /// Subscribes to the stream of scan progress updates.
    /// </summary>
    /// <param name="token">A cancellation token.</param>
    /// <returns>An asynchronous stream of <see cref="ScanProgress"/> updates.</returns>
    IAsyncEnumerable<ScanProgress> SubscribeAsync(CancellationToken token);
}
