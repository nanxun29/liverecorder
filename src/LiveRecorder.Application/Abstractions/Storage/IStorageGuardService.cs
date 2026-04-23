using LiveRecorder.Application.Models.Settings;

namespace LiveRecorder.Application.Abstractions.Storage;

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
    string Message);

