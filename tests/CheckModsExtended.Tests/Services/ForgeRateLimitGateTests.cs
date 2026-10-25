using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ForgeRateLimitGateTests
{
    [Fact]
    public void ReportRateLimit_SetsCooldownAndNotifiesProgressTracker()
    {
        var tracker = new FakeWebProgressTracker();
        var gate = new ForgeRateLimitGate(tracker, NullLogger<ForgeRateLimitGate>.Instance);

        gate.ReportRateLimit(TimeSpan.FromSeconds(5), attemptNumber: 2);

        Assert.True(gate.CooldownUntilUtc > DateTimeOffset.UtcNow);
        Assert.Equal(1, tracker.ReportStatusCallCount);
        Assert.Contains("rate limit", tracker.LastReportedStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExtractRetryDelay_UsesRetryAfterDeltaHeader_WhenPresent()
    {
        var tracker = new FakeWebProgressTracker();
        var gate = new ForgeRateLimitGate(tracker, NullLogger<ForgeRateLimitGate>.Instance);
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(14));

        var delay = gate.ExtractRetryDelay(response, attemptNumber: 1);

        Assert.Equal(TimeSpan.FromSeconds(14), delay);
    }

    [Fact]
    public void ExtractRetryDelay_UsesExponentialBackoff_WhenHeaderMissing()
    {
        var tracker = new FakeWebProgressTracker();
        var gate = new ForgeRateLimitGate(tracker, NullLogger<ForgeRateLimitGate>.Instance);
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);

        var delay1 = gate.ExtractRetryDelay(response, attemptNumber: 1);
        var delay3 = gate.ExtractRetryDelay(response, attemptNumber: 3);

        Assert.True(delay1 >= TimeSpan.FromSeconds(3));
        Assert.True(delay3 > delay1);
    }

    [Fact]
    public async Task WaitIfCoolingDownAsync_ReturnsImmediately_WhenNoCooldownActive()
    {
        var tracker = new FakeWebProgressTracker();
        var gate = new ForgeRateLimitGate(tracker, NullLogger<ForgeRateLimitGate>.Instance);

        await gate.WaitIfCoolingDownAsync(CancellationToken.None);

        Assert.Equal(DateTimeOffset.MinValue, gate.CooldownUntilUtc);
    }
}
