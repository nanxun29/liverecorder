using LiveRecorder.Application.Models.Logs;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.RecordTasks;

public sealed class RecordSessionDto
{
    public Guid Id { get; init; }

    public Guid LiveRoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

    public string? AnchorName { get; init; }

    public required LivePlatformType Platform { get; init; }

    public required string RoomId { get; init; }

    public required RecordSessionStatus Status { get; init; }

    public required string PreferredQuality { get; init; }

    public required RecordOutputFormat OutputFormat { get; init; }

    public required RecordSaveMode SaveMode { get; init; }

    public int ActiveSegmentIndex { get; init; }

    public int SegmentCount { get; init; }

    public int? RecorderProcessId { get; init; }

    public string? ErrorMessage { get; init; }

    public bool IsRecovering { get; init; }

    public string? RecoveryReason { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    public long TotalFileSizeBytes { get; init; }

    public int TotalDanmakuMessageCount { get; init; }

    public int UploadedSegmentCount { get; init; }

    public int FailedUploadSegmentCount { get; init; }

    public int UploadingSegmentCount { get; init; }

    public required IReadOnlyList<RecordTaskDto> Tasks { get; init; }
}

public sealed class RecordSessionListResponse
{
    public required IReadOnlyList<RecordSessionDto> Items { get; init; }

    public int TotalCount { get; init; }

    public int Skip { get; init; }

    public int Take { get; init; }

    public int TotalSessionCount { get; init; }

    public int ActiveSessionCount { get; init; }

    public int TotalTaskCount { get; init; }

    public int TotalDanmakuCount { get; init; }
}

public sealed class RecordSessionDetailDto
{
    public required RecordSessionDto Session { get; init; }

    public required RecordSessionTimelineDto Timeline { get; init; }

    public required IReadOnlyList<SystemLogDto> Logs { get; init; }
}

public sealed class RecordSessionTimelineDto
{
    public DateTimeOffset AnchorAt { get; init; }

    public double TotalDurationSeconds { get; init; }

    public required IReadOnlyList<RecordSessionTimelineSegmentDto> Segments { get; init; }

    public required IReadOnlyList<RecordSessionTimelineEventDto> Events { get; init; }

    public required IReadOnlyList<RecordSessionHeatBucketDto> HeatBuckets { get; init; }
}

public sealed class RecordSessionTimelineSegmentDto
{
    public Guid RecordTaskId { get; init; }

    public int SegmentIndex { get; init; }

    public required RecordTaskStatus Status { get; init; }

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset EndedAt { get; init; }

    public double OffsetSeconds { get; init; }

    public double DurationSeconds { get; init; }

    public string? Label { get; init; }

    public string? Detail { get; init; }
}

public sealed class RecordSessionTimelineEventDto
{
    public required string Id { get; init; }

    public required string Layer { get; init; }

    public required string Title { get; init; }

    public string? Detail { get; init; }

    public Guid? RecordTaskId { get; init; }

    public int? SegmentIndex { get; init; }

    public SystemLogLevel? Level { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public double OffsetSeconds { get; init; }
}

public sealed class RecordSessionHeatBucketDto
{
    public Guid RecordTaskId { get; init; }

    public int SegmentIndex { get; init; }

    public DateTimeOffset BucketStartedAt { get; init; }

    public double OffsetSeconds { get; init; }

    public double DurationSeconds { get; init; }

    public int MessageCount { get; init; }
}

public sealed class DeleteRecordSessionsRequest
{
    public IReadOnlyList<Guid> SessionIds { get; set; } = [];

    public bool DeleteFiles { get; set; }
}

public sealed class DeleteMissingFileRecordSessionsRequest
{
    public bool DeleteFiles { get; set; }
}

public sealed class DeleteConditionalSessionsRequest
{
    public string VideoFileCondition { get; set; } = CleanupVideoFileConditions.Any;

    public IReadOnlyList<int> TaskStatuses { get; set; } = [];

    public bool DeleteFiles { get; set; }
}

public sealed class DeleteEmptyRecordSessionsRequest
{
    public bool DeleteFiles { get; set; }
}

public sealed class RecordSessionDeletionBatchResult
{
    public required IReadOnlyList<Guid> DeletedSessionIds { get; init; }

    public required IReadOnlyList<Guid> DeletedTaskIds { get; init; }

    public int DeletedResultCount { get; init; }

    public int DeletedLogCount { get; init; }

    public required IReadOnlyList<string> DeletedFilePaths { get; init; }

    public required IReadOnlyList<string> DeletedDanmakuPaths { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }
}

public sealed class SessionPlaylistDto
{
    public Guid RecordSessionId { get; init; }

    public string LiveRoomTitle { get; init; } = string.Empty;

    public required IReadOnlyList<SessionPlaylistSegmentDto> Segments { get; init; }
}

public sealed class SessionPlaylistSegmentDto
{
    public Guid RecordTaskId { get; init; }

    public int SegmentIndex { get; init; }

    public string PreviewTicketUrl { get; init; } = string.Empty;

    public double? DurationSeconds { get; init; }
}
