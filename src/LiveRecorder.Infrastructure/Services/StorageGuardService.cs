using LiveRecorder.Application.Abstractions.Storage;
using LiveRecorder.Application.Models.Settings;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class StorageGuardService : IStorageGuardService
{
    private const long Megabyte = 1024L * 1024L;
    private readonly ILogger<StorageGuardService> _logger;

    public StorageGuardService(ILogger<StorageGuardService> logger)
    {
        _logger = logger;
    }

    public StorageGuardResult CheckCanStartOrResume(SystemSettingsDto settings, long additionalRequiredBytes = 0) =>
        Check(settings, Math.Max(settings.PauseRecordingWhenFreeSpaceBelowMegabytes, settings.ResumeRecordingWhenFreeSpaceAboveMegabytes), additionalRequiredBytes);

    public StorageGuardResult CheckShouldPause(SystemSettingsDto settings) =>
        Check(settings, settings.PauseRecordingWhenFreeSpaceBelowMegabytes, additionalRequiredBytes: 0);

    private StorageGuardResult Check(SystemSettingsDto settings, int freeSpaceThresholdMegabytes, long additionalRequiredBytes)
    {
        if (!settings.EnableStorageGuard)
        {
            return new StorageGuardResult(false, true, ResolveOutputRoot(settings.OutputRoot), long.MaxValue, 0, "Storage guard is disabled.")
            {
                Tier = StorageTier.Green,
                UsagePercent = 0
            };
        }

        var checkedPath = ResolveOutputRoot(settings.OutputRoot);
        var thresholdBytes = Math.Max(0, freeSpaceThresholdMegabytes) * Megabyte;
        var requiredBytes = thresholdBytes + Math.Max(0, additionalRequiredBytes);

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(checkedPath) ?? checkedPath);
            var availableBytes = drive.AvailableFreeSpace;
            var totalBytes = drive.TotalSize;
            var usedBytes = Math.Max(0, totalBytes - availableBytes);
            var usagePercent = totalBytes > 0 ? (double)usedBytes / totalBytes * 100.0 : 0;
            var freePercent = 100.0 - usagePercent;

            // Determine tier using configurable thresholds
            var greenThreshold = Math.Clamp(settings.StorageGreenThresholdPercent, 5, 90);
            var redThreshold = Math.Clamp(settings.StorageRedThresholdPercent, 1, greenThreshold - 1);

            StorageTier tier;
            if (freePercent >= greenThreshold)
            {
                tier = StorageTier.Green;
            }
            else if (freePercent >= redThreshold)
            {
                tier = StorageTier.Yellow;
            }
            else
            {
                tier = StorageTier.Red;
            }

            var hasEnoughSpace = availableBytes >= requiredBytes;
            var message = tier switch
            {
                StorageTier.Green => $"Storage is healthy. free={FormatBytes(availableBytes)} ({freePercent:F1}%), required={FormatBytes(requiredBytes)}, path={checkedPath}",
                StorageTier.Yellow => $"Storage is low. free={FormatBytes(availableBytes)} ({freePercent:F1}%), required={FormatBytes(requiredBytes)}, path={checkedPath}. New recordings paused, existing recordings continue.",
                StorageTier.Red => $"Storage is critically low. free={FormatBytes(availableBytes)} ({freePercent:F1}%), required={FormatBytes(requiredBytes)}, path={checkedPath}. All recordings paused, uploads continue.",
                _ => hasEnoughSpace
                    ? $"Storage is available. free={FormatBytes(availableBytes)}, required={FormatBytes(requiredBytes)}, path={checkedPath}"
                    : $"Storage is below threshold. free={FormatBytes(availableBytes)}, required={FormatBytes(requiredBytes)}, path={checkedPath}"
            };

            return new StorageGuardResult(true, hasEnoughSpace, checkedPath, availableBytes, requiredBytes, message)
            {
                Tier = tier,
                UsagePercent = Math.Round(usagePercent, 1)
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Storage guard failed to inspect output root {OutputRoot}", checkedPath);
            return new StorageGuardResult(true, false, checkedPath, 0, requiredBytes, $"Unable to inspect storage path {checkedPath}: {ex.Message}")
            {
                Tier = StorageTier.Red,
                UsagePercent = 0
            };
        }
    }

    private static string ResolveOutputRoot(string outputRoot)
    {
        var root = string.IsNullOrWhiteSpace(outputRoot) ? "records" : outputRoot.Trim();
        return Path.IsPathRooted(root)
            ? root
            : Path.GetFullPath(root, AppContext.BaseDirectory);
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
