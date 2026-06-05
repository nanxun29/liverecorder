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
}

public sealed record StorageGuardResult(
    bool IsEnabled,
    bool HasEnoughSpace,
    string CheckedPath,
    long AvailableBytes,
    long RequiredBytes,
    string Message)
{
    /// <summary>
    /// Current storage tier (Green/Yellow/Red).
    /// </summary>
    public StorageTier Tier { get; init; }

    /// <summary>
    /// Disk usage percentage (0-100). Only populated when IsEnabled is true.
    /// </summary>
    public double UsagePercent { get; init; }

    /// <summary>
    /// True if new recordings can be started. Only true in Green tier.
    /// This replaces the old binary HasEnoughSpace check — the tier system is the single source of truth.
    /// </summary>
    public bool CanStartNewRecording => Tier == StorageTier.Green;

    /// <summary>
    /// True if active recordings should be paused. Only true in Red tier.
    /// This replaces the old MB-based CheckShouldPause — consolidated into the tier system.
    /// </summary>
    public bool ShouldPauseActive => Tier == StorageTier.Red;
}
