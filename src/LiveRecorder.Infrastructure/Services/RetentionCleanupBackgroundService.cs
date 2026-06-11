using LiveRecorder.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RetentionCleanupBackgroundService : BackgroundService
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan ErrorBaseDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ErrorMaxDelay = TimeSpan.FromMinutes(5);
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<RetentionCleanupBackgroundService> _logger;

    public RetentionCleanupBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<RetentionCleanupBackgroundService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var consecutiveErrors = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Skip if circuit is already open
                if (DatabaseCircuitBreaker.IsOpen)
                {
                    _logger.LogDebug("Retention cleanup skipped: database circuit breaker is open");
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                    continue;
                }

                using var scope = _serviceScopeFactory.CreateScope();
                var cleanupService = scope.ServiceProvider.GetRequiredService<RetentionCleanupService>();
                await cleanupService.TryEnqueueAsync(ignoreEnabledSetting: false, cancellationToken: stoppingToken);

                consecutiveErrors = 0;
            }
            catch (DatabaseCircuitOpenException)
            {
                // Silent — circuit is already logged
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                continue;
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

                consecutiveErrors++;
                var delay = TimeSpan.FromMilliseconds(
                    Math.Min(ErrorBaseDelay.TotalMilliseconds * Math.Pow(2, Math.Min(consecutiveErrors - 1, 6)),
                             ErrorMaxDelay.TotalMilliseconds));

                if (isDatabaseError)
                {
                    DatabaseCircuitBreaker.RecordFailure();
                    _logger.LogWarning(ex,
                        "Retention cleanup: database error (#{ErrorCount}). Circuit: Open={IsOpen}, Failures={Failures}",
                        consecutiveErrors,
                        DatabaseCircuitBreaker.IsOpen,
                        DatabaseCircuitBreaker.ConsecutiveFailures);
                }
                else
                {
                    _logger.LogError(ex, "Retention cleanup background task failed");
                }

                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            try
            {
                await Task.Delay(CleanupInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
