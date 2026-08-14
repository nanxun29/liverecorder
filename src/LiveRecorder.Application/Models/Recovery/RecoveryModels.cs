using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.Recovery;

public sealed class RecoveryOverviewDto
{
    public required StorageGuardStatusDto Storage { get; init; }

    public required IReadOnlyList<RecoverableLiveRoomDto> LiveRooms { get; init; }

    public required IReadOnlyList<RecoverableFinalizationDto> Finalizations { get; init; }

    public required IReadOnlyList<MergedArtifactRecordDto> MergedArtifacts { get; init; }
}

public sealed class MergedArtifactRecordDto
{
    public Guid SourceRecordTaskId { get; init; }
    public Guid RecordSessionId { get; init; }
    public Guid? MergedIntoRecordTaskId { get; init; }
    public string? SourceVideoPath { get; init; }
    public string? MergedVideoPath { get; init; }
    public string? RecoveryDirectory { get; init; }
    public string? ManifestPath { get; init; }
    public double? SourceDurationSeconds { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class StorageGuardStatusDto
{
    public bool IsEnabled { get; init; }

    public bool IsAvailable { get; init; }

    public bool HasEnoughSpace { get; init; }

    public required string CheckedPath { get; init; }

    public string VolumeRoot { get; init; } = string.Empty;

    public long AvailableBytes { get; init; }

    public long TotalBytes { get; init; }

    public long UsedBytes { get; init; }

    public long RequiredBytes { get; init; }

    public required string Message { get; init; }

    /// <summary>Storage tier: Green, Yellow, or Red.</summary>
    public string Tier { get; init; } = "Green";

    /// <summary>Disk usage percentage (0-100).</summary>
    public double UsagePercent { get; init; }

    public double FreePercent { get; init; }

    public double GreenThresholdPercent { get; init; }

    public double RedThresholdPercent { get; init; }
}

public sealed class RecoverableLiveRoomDto
{
    public Guid LiveRoomId { get; init; }

    public required string PlatformName { get; init; }

    public required string RoomId { get; init; }

    public string? Title { get; init; }

    public string? AnchorName { get; init; }

    public string? LastAutoStartDecisionCode { get; init; }

    public string? LastAutoStartDecisionSummary { get; init; }

    public string? LastAutoStartDecisionDetail { get; init; }

    public DateTimeOffset? LastAutoStartDecisionAt { get; init; }

    public DateTimeOffset? LastCheckedAt { get; init; }
}

public sealed class RecoverableFinalizationDto
{
    public Guid RecordTaskId { get; init; }

    public Guid RecordSessionId { get; init; }

    public Guid LiveRoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

    public required string RoomId { get; init; }

    public required string PlatformName { get; init; }

    public int SegmentIndex { get; init; }

    public required RecordTaskStatus Status { get; init; }

    public string? OutputFilePath { get; init; }

    public string? Reason { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }
}

public sealed class RecoveryActionResultDto
{
    public int RequestedCount { get; init; }

    public int SuccessCount { get; init; }

    public int FailedCount { get; init; }

    public required IReadOnlyList<string> Messages { get; init; }
}

public sealed class RecordingFailureListResponse
{
    public required IReadOnlyList<RecordingFailureItemDto> Items { get; init; }

    public int TotalCount { get; init; }
}

public sealed class RecordingFailureItemDto
{
    public Guid RecordTaskId { get; init; }

    public Guid RecordSessionId { get; init; }

    public Guid LiveRoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

    public required string RoomId { get; init; }

    public required string PlatformName { get; init; }

    public int SegmentIndex { get; init; }

    public required string FailureKind { get; init; }

    public required string FailureLabel { get; init; }

    public required string RecommendedAction { get; init; }

    public string? ErrorMessage { get; init; }

    public string? FilePath { get; init; }

    public long? FileSizeBytes { get; init; }

    public double? DurationSeconds { get; init; }

    public bool FileExists { get; init; }

    public bool CanAccept { get; init; }

    public bool CanRepair { get; init; }

    public bool CanRetryRoom { get; init; }

    public bool IsRepairing { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class AcceptRecordingArtifactRequest
{
    public bool ConfirmShortArtifact { get; set; }
}
