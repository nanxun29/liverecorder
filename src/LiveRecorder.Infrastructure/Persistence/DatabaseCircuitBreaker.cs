using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Persistence;

/// <summary>
/// Thread-safe static circuit breaker for database operations.
/// When the database becomes unavailable (e.g. disk full), this prevents
/// every API request from wasting 45 seconds on doomed retries.
/// </summary>
public static class DatabaseCircuitBreaker
{
    private static readonly object Lock = new();

    /// <summary>Consecutive failures before the circuit opens.</summary>
    private const int FailureThreshold = 5;

    /// <summary>How long the circuit stays open before allowing a probe.</summary>
    private static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(30);

    /// <summary>Npgsql error codes that are NOT transient — retrying is futile.</summary>
    private static readonly HashSet<string> NonTransientCodes = new(StringComparer.Ordinal)
    {
        "53100", // disk_full
        "53200", // out_of_memory
        "53300", // too_many_connections
        "08006", // connection_failure (persistent)
        "57P03", // cannot_connect_now
        "42601", // syntax_error (bug, not transient)
        "42501", // insufficient_privilege
        "3D000", // invalid_catalog_name
        "28P01", // invalid_password
    };

    private static int _consecutiveFailures;
    private static DateTimeOffset _openedAt = DateTimeOffset.MinValue;

    /// <summary>Whether the circuit is currently open (failing fast).</summary>
    public static bool IsOpen
    {
        get
        {
            if (_consecutiveFailures < FailureThreshold)
            {
                return false;
            }

            if (DateTimeOffset.UtcNow - _openedAt > BreakDuration)
            {
                // Transition to half-open: allow one probe
                lock (Lock)
                {
                    if (_consecutiveFailures >= FailureThreshold &&
                        DateTimeOffset.UtcNow - _openedAt > BreakDuration)
                    {
                        // Reset to just below threshold so the next call probes
                        _consecutiveFailures = FailureThreshold - 1;
                    }
                }

                return false;
            }

            return true;
        }
    }

    public static int ConsecutiveFailures => Volatile.Read(ref _consecutiveFailures);

    public static DateTimeOffset OpenedAt => _openedAt;

    /// <summary>Record a successful database operation.</summary>
    public static void RecordSuccess()
    {
        lock (Lock)
        {
            _consecutiveFailures = 0;
        }
    }

    /// <summary>Record a failed database operation.</summary>
    public static void RecordFailure(Exception? exception = null)
    {
        lock (Lock)
        {
            // Rejected requests are not new database failures. Counting them
            // causes the failure counter and logs to grow without bound.
            if (exception is DatabaseCircuitOpenException)
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            if (_consecutiveFailures >= FailureThreshold && now - _openedAt <= BreakDuration)
            {
                return;
            }

            _consecutiveFailures++;
            if (_consecutiveFailures >= FailureThreshold)
            {
                _openedAt = now;
            }
        }
    }

    /// <summary>
    /// Check whether a given exception is a non-transient database error
    /// that should NOT be retried. Returns true if retrying would be futile.
    /// </summary>
    public static bool IsNonTransient(Exception? ex)
    {
        while (ex is not null)
        {
            if (ex is Npgsql.NpgsqlException npgEx && npgEx.SqlState is { Length: 5 } state)
            {
                return NonTransientCodes.Contains(state);
            }

            ex = ex.InnerException;
        }

        return false;
    }

    /// <summary>Log the current circuit state.</summary>
    public static void LogState(ILogger logger)
    {
        logger.LogInformation(
            "DatabaseCircuitBreaker state: Open={IsOpen}, ConsecutiveFailures={Failures}, OpenedAt={OpenedAt}",
            IsOpen,
            ConsecutiveFailures,
            OpenedAt == DateTimeOffset.MinValue ? "never" : OpenedAt.ToString("O"));
    }
}
