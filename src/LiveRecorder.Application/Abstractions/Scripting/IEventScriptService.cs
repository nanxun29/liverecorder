using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Abstractions.Scripting;

public interface IEventScriptService
{
    Task RunLiveStartedAsync(LiveRoom liveRoom, DateTimeOffset occurredAt, CancellationToken cancellationToken = default);

    Task RunLiveEndedAsync(LiveRoom liveRoom, DateTimeOffset occurredAt, CancellationToken cancellationToken = default);

    Task RunSegmentCompletedAsync(
        LiveRoom? liveRoom,
        RecordSession recordSession,
        RecordTask recordTask,
        RecordResult? recordResult,
        string segmentFilePath,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default);
}

