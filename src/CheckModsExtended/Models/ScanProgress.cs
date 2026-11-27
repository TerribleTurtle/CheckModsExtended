namespace CheckModsExtended.Models;

/// <summary>
/// Represents the progress of a scan operation for web subscribers.
/// </summary>
/// <param name="Text">The human-readable description of current activity.</param>
/// <param name="Progress">The overall percentage of completion, if known.</param>
/// <param name="Phase">The high-level phase of the scan (e.g. <see cref="WebScanPhase.Validating"/>, <see cref="WebScanPhase.Loading"/>, <see cref="WebScanPhase.Enriching"/>, <see cref="WebScanPhase.Dependencies"/>, <see cref="WebScanPhase.Updating"/>).</param>
/// <param name="Current">The current step or item index within the active phase.</param>
/// <param name="Total">The total number of steps or items in the active phase.</param>
/// <param name="ActiveItem">The name or identifier of the active item being processed.</param>
/// <param name="IsRateLimited">Whether the scan is currently paused due to an API rate limit.</param>
/// <param name="RateLimitRetrySeconds">The cooldown duration in seconds before retrying.</param>
/// <param name="RunId">The monotonically increasing run identifier for the active operation.</param>
/// <param name="IsCompleted">Whether the tracked operation run has finished.</param>
public sealed record ScanProgress(
    string Text,
    double? Progress,
    string? Phase = null,
    int? Current = null,
    int? Total = null,
    string? ActiveItem = null,
    bool IsRateLimited = false,
    int? RateLimitRetrySeconds = null,
    long RunId = 0,
    bool IsCompleted = false
);
