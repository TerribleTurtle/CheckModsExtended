using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.UI;
using Xunit;

namespace CheckModsExtended.Tests.Services.UI;

public sealed class WebProgressTrackerTests
{
    [Fact]
    public async Task SubscribeAsync_ReceivesInitialState()
    {
        // Arrange
        var tracker = new WebProgressTracker();
        tracker.ReportStatus("Initial Status");
        tracker.ReportProgress(50.0);

        using var cts = new CancellationTokenSource();

        // Act
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        var moved = await iterator.MoveNextAsync();

        // Assert
        Assert.True(moved);
        Assert.Equal("Initial Status", iterator.Current.Text);
        Assert.Equal(50.0, iterator.Current.Progress);

        cts.Cancel();
    }

    [Fact]
    public async Task SubscribeAsync_ReceivesUpdates()
    {
        // Arrange
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();

        // Act & Assert
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);

        // Initial state
        await iterator.MoveNextAsync();
        Assert.Equal(string.Empty, iterator.Current.Text);
        Assert.Equal(0, iterator.Current.Progress);

        // Update status
        tracker.ReportStatus("New Status");
        await iterator.MoveNextAsync();
        Assert.Equal("New Status", iterator.Current.Text);
        Assert.Equal(0, iterator.Current.Progress);

        // Update progress
        tracker.ReportProgress(75.0);
        await iterator.MoveNextAsync();
        Assert.Equal("New Status", iterator.Current.Text);
        Assert.Equal(75.0, iterator.Current.Progress);

