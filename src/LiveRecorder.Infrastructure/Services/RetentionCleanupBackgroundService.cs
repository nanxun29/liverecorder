using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RetentionCleanupBackgroundService : BackgroundService
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(24);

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
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var settingsService = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
                var cleanupService = scope.ServiceProvider.GetRequiredService<RetentionCleanupService>();
                var settings = await settingsService.GetAsync(stoppingToken);

                if (settings.EnableRetentionCleanup)
                {
                    await cleanupService.RunAsync(ignoreEnabledSetting: false, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Retention cleanup background task failed");

                try
                {
                    using var scope = _serviceScopeFactory.CreateScope();
                    var logService = scope.ServiceProvider.GetRequiredService<ISystemLogService>();
                    await logService.WriteAsync(
                        SystemLogLevel.Error,
                        "Retention",
                        "Retention cleanup background task failed.",
                        ex.ToString(),
                        cancellationToken: CancellationToken.None);
                }
                catch (Exception logEx)
                {
                    _logger.LogWarning(logEx, "Failed to persist retention cleanup background error log");
                }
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
