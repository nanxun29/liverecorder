namespace LiveRecorder.Infrastructure.Persistence;

/// <summary>
/// Thrown when a database operation is rejected because the circuit breaker is open.
/// This is a fast-fail — the request will not be retried.
/// </summary>
public sealed class DatabaseCircuitOpenException : InvalidOperationException
{
    public DatabaseCircuitOpenException(string message) : base(message)
    {
    }

    public DatabaseCircuitOpenException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
