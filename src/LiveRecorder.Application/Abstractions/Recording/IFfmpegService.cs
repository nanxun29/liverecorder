using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Abstractions.Recording;

public interface IFfmpegService
{
    Task StartAsync(
        RecordSession recordSession,
        RecordTask initialTask,
        StreamUrlResult streamUrlResult,
        CancellationToken cancellationToken = default);

    Task CompleteAsync(Guid recordSessionId, CancellationToken cancellationToken = default);

    Task StopAsync(Guid recordSessionId, CancellationToken cancellationToken = default);

    Task<bool> StopAndWaitAsync(
        Guid recordSessionId,
        bool markAsCompletedOnExit,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    Task<bool> KillAndWaitAsync(
        Guid recordSessionId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    Task<bool> TryReconcileInactiveSessionAsync(Guid recordSessionId, CancellationToken cancellationToken = default);

    bool IsRunning(Guid recordSessionId);
}
