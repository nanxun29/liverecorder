using LiveRecorder.Application.Models.Settings;

namespace LiveRecorder.Application.Abstractions.Storage;

public enum StorageTier
{
    /// <summary>Disk has sufficient free space for normal operation.</summary>
    Green = 0,

    /// <summary>Disk space is low. Deny new recordings but allow existing to finish.</summary>
    Yellow = 1,

    /// <summary>Disk space is critically low. Deny new recordings and pause active ones.</summary>
    Red = 2
}

public interface IStorageGuardService
{
    StorageGuardResult CheckCanStartOrResume(SystemSettingsDto settings, long additionalRequiredBytes = 0);

    StorageGuardResult CheckShouldPause(SystemSettingsDto settings);

    StorageGuardResult CheckCanFinalize(SystemSettingsDto settings, long estimatedTemporaryBytes);
}

public interface IStorageCapacityProvider
{
    StorageVolumeCapacity GetCapacity(string outputPath);
}

public sealed record StorageVolumeCapacity(
    string VolumeRoot,
    long TotalBytes,
    long AvailableBytes);

public sealed record StorageGuardResult(
    bool IsEnabled,
    bool HasEnoughSpace,
    string CheckedPath,
    long AvailableBytes,
    long RequiredBytes,
    string Message)
{
    public bool IsAvailable { get; init; }

    public string VolumeRoot { get; init; } = string.Empty;

    public long TotalBytes { get; init; }

    public long UsedBytes { get; init; }

    public double FreePercent { get; init; }

    public double GreenThresholdPercent { get; init; }

    public double RedThresholdPercent { get; init; }

    /// <summary>
    /// Current storage tier (Green/Yellow/Red).
    /// </summary>
    public StorageTier Tier { get; init; }

    /// <summary>
    /// Disk usage percentage (0-100).
    /// </summary>
    public double UsagePercent { get; init; }

    /// <summary>
    /// True if new recordings can be started. Both the percentage and absolute
    /// resume thresholds must be satisfied.
    /// </summary>
    public bool CanStartNewRecording => !IsEnabled || Tier == StorageTier.Green;

    /// <summary>
    /// True if active recordings should be paused. Either the percentage or
    /// absolute pause threshold can put storage into the Red tier.
    /// </summary>
    public bool ShouldPauseActive => IsEnabled && Tier == StorageTier.Red;
}
