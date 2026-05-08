using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class CleanupOperationBackgroundService : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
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

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var coordinator = scope.ServiceProvider.GetRequiredService<CleanupOperationCoordinator>();
                var processed = await coordinator.ProcessNextQueuedOperationAsync(stoppingToken);
                if (processed)
                {
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cleanup operation background worker failed");
            }

            try
            {
                await Task.Delay(IdleDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
