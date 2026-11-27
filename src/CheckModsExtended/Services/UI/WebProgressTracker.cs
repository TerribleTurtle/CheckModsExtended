using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Services.UI;

/// <summary>
/// Implementation of <see cref="IWebProgressTracker"/>.
/// </summary>
public sealed class WebProgressTracker : IWebProgressTracker
{
    private string _currentText = string.Empty;
    private double? _currentProgress = 0;
    private string? _currentPhase;
    private int? _currentStep;
    private int? _totalSteps;
    private string? _activeItem;
    private bool _isRateLimited;
    private int? _rateLimitRetrySeconds;
    private long _runId;
    private bool _isCompleted;
    private readonly object _lock = new object();

    private readonly List<Channel<ScanProgress>> _subscribers = new();

    /// <inheritdoc />
    public long StartNewRun(string phase, string text)
    {
        lock (_lock)
        {
            _runId++;
            _isCompleted = false;
            _currentPhase = phase;
            _currentText = text;
            _currentProgress = 0;
            _currentStep = null;
            _totalSteps = null;
            _activeItem = null;
            _isRateLimited = false;
            _rateLimitRetrySeconds = null;
            BroadcastUnlocked(CreateStateSnapshot());
            return _runId;
        }
    }

    /// <inheritdoc />
    public void CompleteRun()
    {
        lock (_lock)
        {
            _isCompleted = true;
        }
    }

    /// <inheritdoc />
    public void ReportStatus(string text)
    {
        lock (_lock)
        {
            _currentText = text;
            // Deliberately do NOT reset _currentProgress to 0 so we don't cause UI flashes
            _isRateLimited = false;
            _rateLimitRetrySeconds = null;
            BroadcastUnlocked(CreateStateSnapshot());
        }
    }

    /// <inheritdoc />
    public void ReportProgress(double progress)
    {
        lock (_lock)
        {
            _currentProgress = progress;
            BroadcastUnlocked(CreateStateSnapshot());
        }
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
        lock (_lock)
        {
            _currentPhase = phase;
            _currentText = text;
            _currentStep = current;
            _totalSteps = total;
            _activeItem = activeItem;
            _isRateLimited = false;
            _rateLimitRetrySeconds = null;

            if (progress.HasValue)
            {
                _currentProgress = progress.Value;
            }
            else if (current.HasValue && total.HasValue && total.Value > 0)
            {
                _currentProgress = (current.Value * 100.0) / total.Value;
            }

            BroadcastUnlocked(CreateStateSnapshot());
        }
    }

    /// <inheritdoc />
    public void ReportRateLimit(int retrySeconds, string text)
    {
        lock (_lock)
        {
            _isRateLimited = true;
            _rateLimitRetrySeconds = retrySeconds;
            _currentText = text;
            BroadcastUnlocked(CreateStateSnapshot());
        }
    }

    private ScanProgress CreateStateSnapshot()
    {
        return new ScanProgress(
            _currentText,
            _currentProgress,
            _currentPhase,
            _currentStep,
            _totalSteps,
            _activeItem,
            _isRateLimited,
            _rateLimitRetrySeconds,
            _runId,
            _isCompleted
        );
    }

    private void BroadcastUnlocked(ScanProgress state)
    {
        foreach (var channel in _subscribers)
        {
            channel.Writer.TryWrite(state);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ScanProgress> SubscribeAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        var channel = Channel.CreateBounded<ScanProgress>(
            new BoundedChannelOptions(100)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            }
        );

        lock (_lock)
        {
            _subscribers.Add(channel);
            // Send the current state immediately upon subscription
            channel.Writer.TryWrite(CreateStateSnapshot());
        }

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return item;
            }
        }
        finally
        {
            lock (_lock)
            {
                _subscribers.Remove(channel);
            }

            channel.Writer.TryComplete();
        }
    }
}
