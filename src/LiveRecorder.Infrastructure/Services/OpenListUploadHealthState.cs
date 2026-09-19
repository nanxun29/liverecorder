namespace LiveRecorder.Infrastructure.Services;

public enum OpenListQueueHealthStatus
{
    Healthy,
    RateLimited,
    AuthenticationBlocked,
    Disabled
}

public sealed record OpenListQueueHealthSnapshot(
    OpenListQueueHealthStatus Status,
    string? Reason,
    DateTimeOffset? RetryAt,
    DateTimeOffset? LastErrorAt)
{
    public bool IsPaused => Status != OpenListQueueHealthStatus.Healthy;

    public DateTimeOffset? LastWorkerIterationAt { get; init; }

    public DateTimeOffset? LastRecoveryAt { get; init; }

    public int LastRecoveredCount { get; init; }

    public string? LastWorkerError { get; init; }

    public string? LastRecoveryError { get; init; }
}

/// <summary>
/// Process-wide OpenList availability guard. Upload jobs are persisted in the database,
/// while provider-wide authentication/rate-limit failures are deliberately kept out of
/// individual retry budgets.
/// </summary>
public sealed class OpenListUploadHealthState
{
    private static readonly TimeSpan DefaultRateLimitDelay = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaximumRateLimitDelay = TimeSpan.FromHours(1);
    private readonly object _gate = new();
    private OpenListQueueHealthStatus _status = OpenListQueueHealthStatus.Healthy;
    private string? _reason;
    private DateTimeOffset? _retryAt;
    private DateTimeOffset? _lastErrorAt;
    private int _consecutiveRateLimits;
    private DateTimeOffset? _lastWorkerIterationAt;
    private DateTimeOffset? _lastRecoveryAt;
    private int _lastRecoveredCount;
    private string? _lastWorkerError;
    private string? _lastRecoveryError;

    public OpenListQueueHealthSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new OpenListQueueHealthSnapshot(_status, _reason, _retryAt, _lastErrorAt)
            {
                LastWorkerIterationAt = _lastWorkerIterationAt,
                LastRecoveryAt = _lastRecoveryAt,
                LastRecoveredCount = _lastRecoveredCount,
                LastWorkerError = _lastWorkerError,
                LastRecoveryError = _lastRecoveryError
            };
        }
    }

    public void MarkWorkerIteration(DateTimeOffset occurredAt)
    {
        lock (_gate)
        {
            _lastWorkerIterationAt = occurredAt;
            _lastWorkerError = null;
        }
    }

    public void MarkRecovery(DateTimeOffset occurredAt, int recoveredCount)
    {
        lock (_gate)
        {
            _lastRecoveryAt = occurredAt;
            _lastRecoveredCount = Math.Max(0, recoveredCount);
            _lastRecoveryError = null;
        }
    }

    public void MarkWorkerError(DateTimeOffset occurredAt, string error)
    {
        lock (_gate)
        {
            _lastWorkerIterationAt = occurredAt;
            _lastWorkerError = string.IsNullOrWhiteSpace(error) ? null : error.Trim();
        }
    }

    public void MarkRecoveryError(DateTimeOffset occurredAt, string error)
    {
        lock (_gate)
        {
            _lastRecoveryAt = occurredAt;
            _lastRecoveryError = string.IsNullOrWhiteSpace(error) ? null : error.Trim();
        }
    }

    public bool CanProcess(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _status switch
            {
                OpenListQueueHealthStatus.Healthy => true,
                OpenListQueueHealthStatus.RateLimited => _retryAt.HasValue && _retryAt <= now,
                _ => false
            };
        }
    }

    public void MarkHealthy()
    {
        lock (_gate)
        {
            _status = OpenListQueueHealthStatus.Healthy;
            _reason = null;
            _retryAt = null;
            _lastErrorAt = null;
            _consecutiveRateLimits = 0;
        }
    }

    public void MarkEnabled()
    {
        lock (_gate)
        {
            if (_status == OpenListQueueHealthStatus.Disabled)
            {
                _status = OpenListQueueHealthStatus.Healthy;
                _reason = null;
                _retryAt = null;
            }
        }
    }

    public void MarkDisabled(string reason)
    {
        lock (_gate)
        {
            _status = OpenListQueueHealthStatus.Disabled;
            _reason = reason;
            _retryAt = null;
        }
    }

    public void MarkProviderFailure(OpenListApiException exception, DateTimeOffset now)
    {
        lock (_gate)
        {
            _lastErrorAt = now;
            _reason = exception.Message;
            if (exception.IsRateLimited)
            {
                _consecutiveRateLimits++;
                var multiplier = Math.Pow(2, Math.Clamp(_consecutiveRateLimits - 1, 0, 2));
                var calculated = TimeSpan.FromTicks((long)(DefaultRateLimitDelay.Ticks * multiplier));
                var delay = exception.RetryAfter.GetValueOrDefault(calculated);
                if (delay <= TimeSpan.Zero)
                {
                    delay = DefaultRateLimitDelay;
                }

                if (delay > MaximumRateLimitDelay)
                {
                    delay = MaximumRateLimitDelay;
                }

                _status = OpenListQueueHealthStatus.RateLimited;
                _retryAt = now.Add(delay);
                return;
            }

            if (exception.IsAuthenticationFailure)
            {
                _status = OpenListQueueHealthStatus.AuthenticationBlocked;
                _retryAt = null;
            }
        }
    }
}
