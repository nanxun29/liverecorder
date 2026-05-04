using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.Reports;

public sealed class DailyReviewReportDto
{
    public required string Date { get; init; }

    public int UtcOffsetMinutes { get; init; }

    public DateTimeOffset WindowStartUtc { get; init; }

    public DateTimeOffset WindowEndUtc { get; init; }

    public required DailyReviewSummaryDto Summary { get; init; }

    public required IReadOnlyList<DailyReviewRoomDto> Rooms { get; init; }

    public required IReadOnlyList<DailyReviewSessionHighlightDto> Highlights { get; init; }

    public required IReadOnlyList<DailyReviewMomentDto> Moments { get; init; }
}

public sealed class DailyReviewSummaryDto
{
    public int ActiveLiveRoomCount { get; init; }

    public int SessionCount { get; init; }

    public int SegmentCount { get; init; }

    public double TotalDurationSeconds { get; init; }

    public int WarningCount { get; init; }

    public int ErrorCount { get; init; }

    public int TotalDanmakuCount { get; init; }
}

public sealed class DailyReviewRoomDto
{
    public Guid LiveRoomId { get; init; }

    public required string PlatformName { get; init; }

    public required string RoomId { get; init; }

    public string? Title { get; init; }

    public string? AnchorName { get; init; }

    public int SessionCount { get; init; }

    public int SegmentCount { get; init; }

    public double TotalDurationSeconds { get; init; }

    public int WarningCount { get; init; }

    public int ErrorCount { get; init; }

    public int DanmakuCount { get; init; }
}

public sealed class DailyReviewSessionHighlightDto
{
    public required string Key { get; init; }

    public required string Label { get; init; }

    public Guid RecordSessionId { get; init; }

    public Guid LiveRoomId { get; init; }

    public required string PlatformName { get; init; }

    public required string RoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

    public string? AnchorName { get; init; }

    public required RecordSessionStatus Status { get; init; }

    public int SegmentCount { get; init; }

    public double DurationSeconds { get; init; }

    public int DanmakuCount { get; init; }

    public int WarningCount { get; init; }

    public int ErrorCount { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    public string? Summary { get; init; }
}

public sealed class DailyReviewMomentDto
{
    public Guid LiveRoomId { get; init; }

    public Guid RecordSessionId { get; init; }

    public Guid RecordTaskId { get; init; }

    public int SegmentIndex { get; init; }

    public required string PlatformName { get; init; }

    public required string RoomId { get; init; }

    public required string LiveRoomTitle { get; init; }

    public string? AnchorName { get; init; }

    public DateTimeOffset BucketStartedAt { get; init; }

    public DateTimeOffset BucketEndedAt { get; init; }

    public int DanmakuCount { get; init; }
}

public sealed class PushDailyReviewRequest
{
    public string? Date { get; set; }

    public int UtcOffsetMinutes { get; set; }

    public IReadOnlyList<string> Channels { get; set; } = [];
}

public sealed class DailyReviewPushChannelResultDto
{
    public required string Channel { get; init; }

    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? Detail { get; init; }
}

public sealed class DailyReviewPushResultDto
{
    public required string Date { get; init; }

    public required IReadOnlyList<DailyReviewPushChannelResultDto> Results { get; init; }
}
