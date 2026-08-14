using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Abstractions.Recording;

public interface IFfmpegService
{
    Task StartAsync(
        RecordSession recordSession,
        RecordTask initialTask,
        StreamUrlResult streamUrlResult,
        RecordingExecutionSettings recordingSettings,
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

    Task<int> StopAllAndWaitAsync(
        TimeSpan gracefulTimeout,
        TimeSpan forceKillTimeout,
        CancellationToken cancellationToken = default);

    Task<bool> TryReconcileInactiveSessionAsync(Guid recordSessionId, CancellationToken cancellationToken = default);

    Task<int> RecoverOrphanedTerminalSessionTasksAsync(CancellationToken cancellationToken = default);

    Task<int> RecoverStalePendingSessionsAsync(CancellationToken cancellationToken = default);

    Task<bool> TryRecoverOrphanedTerminalTaskAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    Task<bool> StartManualFinalizeTaskAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    Task<LiveRecorder.Application.Models.Media.TranscodeMediaFileResultDto> StartManualFinalizeFileAsync(
        string sourceFilePath,
        CancellationToken cancellationToken = default);

    Task<int> ResumePausedFinalizationsAsync(CancellationToken cancellationToken = default);

    Task<bool> StartArtifactRepairAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    Task<int> ResumeArtifactRepairsAsync(CancellationToken cancellationToken = default);

    Task<int> ResumeRecoveringSessionsAsync(CancellationToken cancellationToken = default);

    bool IsRunning(Guid recordSessionId);

    IReadOnlyDictionary<Guid, RecordTaskRuntimeState> GetTaskRuntimeStates(IReadOnlyCollection<Guid> recordTaskIds);
}

public sealed record RecordTaskRuntimeState(
    RecordTaskStatus Status,
    string Stage,
    double? ProgressPercent,
    string? Detail);

public sealed record RecordingExecutionSettings(
    string PreferredQuality,
    RecordOutputFormat OutputFormat,
    RecordSaveMode SaveMode,
    RecordingTemplateType RecordingTemplate,
    int SegmentDurationMinutes,
    bool EnableAutoReconnect,
    int ReconnectDelayMaxSeconds,
    int ReadWriteTimeoutMilliseconds,
    bool EnableDanmakuRecording,
    bool DanmakuIncludeNonChatEvents,
    int DanmakuMinPollIntervalMilliseconds,
    int DanmakuRetryDelayMaxSeconds);
