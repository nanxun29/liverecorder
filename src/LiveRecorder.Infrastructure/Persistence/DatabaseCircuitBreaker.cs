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
    private static bool _halfOpenProbeInFlight;

    /// <summary>Whether the circuit is currently open (failing fast).</summary>
    public static bool IsOpen
    {
        get
        {
            lock (Lock)
            {
                if (_halfOpenProbeInFlight)
                {
                    return true;
                }

                if (_consecutiveFailures < FailureThreshold)
                {
                    return false;
                }

                if (DateTimeOffset.UtcNow - _openedAt > BreakDuration)
                {
                    // Transition to half-open: drop just below threshold to permit a probe
                    _consecutiveFailures = FailureThreshold - 1;
                    return false;
                }

                return true;
            }
        }
    }

    public static int ConsecutiveFailures
    {
        get
        {
            lock (Lock)
            {
                return _consecutiveFailures;
            }
        }
    }

    public static DateTimeOffset OpenedAt
    {
        get
        {
            lock (Lock)
            {
                return _openedAt;
            }
        }
    }

    /// <summary>
    /// Attempts to acquire permission to execute a database operation.
    /// When the circuit is half-open, only a single concurrent probe is permitted.
    /// </summary>
    public static bool TryAcquireExecutionPermit(out bool isHalfOpenProbe)
    {
        lock (Lock)
        {
            if (_halfOpenProbeInFlight)
            {
                isHalfOpenProbe = false;
                return false;
            }

            if (_consecutiveFailures < FailureThreshold)
            {
                isHalfOpenProbe = false;
                return true;
            }

            if (DateTimeOffset.UtcNow - _openedAt > BreakDuration)
            {
                _halfOpenProbeInFlight = true;
                isHalfOpenProbe = true;
                return true;
            }

            isHalfOpenProbe = false;
            return false;
        }
    }

    /// <summary>Releases a half-open probe slot if the probe ended without tripping or succeeding.</summary>
    public static void ReleaseHalfOpenProbe()
    {
        lock (Lock)
        {
            _halfOpenProbeInFlight = false;
        }
    }

    /// <summary>Record a successful database operation.</summary>
    public static void RecordSuccess()
    {
        lock (Lock)
        {
            _consecutiveFailures = 0;
            _halfOpenProbeInFlight = false;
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

            // When an explicit exception is supplied, only connectivity/resource
            // faults may trip the global circuit breaker. Client cancellations,
            // constraint violations (22xxx/23xxx), and concurrency conflicts must not.
            if (exception is not null && !ShouldTripCircuit(exception))
            {
                _halfOpenProbeInFlight = false;
                return;
            }

            var wasHalfOpenProbe = _halfOpenProbeInFlight;
            _halfOpenProbeInFlight = false;

            var now = DateTimeOffset.UtcNow;
            if (wasHalfOpenProbe)
            {
                _consecutiveFailures = FailureThreshold;
                _openedAt = now;
                return;
            }

            if (_consecutiveFailures >= FailureThreshold && now - _openedAt <= BreakDuration)
            {
                return;
            }

            _consecutiveFailures = Math.Min(_consecutiveFailures + 1, FailureThreshold);
            if (_consecutiveFailures >= FailureThreshold)
            {
                _openedAt = now;
            }
        }
    }

    /// <summary>
    /// Determines whether an exception represents a database connectivity or
    /// resource outage that should trip the global circuit breaker.
    /// </summary>
    public static bool ShouldTripCircuit(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        var current = exception;
        while (current is not null)
        {
            if (current is DatabaseCircuitOpenException or OperationCanceledException or Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
            {
                return false;
            }

            if (current is Npgsql.PostgresException pgEx)
            {
                var sqlState = pgEx.SqlState;
                if (string.IsNullOrEmpty(sqlState) || sqlState.Length < 2)
                {
                    return false;
                }

                // Class 08: Connection Exception
                // Class 28: Invalid Authorization Specification
                // Class 3D: Invalid Catalog Name
                // Class 53: Insufficient Resources (disk_full, out_of_memory, too_many_connections)
                // Class 57: Operator Intervention (admin_shutdown, crash_shutdown, cannot_connect_now)
                // Class 58: System Error (io_error)
                return sqlState.StartsWith("08", StringComparison.Ordinal) ||
                       sqlState.StartsWith("28", StringComparison.Ordinal) ||
                       sqlState.StartsWith("3D", StringComparison.Ordinal) ||
                       sqlState.StartsWith("53", StringComparison.Ordinal) ||
                       sqlState.StartsWith("57", StringComparison.Ordinal) ||
                       sqlState.StartsWith("58", StringComparison.Ordinal);
            }

            if (current is Npgsql.NpgsqlException or TimeoutException or System.Net.Sockets.SocketException)
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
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
