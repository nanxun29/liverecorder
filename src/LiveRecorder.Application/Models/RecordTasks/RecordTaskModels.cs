using LiveRecorder.Application.Models.Logs;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.RecordTasks;

public sealed class StartRecordTaskRequest
{
    public Guid LiveRoomId { get; set; }

    public string? PreferredQuality { get; set; }

    public RecordOutputFormat? OutputFormat { get; set; }
}

public sealed class RecordResultDto
{
    public Guid Id { get; init; }

    public required string FilePath { get; init; }

    public long? FileSizeBytes { get; init; }

    public double? DurationSeconds { get; init; }

    public string? DanmakuFilePath { get; init; }

    public int DanmakuMessageCount { get; init; }

    public required RecordTaskStatus FinalStatus { get; init; }

    public string? ErrorMessage { get; init; }

    public required RecordArtifactUploadStatus UploadStatus { get; init; }

    public string? LastUploadProvider { get; init; }

    public string? RemoteVideoPath { get; init; }

    public string? RemoteDanmakuPath { get; init; }

    public DateTimeOffset? LastUploadedAt { get; init; }

    public string? UploadErrorMessage { get; init; }

    public bool DeletedLocalFilesAfterUpload { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class RecordTaskDto
{
    public Guid Id { get; init; }

    public Guid LiveRoomId { get; init; }

    public Guid RecordSessionId { get; init; }

    public int SegmentIndex { get; init; }

    public required string LiveRoomTitle { get; init; }

    public required LivePlatformType Platform { get; init; }

    public required string RoomId { get; init; }

    public required RecordTaskStatus Status { get; init; }

    public required string PreferredQuality { get; init; }

    public required RecordOutputFormat OutputFormat { get; init; }

    public string? StreamUrl { get; init; }

    public string? OutputFilePath { get; init; }

    public int? RecorderProcessId { get; init; }

    public string? ErrorMessage { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    public double? DurationSeconds { get; init; }

    public bool IsHiddenArtifactSource { get; init; }

    public Guid? MergedIntoRecordTaskId { get; init; }

    public RecordArtifactUploadStatus? UploadStatus { get; init; }

    public string? PostProcessStage { get; init; }

    public double? PostProcessProgressPercent { get; init; }

    public string? PostProcessDetail { get; init; }
}

public sealed class RecordTaskDetailDto
{
    public required RecordTaskDto Task { get; init; }

    public RecordResultDto? Result { get; init; }

    public required IReadOnlyList<SystemLogDto> Logs { get; init; }
}

public sealed class DeleteCompletedRecordTasksRequest
{
    public IReadOnlyList<Guid> TaskIds { get; set; } = [];

    public bool DeleteFiles { get; set; }
}

public sealed class DeleteMissingFileRecordTasksRequest
{
    public bool DeleteFiles { get; set; }
}

public sealed class DeleteCompletedRecordTasksResultDto
{
    public required IReadOnlyList<Guid> DeletedTaskIds { get; init; }

    public required IReadOnlyList<string> DeletedFilePaths { get; init; }

    public required IReadOnlyList<string> DeletedDanmakuPaths { get; init; }

    public required IReadOnlyList<Guid> DeletedSessionIds { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }
}

public sealed class RecordPreviewTicketDto
{
    public required string Url { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }
}

public sealed class RecordArtifactUploadItemResultDto
{
    public Guid RecordTaskId { get; init; }

    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? Provider { get; init; }

    public string? RemoteVideoPath { get; init; }

    public string? RemoteDanmakuPath { get; init; }

    public bool DeletedLocalFilesAfterUpload { get; init; }

    public RecordArtifactUploadStatus? UploadStatus { get; init; }

    public double? ProgressPercent { get; init; }

    public int AttemptCount { get; init; }

    public DateTimeOffset? NextAttemptAt { get; init; }
}

public sealed class RecordArtifactUploadBatchResultDto
{
    public int RequestedCount { get; init; }

    public int SuccessCount { get; init; }

    public int FailedCount { get; init; }

    public required IReadOnlyList<RecordArtifactUploadItemResultDto> Items { get; init; }
}

public sealed class RetryRecordArtifactUploadsRequest
{
    public RecordArtifactUploadStatus? UploadStatus { get; set; }

    public string? Query { get; set; }
}

public sealed class BatchUploadRecordTasksRequest
{
    public IReadOnlyList<Guid> TaskIds { get; set; } = [];
}

public sealed class ManualSegmentCompletedTriggerResultDto
{
    public Guid RecordTaskId { get; init; }

    public bool Success { get; init; }

    public required string Message { get; init; }
}

public sealed class UploadTaskItemDto
{
    public Guid RecordTaskId { get; init; }

    public Guid RecordSessionId { get; init; }

    public Guid LiveRoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

    public int Platform { get; init; }

    public required string RoomId { get; init; }

    public int SegmentIndex { get; init; }

    public string OutputFormat { get; init; } = string.Empty;

    public string? FilePath { get; init; }

    public long? FileSizeBytes { get; init; }

    public string? DanmakuFilePath { get; init; }

    public RecordArtifactUploadStatus UploadStatus { get; init; }

    public string? LastUploadProvider { get; init; }

    public string? RemoteVideoPath { get; init; }

    public string? RemoteDanmakuPath { get; init; }

    public DateTimeOffset? LastUploadedAt { get; init; }

    public string? UploadErrorMessage { get; init; }

    public bool DeletedLocalFilesAfterUpload { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public double? UploadProgressPercent { get; init; }

    public int UploadAttemptCount { get; init; }

    public DateTimeOffset? NextUploadAttemptAt { get; init; }

    public string? CurrentUploadArtifact { get; init; }

    public string? ExternalUploadTaskId { get; init; }
}

public sealed class UploadTaskListResponse
{
    public IReadOnlyList<UploadTaskItemDto> Items { get; init; } = [];

    public int TotalCount { get; init; }

    public int NotUploadedCount { get; init; }

    public int FailedArtifactCount { get; init; }

    public int SucceededCount { get; init; }

    public int FailedCount { get; init; }

    public int QueuedCount { get; init; }

    public int UploadingCount { get; init; }

    public int WaitingRetryCount { get; init; }

    public int MatchingRetryableCount { get; init; }

    public required UploadQueueHealthDto QueueHealth { get; init; }
}

public sealed class UploadQueueHealthDto
{
    public required string State { get; init; }

    public bool IsPaused { get; init; }

    public string? Reason { get; init; }

    public DateTimeOffset? RetryAt { get; init; }

    public DateTimeOffset? LastErrorAt { get; init; }
}
