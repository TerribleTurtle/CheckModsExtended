using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Thread-safe global rate-limit gate that pauses all queued Forge API calls when HTTP 429 or 503 responses occur.
/// </summary>
public sealed class ForgeRateLimitGate(IWebProgressTracker webProgressTracker, ILogger<ForgeRateLimitGate> logger)
    : IForgeRateLimitGate
{
    private static readonly TimeSpan MinCooldown = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxCooldown = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan BaseBackoff = TimeSpan.FromSeconds(3);

    private long _cooldownUntilUtcTicks;

    /// <inheritdoc />
    public DateTimeOffset CooldownUntilUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _cooldownUntilUtcTicks);
            if (ticks <= 0)
            {
                return DateTimeOffset.MinValue;
            }

            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <inheritdoc />
    public async Task WaitIfCoolingDownAsync(CancellationToken cancellationToken = default)
    {
        var waited = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var until = CooldownUntilUtc;
            var remaining = until - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                if (waited)
                {
                    webProgressTracker.ReportStatus("Rate limit cooldown complete. Resuming scan...");
                }
                return;
            }

            waited = true;
            var stepDelay = remaining > TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : remaining;
            await Task.Delay(stepDelay, cancellationToken);
        }
    }

    /// <inheritdoc />
    public void ReportRateLimit(TimeSpan retryDelay, int attemptNumber = 1)
    {
        var clamped = retryDelay;
        if (clamped < MinCooldown)
        {
            clamped = MinCooldown;
        }
        else if (clamped > MaxCooldown)
        {
            clamped = MaxCooldown;
        }

        var targetUntil = DateTimeOffset.UtcNow.Add(clamped);
        var targetTicks = targetUntil.UtcTicks;

        while (true)
        {
            var currentTicks = Interlocked.Read(ref _cooldownUntilUtcTicks);
            if (targetTicks <= currentTicks)
            {
                break;
            }

            if (Interlocked.CompareExchange(ref _cooldownUntilUtcTicks, targetTicks, currentTicks) == currentTicks)
            {
                var seconds = (int)Math.Ceiling(clamped.TotalSeconds);
                logger.LogWarning(
                    "Forge API rate limit reached. Backing off globally for {RetrySeconds}s (attempt {AttemptNumber})",
                    seconds,
                    attemptNumber
                );
                webProgressTracker.ReportRateLimit(
                    seconds,
                    $"Forge API rate limit reached — pausing {seconds}s before retrying..."
                );
                break;
            }
        }
    }

    /// <inheritdoc />
    public TimeSpan ExtractRetryDelay(HttpResponseMessage? response, int attemptNumber = 1)
    {
        if (response?.Headers.RetryAfter is not null)
        {
            if (response.Headers.RetryAfter.Delta.HasValue && response.Headers.RetryAfter.Delta.Value > TimeSpan.Zero)
            {
                return response.Headers.RetryAfter.Delta.Value;
            }

            if (response.Headers.RetryAfter.Date.HasValue)
            {
                var delta = response.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow;
                if (delta > TimeSpan.Zero)
                {
                    return delta;
                }
            }
        }

        var exponent = Math.Clamp(attemptNumber - 1, 0, 5);
        var exponentialSeconds = BaseBackoff.TotalSeconds * Math.Pow(2, exponent);
        var jitterSeconds = Random.Shared.NextDouble() * 1.5;
        return TimeSpan.FromSeconds(exponentialSeconds + jitterSeconds);
    }
}
