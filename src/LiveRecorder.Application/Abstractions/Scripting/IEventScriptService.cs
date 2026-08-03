using LiveRecorder.Domain.Entities;
using LiveRecorder.Application.Models.Settings;

namespace LiveRecorder.Application.Abstractions.Scripting;

public interface IEventScriptService
{
    Task<EventScriptExecutionResultDto?> RunLiveStartedAsync(
        LiveRoom liveRoom,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default);

    Task<EventScriptExecutionResultDto?> RunLiveEndedAsync(
        LiveRoom liveRoom,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default);

    Task<EventScriptExecutionResultDto?> RunSegmentCompletedAsync(
        LiveRoom? liveRoom,
        RecordSession recordSession,
        RecordTask recordTask,
        RecordResult? recordResult,
        string segmentFilePath,
        DateTimeOffset occurredAt,
        bool forceRun = false,
        Guid? eventId = null,
        CancellationToken cancellationToken = default);

    Task<EventScriptTestResultDto> TestAsync(
        TestEventScriptRequest request,
        CancellationToken cancellationToken = default);
}
