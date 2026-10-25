using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Coordinates global backoff across concurrent Forge API requests when rate limiting (HTTP 429/503) occurs.
/// </summary>
public interface IForgeRateLimitGate
{
    /// <summary>
    /// Gets the UTC timestamp until which Forge API requests are paused, or <see cref="DateTimeOffset.MinValue"/> if no cooldown is active.
    /// </summary>
    DateTimeOffset CooldownUntilUtc { get; }

    /// <summary>
    /// Waits asynchronously if a global rate-limit cooldown is currently active.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the wait.</param>
    /// <returns>A task that completes once the cooldown window has elapsed.</returns>
    Task WaitIfCoolingDownAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a rate-limit cooldown period and notifies the progress tracker.
    /// </summary>
    /// <param name="retryDelay">The duration to pause outgoing requests.</param>
    /// <param name="attemptNumber">The retry attempt number (1-based).</param>
    void ReportRateLimit(TimeSpan retryDelay, int attemptNumber = 1);

    /// <summary>
    /// Inspects an HTTP response for rate-limit headers and returns the recommended retry delay.
    /// </summary>
    /// <param name="response">The HTTP response message.</param>
    /// <param name="attemptNumber">The retry attempt number (1-based).</param>
    /// <returns>The calculated backoff duration.</returns>
    TimeSpan ExtractRetryDelay(HttpResponseMessage? response, int attemptNumber = 1);
}
