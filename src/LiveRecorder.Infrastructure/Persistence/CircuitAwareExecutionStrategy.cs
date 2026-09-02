using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql.EntityFrameworkCore.PostgreSQL;

namespace LiveRecorder.Infrastructure.Persistence;

/// <summary>
/// Custom EF Core execution strategy that integrates with <see cref="DatabaseCircuitBreaker"/>.
///
/// When the circuit is open, operations fail immediately without retrying.
/// When a non-transient error occurs (e.g. disk_full), the operation does not retry.
/// After each failure, the circuit is recorded, and after each success, the circuit is reset.
/// </summary>
public sealed class CircuitAwareExecutionStrategy : NpgsqlRetryingExecutionStrategy
{
    private static readonly TimeSpan DefaultMaxRetryDelay = TimeSpan.FromSeconds(15);

    public CircuitAwareExecutionStrategy(
        ExecutionStrategyDependencies dependencies,
        int maxRetryCount,
        TimeSpan maxRetryDelay)
        : base(dependencies, maxRetryCount, maxRetryDelay, errorCodesToAdd: null)
    {
    }

    public CircuitAwareExecutionStrategy(
        ExecutionStrategyDependencies dependencies,
        int maxRetryCount,
        TimeSpan maxRetryDelay,
        ICollection<string>? errorCodesToAdd)
        : base(dependencies, maxRetryCount, maxRetryDelay, errorCodesToAdd)
    {
    }

    protected override bool ShouldRetryOn(Exception? exception)
    {
        // Fast-fail: circuit is open
        if (DatabaseCircuitBreaker.IsOpen)
        {
            return false;
        }

        // Fast-fail: non-transient errors (disk_full, out_of_memory, etc.)
        if (DatabaseCircuitBreaker.IsNonTransient(exception))
        {
            return false;
        }

        // Delegate to default Npgsql retry logic for transient errors
        return base.ShouldRetryOn(exception);
    }

    protected override void OnFirstExecution()
    {
        // If circuit is open, throw immediately before even attempting
        if (DatabaseCircuitBreaker.IsOpen)
        {
            throw new DatabaseCircuitOpenException(
                $"Database circuit breaker is open. Consecutive failures: {DatabaseCircuitBreaker.ConsecutiveFailures}. " +
                $"Circuit opened at: {DatabaseCircuitBreaker.OpenedAt:O}.");
        }

        base.OnFirstExecution();
    }

    public override TResult Execute<TState, TResult>(
        TState state,
        Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        try
        {
            var result = base.Execute(state, operation, verifySucceeded);
            DatabaseCircuitBreaker.RecordSuccess();
            return result;
        }
        catch (Exception ex)
        {
            DatabaseCircuitBreaker.RecordFailure(ex);
            throw;
        }
    }

    public override async Task<TResult> ExecuteAsync<TState, TResult>(
        TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await base.ExecuteAsync(state, operation, verifySucceeded, cancellationToken)
                .ConfigureAwait(false);
            DatabaseCircuitBreaker.RecordSuccess();
            return result;
        }
        catch (Exception ex)
        {
            DatabaseCircuitBreaker.RecordFailure(ex);
            throw;
        }
    }
}
