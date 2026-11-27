using System.Collections.Generic;
using System.Threading;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Tracks and broadcasts scan progress updates to web clients.
/// </summary>
public interface IWebProgressTracker
{
    /// <summary>
    /// Begins a new tracked operation run with a monotonically increasing run identifier,
    /// resetting progress to 0 and clearing previous step and rate-limit state.
    /// </summary>
    /// <param name="phase">The initial structured workflow phase.</param>
    /// <param name="text">The initial human-readable status message.</param>
    /// <returns>The newly assigned monotonically increasing run identifier.</returns>
    long StartNewRun(string phase, string text);

    /// <summary>
    /// Marks the current tracked operation run as completed so newly connected subscribers do not replay it as active.
    /// </summary>
    void CompleteRun();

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
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>An asynchronous stream of <see cref="ScanProgress"/> updates.</returns>
    IAsyncEnumerable<ScanProgress> SubscribeAsync(CancellationToken cancellationToken = default);
}
