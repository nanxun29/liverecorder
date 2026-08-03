using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.Recovery;

public sealed class RecoveryOverviewDto
{
    public required StorageGuardStatusDto Storage { get; init; }

    public required IReadOnlyList<RecoverableLiveRoomDto> LiveRooms { get; init; }

    public required IReadOnlyList<RecoverableFinalizationDto> Finalizations { get; init; }
}

public sealed class StorageGuardStatusDto
{
    public bool IsEnabled { get; init; }

    public bool IsAvailable { get; init; }

    public bool HasEnoughSpace { get; init; }

    public required string CheckedPath { get; init; }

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
