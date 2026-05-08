using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Cleanup;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RetentionCleanupService
{
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly CleanupOperationCoordinator _cleanupOperationCoordinator;

    public RetentionCleanupService(
        ISystemSettingsService systemSettingsService,
        CleanupOperationCoordinator cleanupOperationCoordinator)
    {
        _systemSettingsService = systemSettingsService;
        _cleanupOperationCoordinator = cleanupOperationCoordinator;
    }

    public async Task<CleanupOperationDto?> TryEnqueueAsync(
        bool ignoreEnabledSetting = false,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableRetentionCleanup && !ignoreEnabledSetting)
        {
            return null;
        }

        return await _cleanupOperationCoordinator.EnqueueRetentionAsync(settings, cancellationToken);
    }
}
