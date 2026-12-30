using LiveRecorder.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class ArtifactGarbageCollectorBackgroundService : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(10);
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<ArtifactGarbageCollectorBackgroundService> _logger;

    public ArtifactGarbageCollectorBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<ArtifactGarbageCollectorBackgroundService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!DatabaseCircuitBreaker.IsOpen)
                {
                    using var scope = _serviceScopeFactory.CreateScope();
                    var gc = scope.ServiceProvider.GetRequiredService<ArtifactGarbageCollectorService>();
                    await gc.RunSafeCleanupAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (DatabaseCircuitOpenException)
            {
                // Skip this cycle when DB is unavailable.
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Periodic artifact garbage collection failed.");
            }

            try
            {
                await Task.Delay(SweepInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
