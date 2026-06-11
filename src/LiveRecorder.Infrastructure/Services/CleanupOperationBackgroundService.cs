using LiveRecorder.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class CleanupOperationBackgroundService : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ErrorBaseDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ErrorMaxDelay = TimeSpan.FromMinutes(5);
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<CleanupOperationBackgroundService> _logger;

    public CleanupOperationBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<CleanupOperationBackgroundService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Startup: requeue interrupted operations
        try
        {
            using var startupScope = _serviceScopeFactory.CreateScope();
            var coordinator = startupScope.ServiceProvider.GetRequiredService<CleanupOperationCoordinator>();
            await coordinator.RequeueRunningOperationsAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to requeue interrupted cleanup operations at startup");
        }

        var consecutiveErrors = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Skip processing if the circuit is open — don't waste resources
                if (DatabaseCircuitBreaker.IsOpen)
                {
                    consecutiveErrors = await DelayWithBackoff(ErrorBaseDelay, ErrorMaxDelay, consecutiveErrors, stoppingToken);
                    continue;
                }

                using var scope = _serviceScopeFactory.CreateScope();
                var coordinator = scope.ServiceProvider.GetRequiredService<CleanupOperationCoordinator>();
                var processed = await coordinator.ProcessNextQueuedOperationAsync(stoppingToken);

                if (processed)
                {
                    consecutiveErrors = 0;
                    continue;
                }

                // No queued operations — idle delay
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
                        "Cleanup background worker: database error (#{ErrorCount}). Circuit state: Open={IsOpen}, Failures={Failures}",
                        consecutiveErrors + 1,
                        DatabaseCircuitBreaker.IsOpen,
                        DatabaseCircuitBreaker.ConsecutiveFailures);
                }
                else
                {
                    _logger.LogError(ex, "Cleanup operation background worker failed");
                }

                consecutiveErrors = await DelayWithBackoff(ErrorBaseDelay, ErrorMaxDelay, consecutiveErrors, stoppingToken);
            }
        }
    }

    private static async Task<int> DelayWithBackoff(
        TimeSpan baseDelay, TimeSpan maxDelay, int errorCount, CancellationToken cancellationToken)
    {
        errorCount++;
        // Exponential backoff: 5s, 10s, 20s, 40s, 80s, 160s, capping at 5min
        var factor = Math.Pow(2, Math.Min(errorCount - 1, 6));
        var delay = TimeSpan.FromMilliseconds(
            Math.Min(baseDelay.TotalMilliseconds * factor, maxDelay.TotalMilliseconds));

        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Swallow — loop will exit on next iteration
        }

        return errorCount;
    }
}
