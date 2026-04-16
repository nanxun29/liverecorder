using LiveRecorder.Application.Models.Logs;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.RecordTasks;

public sealed class RecordSessionDto
{
    public Guid Id { get; init; }

    public Guid LiveRoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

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

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    public long TotalFileSizeBytes { get; init; }

    public int TotalDanmakuMessageCount { get; init; }

    public required IReadOnlyList<RecordTaskDto> Tasks { get; init; }
}

public sealed class RecordSessionDetailDto
{
    public required RecordSessionDto Session { get; init; }

    public required IReadOnlyList<SystemLogDto> Logs { get; init; }
}

public sealed class DeleteRecordSessionsRequest
{
    public IReadOnlyList<Guid> SessionIds { get; set; } = [];

    public bool DeleteFiles { get; set; }
}
