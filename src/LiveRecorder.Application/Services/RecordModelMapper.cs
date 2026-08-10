using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

internal static class RecordModelMapper
{
    public static RecordTaskDto MapTask(RecordTask recordTask, RecordTaskRuntimeState? runtimeState = null) => new()
    {
        Id = recordTask.Id,
        LiveRoomId = recordTask.LiveRoomId,
        RecordSessionId = recordTask.RecordSessionId,
        SegmentIndex = recordTask.SegmentIndex,
        LiveRoomTitle = recordTask.LiveRoom?.Title ?? recordTask.LiveRoom?.AnchorName ?? recordTask.LiveRoom?.RoomId ?? "Unknown Room",
        Platform = recordTask.LiveRoom?.Platform ?? LivePlatformType.Unknown,
        RoomId = recordTask.LiveRoom?.RoomId ?? string.Empty,
        Status = runtimeState?.Status ?? recordTask.Status,
        PreferredQuality = recordTask.PreferredQuality,
        OutputFormat = recordTask.OutputFormat,
        StreamUrl = recordTask.StreamUrl,
        OutputFilePath = recordTask.OutputFilePath,
        RecorderProcessId = recordTask.RecorderProcessId,
        ErrorMessage = recordTask.ErrorMessage,
        CreatedAt = recordTask.CreatedAt,
        StartedAt = recordTask.StartedAt,
        EndedAt = recordTask.EndedAt,
        DurationSeconds = recordTask.DurationSeconds,
        IsHiddenArtifactSource = recordTask.IsHiddenArtifactSource,
        MergedIntoRecordTaskId = recordTask.MergedIntoRecordTaskId,
        UploadStatus = recordTask.Result?.UploadStatus,
        PostProcessStage = runtimeState?.Stage,
        PostProcessProgressPercent = runtimeState?.ProgressPercent,
        PostProcessDetail = runtimeState?.Detail
    };

    public static RecordResultDto MapResult(RecordResult recordResult) => new()
    {
        Id = recordResult.Id,
        FilePath = recordResult.FilePath,
        FileSizeBytes = recordResult.FileSizeBytes,
        DurationSeconds = recordResult.DurationSeconds,
        DanmakuFilePath = recordResult.DanmakuFilePath,
        DanmakuMessageCount = recordResult.DanmakuMessageCount,
        FinalStatus = recordResult.FinalStatus,
        ErrorMessage = recordResult.ErrorMessage,
        UploadStatus = recordResult.UploadStatus,
        LastUploadProvider = recordResult.LastUploadProvider,
        RemoteVideoPath = recordResult.RemoteVideoPath,
        RemoteDanmakuPath = recordResult.RemoteDanmakuPath,
        LastUploadedAt = recordResult.LastUploadedAt,
        UploadErrorMessage = recordResult.UploadErrorMessage,
        DeletedLocalFilesAfterUpload = recordResult.DeletedLocalFilesAfterUpload,
        CreatedAt = recordResult.CreatedAt
    };

