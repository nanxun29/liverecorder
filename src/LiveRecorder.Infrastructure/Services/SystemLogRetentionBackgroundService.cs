using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class SystemLogRetentionBackgroundService : BackgroundService
{
    private const int BatchSize = 1000;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan FailureRetryDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CircuitOpenRetryDelay = TimeSpan.FromSeconds(30);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SystemLogRetentionBackgroundService> _logger;

    public SystemLogRetentionBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<SystemLogRetentionBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var nextDelay = Interval;

            if (DatabaseCircuitBreaker.IsOpen)
            {
                _logger.LogDebug("System log retention cleanup skipped: database circuit breaker is open.");
                nextDelay = CircuitOpenRetryDelay;
            }
            else
            {
                try
                {
                    var deleted = await DeleteExpiredLogsAsync(stoppingToken);
                    if (deleted > 0)
                    {
                        _logger.LogInformation("Deleted {LogCount} system log entries older than 90 days.", deleted);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (DatabaseCircuitOpenException)
                {
                    _logger.LogDebug("System log retention cleanup skipped: database circuit breaker opened.");
                    nextDelay = CircuitOpenRetryDelay;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "System log retention cleanup failed.");
                    nextDelay = FailureRetryDelay;
                }
            }

            try
            {
                await Task.Delay(nextDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task<int> DeleteExpiredLogsAsync(CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow.Subtract(Retention);
        var total = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var ids = await dbContext.SystemLogEntries
                .AsNoTracking()
                .Where(log => log.CreatedAt < cutoff)
                .OrderBy(static log => log.CreatedAt)
                .Select(static log => log.Id)
                .Take(BatchSize)
                .ToArrayAsync(cancellationToken);
            if (ids.Length == 0)
            {
                return total;
            }

            total += await dbContext.SystemLogEntries
                .Where(log => ids.Contains(log.Id))
                .ExecuteDeleteAsync(cancellationToken);
            if (ids.Length < BatchSize)
            {
                return total;
            }
        }

        return total;
    }
}