        cts.Cancel();
    }

    [Fact]
    public async Task Subscribe_async_receives_default_initial_state()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();

        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        var moved = await iterator.MoveNextAsync();

        Assert.True(moved);
        Assert.Equal(string.Empty, iterator.Current.Text);
        Assert.Equal(0, iterator.Current.Progress);
        Assert.Null(iterator.Current.Phase);
        Assert.Null(iterator.Current.Current);
        Assert.Null(iterator.Current.Total);
        Assert.Null(iterator.Current.ActiveItem);
        Assert.False(iterator.Current.IsRateLimited);
        Assert.Null(iterator.Current.RateLimitRetrySeconds);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_step_updates_phase_current_total_and_computes_progress()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportStep("verifying", "Verifying mods (2/10)", current: 2, total: 10);
        await iterator.MoveNextAsync();

        Assert.Equal("verifying", iterator.Current.Phase);
        Assert.Equal("Verifying mods (2/10)", iterator.Current.Text);
        Assert.Equal(2, iterator.Current.Current);
        Assert.Equal(10, iterator.Current.Total);
        Assert.Equal(20.0, iterator.Current.Progress);
        Assert.False(iterator.Current.IsRateLimited);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_step_respects_explicit_progress_over_computed()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportStep(
            phase: "dependencies",
            text: "Resolving dependencies",
            current: 1,
            total: 10,
            progress: 88.5
        );
        await iterator.MoveNextAsync();

        Assert.Equal("dependencies", iterator.Current.Phase);
        Assert.Equal(88.5, iterator.Current.Progress);
        Assert.Equal(1, iterator.Current.Current);
        Assert.Equal(10, iterator.Current.Total);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_step_tracks_active_item()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportStep(phase: "enriching", text: "Processing SPT-Aki", activeItem: "SPT-Aki");
        await iterator.MoveNextAsync();

        Assert.Equal("enriching", iterator.Current.Phase);
        Assert.Equal("SPT-Aki", iterator.Current.ActiveItem);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_rate_limit_sets_is_rate_limited_and_retry_seconds()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportStep("querying", "Querying Forge API", current: 5, total: 20);
        await iterator.MoveNextAsync();

        tracker.ReportRateLimit(45, "Rate limit reached — pausing 45s");
        await iterator.MoveNextAsync();

        Assert.Equal("querying", iterator.Current.Phase);
        Assert.Equal("Rate limit reached — pausing 45s", iterator.Current.Text);
        Assert.True(iterator.Current.IsRateLimited);
        Assert.Equal(45, iterator.Current.RateLimitRetrySeconds);
        Assert.Equal(25.0, iterator.Current.Progress);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_status_clears_rate_limit_and_preserves_phase()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportStep("querying", "Querying Forge API");
        await iterator.MoveNextAsync();

        tracker.ReportRateLimit(30, "Rate limited");
        await iterator.MoveNextAsync();
        Assert.True(iterator.Current.IsRateLimited);

        tracker.ReportStatus("Resuming queries...");
        await iterator.MoveNextAsync();

        Assert.Equal("querying", iterator.Current.Phase);
        Assert.Equal("Resuming queries...", iterator.Current.Text);
        Assert.False(iterator.Current.IsRateLimited);
        Assert.Null(iterator.Current.RateLimitRetrySeconds);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_step_clears_rate_limit()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportRateLimit(15, "Pausing for rate limit");
        await iterator.MoveNextAsync();
        Assert.True(iterator.Current.IsRateLimited);

        tracker.ReportStep("querying", "Resumed query", current: 6, total: 20);
        await iterator.MoveNextAsync();

        Assert.False(iterator.Current.IsRateLimited);
        Assert.Null(iterator.Current.RateLimitRetrySeconds);
        Assert.Equal("querying", iterator.Current.Phase);
        Assert.Equal(6, iterator.Current.Current);
        Assert.Equal(20, iterator.Current.Total);
        Assert.Equal(30.0, iterator.Current.Progress);

        cts.Cancel();
    }

    [Fact]
    public async Task Report_progress_preserves_phase_and_active_item()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        await iterator.MoveNextAsync(); // initial

        tracker.ReportStep("compatibility", "Checking mod", activeItem: "ServerMod1");
        await iterator.MoveNextAsync();

        tracker.ReportProgress(90.0);
        await iterator.MoveNextAsync();

        Assert.Equal("compatibility", iterator.Current.Phase);
        Assert.Equal("ServerMod1", iterator.Current.ActiveItem);
        Assert.Equal(90.0, iterator.Current.Progress);

        cts.Cancel();
    }

    [Fact]
    public async Task Start_new_run_increments_monotonic_run_id_and_resets_progress_state()
    {
        var tracker = new WebProgressTracker();
        using var cts = new CancellationTokenSource();
        var iterator = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);

        await iterator.MoveNextAsync();
        Assert.Equal(0, iterator.Current.RunId);

        tracker.ReportStep(
            "dependencies",
            "Finishing previous run",
            current: 10,
            total: 10,
            activeItem: "ModA",
            progress: 100.0
        );
        await iterator.MoveNextAsync();
        Assert.Equal(100.0, iterator.Current.Progress);

        var run1 = tracker.StartNewRun("validating", "Validating SPT installation...");
        await iterator.MoveNextAsync();
        Assert.Equal(1, run1);
        Assert.Equal(1, iterator.Current.RunId);
        Assert.Equal("validating", iterator.Current.Phase);
        Assert.Equal("Validating SPT installation...", iterator.Current.Text);
        Assert.Equal(0, iterator.Current.Progress);
        Assert.Null(iterator.Current.Current);
        Assert.Null(iterator.Current.Total);
        Assert.Null(iterator.Current.ActiveItem);
        Assert.False(iterator.Current.IsRateLimited);

        tracker.ReportProgress(55.0);
        await iterator.MoveNextAsync();
        Assert.Equal(1, iterator.Current.RunId);
        Assert.Equal(55.0, iterator.Current.Progress);

        var run2 = tracker.StartNewRun("updating", "Installing mod updates...");
        await iterator.MoveNextAsync();
        Assert.Equal(2, run2);
        Assert.Equal(2, iterator.Current.RunId);
        Assert.Equal("updating", iterator.Current.Phase);
        Assert.Equal(0, iterator.Current.Progress);

        cts.Cancel();
    }

    [Fact]
    public async Task Complete_run_marks_snapshot_completed_for_new_subscribers_until_next_run()
    {
        var tracker = new WebProgressTracker();
        tracker.StartNewRun("validating", "Validating SPT installation...");
        tracker.ReportStep("dependencies", "Scan complete", current: 5, total: 5, progress: 100.0);
        tracker.CompleteRun();

        using var cts = new CancellationTokenSource();
        var lateSubscriber = tracker.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await lateSubscriber.MoveNextAsync());
        Assert.Equal(1, lateSubscriber.Current.RunId);
        Assert.True(lateSubscriber.Current.IsCompleted);

        tracker.StartNewRun("updating", "Installing mod updates...");
        Assert.True(await lateSubscriber.MoveNextAsync());
        Assert.Equal(2, lateSubscriber.Current.RunId);
        Assert.False(lateSubscriber.Current.IsCompleted);
        Assert.Equal(0, lateSubscriber.Current.Progress);

        cts.Cancel();
    }
}