    public static RecordSessionDto MapSession(
        RecordSession recordSession,
        IReadOnlyDictionary<Guid, RecordTaskRuntimeState>? runtimeStates = null)
    {
        var orderedTasks = recordSession.RecordTasks
            .Where(static item => !item.IsHiddenArtifactSource)
            .OrderBy(static item => item.SegmentIndex)
            .ThenBy(static item => item.CreatedAt)
            .ToList();
        var totalFileSizeBytes = orderedTasks
            .Select(static item => item.Result?.FileSizeBytes ?? 0L)
            .Sum();
        var totalDanmakuMessageCount = orderedTasks
            .Select(static item => item.Result?.DanmakuMessageCount ?? 0)
            .Sum();

        return new RecordSessionDto
        {
            Id = recordSession.Id,
            LiveRoomId = recordSession.LiveRoomId,
            LiveRoomTitle = recordSession.LiveRoom?.Title ?? recordSession.LiveRoom?.AnchorName ?? recordSession.LiveRoom?.RoomId ?? "Unknown Room",
            AnchorName = recordSession.LiveRoom?.AnchorName,
            Platform = recordSession.LiveRoom?.Platform ?? LivePlatformType.Unknown,
            RoomId = recordSession.LiveRoom?.RoomId ?? string.Empty,
            Status = recordSession.Status,
            PreferredQuality = recordSession.PreferredQuality,
            OutputFormat = recordSession.OutputFormat,
            SaveMode = recordSession.SaveMode,
            ActiveSegmentIndex = recordSession.ActiveSegmentIndex,
            SegmentCount = Math.Max(recordSession.SegmentCount, orderedTasks.Count),
            RecorderProcessId = recordSession.RecorderProcessId,
            ErrorMessage = recordSession.ErrorMessage,
            IsRecovering = recordSession.Status == RecordSessionStatus.Starting &&
                recordSession.ErrorMessage?.StartsWith("[runtime-recovery]", StringComparison.Ordinal) == true,
            RecoveryReason = recordSession.Status == RecordSessionStatus.Starting &&
                recordSession.ErrorMessage?.StartsWith("[runtime-recovery]", StringComparison.Ordinal) == true
                    ? recordSession.ErrorMessage["[runtime-recovery]".Length..].TrimStart(' ', ':', ';')
                    : null,
            CreatedAt = recordSession.CreatedAt,
            StartedAt = recordSession.StartedAt,
            EndedAt = recordSession.EndedAt,
            TotalFileSizeBytes = totalFileSizeBytes,
            TotalDanmakuMessageCount = totalDanmakuMessageCount,
            UploadedSegmentCount = orderedTasks.Count(item => item.Result?.UploadStatus == RecordArtifactUploadStatus.Succeeded),
            FailedUploadSegmentCount = orderedTasks.Count(item => item.Result?.UploadStatus == RecordArtifactUploadStatus.Failed),
            UploadingSegmentCount = orderedTasks.Count(item => item.Result?.UploadStatus == RecordArtifactUploadStatus.Uploading),
            Tasks = orderedTasks.Select(item => MapTaskWithFallback(
                item,
                recordSession,
                runtimeStates is not null && runtimeStates.TryGetValue(item.Id, out var runtimeState)
                    ? runtimeState
                    : null)).ToList()
        };
    }

    private static RecordTaskDto MapTaskWithFallback(
        RecordTask recordTask,
        RecordSession recordSession,
        RecordTaskRuntimeState? runtimeState)
    {
        var liveRoom = recordTask.LiveRoom ?? recordSession.LiveRoom;
        return new RecordTaskDto
        {
            Id = recordTask.Id,
            LiveRoomId = recordTask.LiveRoomId,
            RecordSessionId = recordTask.RecordSessionId,
            SegmentIndex = recordTask.SegmentIndex,
            LiveRoomTitle = liveRoom?.Title ?? liveRoom?.AnchorName ?? liveRoom?.RoomId ?? "Unknown Room",
            Platform = liveRoom?.Platform ?? LivePlatformType.Unknown,
            RoomId = liveRoom?.RoomId ?? string.Empty,
            Status = runtimeState?.Status ?? recordTask.Status,
            PreferredQuality = recordTask.PreferredQuality,
            OutputFormat = recordTask.OutputFormat,
            StreamUrl = recordTask.StreamUrl,
            OutputFilePath = recordTask.OutputFilePath,
            RecorderProcessId = recordTask.RecorderProcessId,
            ErrorMessage = recordTask.ErrorMessage,
            CreatedAt = recordTask.CreatedAt,
            StartedAt = recordTask.StartedAt,
            EndedAt = recordTask.EndedAt,
            DurationSeconds = recordTask.DurationSeconds,
            IsHiddenArtifactSource = recordTask.IsHiddenArtifactSource,
            MergedIntoRecordTaskId = recordTask.MergedIntoRecordTaskId,
            UploadStatus = recordTask.Result?.UploadStatus,
            PostProcessStage = runtimeState?.Stage,
            PostProcessProgressPercent = runtimeState?.ProgressPercent,
            PostProcessDetail = runtimeState?.Detail
        };
    }
}
