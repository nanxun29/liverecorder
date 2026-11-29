using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

/// <summary>
/// Drains the <c>OperationJobs</c> queue. Long running work therefore never occupies a request
/// thread, and clients only ever see an immediate job handle they can poll and cancel.
/// </summary>
public sealed class OperationJobBackgroundService : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ErrorBaseDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ErrorMaxDelay = TimeSpan.FromMinutes(5);
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<OperationJobBackgroundService> _logger;

    public OperationJobBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<OperationJobBackgroundService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var startupScope = _serviceScopeFactory.CreateScope();
            var coordinator = startupScope.ServiceProvider.GetRequiredService<OperationJobCoordinator>();
            await coordinator.RecoverInterruptedOperationsAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to recover interrupted operation jobs at startup");
        }

        var consecutiveErrors = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (DatabaseCircuitBreaker.IsOpen)
                {
                    consecutiveErrors = await DelayWithBackoff(ErrorBaseDelay, ErrorMaxDelay, consecutiveErrors, stoppingToken);
                    continue;
                }

                using var scope = _serviceScopeFactory.CreateScope();
                var coordinator = scope.ServiceProvider.GetRequiredService<OperationJobCoordinator>();
                var processed = await coordinator.ProcessNextQueuedOperationAsync(stoppingToken);

                if (processed)
                {
                    consecutiveErrors = 0;
                    continue;
                }

                consecutiveErrors = 0;
                await Task.Delay(IdleDelay, stoppingToken);
            }
            catch (DatabaseCircuitOpenException)
            {
                consecutiveErrors = await DelayWithBackoff(ErrorBaseDelay, ErrorMaxDelay, consecutiveErrors, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var isDatabaseError = DatabaseCircuitBreaker.IsNonTransient(ex) ||
                                      ex is Npgsql.NpgsqlException ||
                                      ex is Microsoft.EntityFrameworkCore.DbUpdateException;

                if (isDatabaseError)
                {
                    DatabaseCircuitBreaker.RecordFailure();
                    _logger.LogWarning(ex,
                        "Operation job worker: database error (#{ErrorCount}). Circuit state: Open={IsOpen}, Failures={Failures}",
                        consecutiveErrors + 1,
                        DatabaseCircuitBreaker.IsOpen,
                        DatabaseCircuitBreaker.ConsecutiveFailures);
                }
                else
                {
                    _logger.LogError(ex, "Operation job background worker failed");
                }

                consecutiveErrors = await DelayWithBackoff(ErrorBaseDelay, ErrorMaxDelay, consecutiveErrors, stoppingToken);
            }
        }
    }

    private static async Task<int> DelayWithBackoff(
        TimeSpan baseDelay,
        TimeSpan maxDelay,
        int errorCount,
        CancellationToken cancellationToken)
    {
        errorCount++;
        var factor = Math.Pow(2, Math.Min(errorCount - 1, 6));
        var delay = TimeSpan.FromMilliseconds(
            Math.Min(baseDelay.TotalMilliseconds * factor, maxDelay.TotalMilliseconds));

        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }

        return errorCount;
    }
}
