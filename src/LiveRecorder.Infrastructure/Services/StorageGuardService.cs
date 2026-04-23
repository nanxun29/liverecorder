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
            return new StorageGuardResult(false, true, ResolveOutputRoot(settings.OutputRoot), long.MaxValue, 0, "Storage guard is disabled.");
        }

        var checkedPath = ResolveOutputRoot(settings.OutputRoot);
        var thresholdBytes = Math.Max(0, freeSpaceThresholdMegabytes) * Megabyte;
        var requiredBytes = thresholdBytes + Math.Max(0, additionalRequiredBytes);

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(checkedPath) ?? checkedPath);
            var availableBytes = drive.AvailableFreeSpace;
            var hasEnoughSpace = availableBytes >= requiredBytes;
            var message = hasEnoughSpace
                ? $"Storage is available. free={FormatBytes(availableBytes)}, required={FormatBytes(requiredBytes)}, path={checkedPath}"
                : $"Storage is below threshold. free={FormatBytes(availableBytes)}, required={FormatBytes(requiredBytes)}, path={checkedPath}";

            return new StorageGuardResult(true, hasEnoughSpace, checkedPath, availableBytes, requiredBytes, message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Storage guard failed to inspect output root {OutputRoot}", checkedPath);
            return new StorageGuardResult(true, false, checkedPath, 0, requiredBytes, $"Unable to inspect storage path {checkedPath}: {ex.Message}");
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

