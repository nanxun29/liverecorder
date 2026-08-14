using LiveRecorder.Application.Abstractions.Storage;
using LiveRecorder.Application.Models.Settings;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class StorageGuardService : IStorageGuardService
{
    private const long Megabyte = 1024L * 1024L;
    private readonly ILogger<StorageGuardService> _logger;
    private readonly IStorageCapacityProvider _capacityProvider;

    public StorageGuardService(
        ILogger<StorageGuardService> logger,
        IStorageCapacityProvider capacityProvider)
    {
        _logger = logger;
        _capacityProvider = capacityProvider;
    }

    public StorageGuardResult CheckCanStartOrResume(SystemSettingsDto settings, long additionalRequiredBytes = 0) =>
        Check(
            settings,
            Math.Max(settings.PauseRecordingWhenFreeSpaceBelowMegabytes, settings.ResumeRecordingWhenFreeSpaceAboveMegabytes),
            additionalRequiredBytes);

    public StorageGuardResult CheckShouldPause(SystemSettingsDto settings) =>
        Check(settings, settings.PauseRecordingWhenFreeSpaceBelowMegabytes, additionalRequiredBytes: 0);

    public StorageGuardResult CheckCanFinalize(SystemSettingsDto settings, long estimatedTemporaryBytes) =>
        Check(settings, settings.PauseRecordingWhenFreeSpaceBelowMegabytes, Math.Max(0, estimatedTemporaryBytes));

    private StorageGuardResult Check(SystemSettingsDto settings, int freeSpaceThresholdMegabytes, long additionalRequiredBytes)
    {
        var isEnabled = settings.EnableStorageGuard;
        var pauseThresholdBytes = isEnabled
            ? Math.Max(0, settings.PauseRecordingWhenFreeSpaceBelowMegabytes) * Megabyte
            : 0;
        var resumeThresholdBytes = isEnabled
            ? Math.Max(settings.PauseRecordingWhenFreeSpaceBelowMegabytes, settings.ResumeRecordingWhenFreeSpaceAboveMegabytes) * Megabyte
            : 0;
        var thresholdBytes = isEnabled ? Math.Max(0, freeSpaceThresholdMegabytes) * Megabyte : 0;
        var requiredBytes = thresholdBytes + (isEnabled ? Math.Max(0, additionalRequiredBytes) : 0);
        var greenThreshold = Math.Clamp(settings.StorageGreenThresholdPercent, 10, 90);
        var redThreshold = Math.Clamp(settings.StorageRedThresholdPercent, 5, greenThreshold - 5);
        var checkedPath = settings.OutputRoot?.Trim() ?? string.Empty;

        try
        {
            checkedPath = ResolveOutputRoot(settings.OutputRoot ?? string.Empty);
            var capacity = _capacityProvider.GetCapacity(checkedPath);
            var availableBytes = capacity.AvailableBytes;
            var totalBytes = capacity.TotalBytes;
            var usedBytes = Math.Max(0, totalBytes - availableBytes);
            var usagePercent = totalBytes > 0 ? (double)usedBytes / totalBytes * 100.0 : 0;
            var freePercent = totalBytes > 0 ? (double)availableBytes / totalBytes * 100.0 : 0;

            StorageTier tier;
            if (freePercent < redThreshold || availableBytes < pauseThresholdBytes)
            {
                tier = StorageTier.Red;
            }
            else if (freePercent >= greenThreshold && availableBytes >= resumeThresholdBytes)
            {
                tier = StorageTier.Green;
            }
            else
            {
                tier = StorageTier.Yellow;
            }

            var hasEnoughSpace = !isEnabled || availableBytes >= requiredBytes;
            var message = !isEnabled
                ? $"存储保护已关闭。可用={FormatBytes(availableBytes)}（{freePercent:F1}%），路径={checkedPath}"
                : tier switch
            {
                StorageTier.Green => $"存储空间正常。可用={FormatBytes(availableBytes)}（{freePercent:F1}%），本次需要={FormatBytes(requiredBytes)}，路径={checkedPath}",
                StorageTier.Yellow => $"存储空间偏低。可用={FormatBytes(availableBytes)}（{freePercent:F1}%），本次需要={FormatBytes(requiredBytes)}，路径={checkedPath}。暂停新录制，已有录制继续。",
                StorageTier.Red => $"存储空间严重不足。可用={FormatBytes(availableBytes)}（{freePercent:F1}%），本次需要={FormatBytes(requiredBytes)}，路径={checkedPath}。暂停录制；空间足够保留安全余量时仍允许 MP4 收尾，上传继续。",
                _ => hasEnoughSpace
                    ? $"存储空间可用。可用={FormatBytes(availableBytes)}，本次需要={FormatBytes(requiredBytes)}，路径={checkedPath}"
                    : $"存储空间低于阈值。可用={FormatBytes(availableBytes)}，本次需要={FormatBytes(requiredBytes)}，路径={checkedPath}"
            };

            return new StorageGuardResult(isEnabled, hasEnoughSpace, checkedPath, availableBytes, requiredBytes, message)
            {
                IsAvailable = totalBytes > 0,
                VolumeRoot = capacity.VolumeRoot,
                Tier = tier,
                TotalBytes = totalBytes,
                UsedBytes = usedBytes,
                UsagePercent = Math.Round(Math.Clamp(usagePercent, 0, 100), 1),
                FreePercent = Math.Round(Math.Clamp(freePercent, 0, 100), 1),
                GreenThresholdPercent = greenThreshold,
                RedThresholdPercent = redThreshold
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Storage guard failed to inspect output root {OutputRoot}", checkedPath);
            return new StorageGuardResult(isEnabled, !isEnabled, checkedPath, 0, requiredBytes, $"无法检查存储路径 {checkedPath}：{ex.Message}")
            {
                IsAvailable = false,
                Tier = StorageTier.Red,
                UsagePercent = 0,
                FreePercent = 0,
                GreenThresholdPercent = greenThreshold,
                RedThresholdPercent = redThreshold
            };
        }
    }

    private static string ResolveOutputRoot(string outputRoot)
    {
        var root = string.IsNullOrWhiteSpace(outputRoot) ? "records" : outputRoot.Trim();
        var resolved = Path.IsPathRooted(root)
            ? root
            : Path.GetFullPath(root, AppContext.BaseDirectory);
        return Path.GetFullPath(resolved);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes == long.MaxValue)
        {
            return "unlimited";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = Math.Max(0, bytes);
        var unitIndex = 0;
        var display = (double)value;
        while (display >= 1024 && unitIndex < units.Length - 1)
        {
            display /= 1024;
            unitIndex++;
        }

        return $"{display:0.##} {units[unitIndex]}";
    }
}
