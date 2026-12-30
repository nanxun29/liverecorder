using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.LiveRooms;

public sealed class CreateLiveRoomRequest
{
    public string Url { get; set; } = string.Empty;

    public LivePlatformType? PlatformOverride { get; set; }

    public string? AnchorName { get; set; }

    /// <summary>
    /// 是否在创建时同步联网检测直播间元信息与开播状态。默认 false，采用本地快速解析入库并在后台立即探活。
    /// </summary>
    public bool DetectImmediately { get; set; }
}

public sealed class ImportLiveRoomsRequest
{
    public string Content { get; set; } = string.Empty;

    public LivePlatformType? PlatformOverride { get; set; }

    public bool DetectRoomMetadata { get; set; } = true;

    public bool DetectLiveStatus { get; set; } = true;
}

public sealed class ImportLiveRoomsResultDto
{
    public int TotalCount { get; init; }

    public int SuccessCount { get; init; }

    public int FailedCount { get; init; }

    public int CreatedCount { get; init; }

    public int UpdatedCount { get; init; }

    public required IReadOnlyList<ImportLiveRoomItemResultDto> Items { get; init; }
}

public sealed class ImportLiveRoomItemResultDto
{
    public int LineNumber { get; init; }

    public required string RawLine { get; init; }

    public string? Url { get; init; }

    public string? AnchorName { get; init; }

    public bool Success { get; init; }

    public bool Created { get; init; }

    public string? ErrorMessage { get; init; }

    public LiveRoomDto? LiveRoom { get; init; }
}

public sealed class BatchSetLiveRoomsEnabledRequest
{
    public IReadOnlyList<Guid> LiveRoomIds { get; set; } = [];

    public bool IsEnabled { get; set; }
}

public sealed class BatchDeleteLiveRoomsRequest
{
    public IReadOnlyList<Guid> LiveRoomIds { get; set; } = [];

    public bool DeleteFiles { get; set; }
}

public sealed class BatchLiveRoomsResultDto
{
    public int RequestedCount { get; init; }

    public int SuccessCount { get; init; }

    public int FailedCount { get; init; }

    public required IReadOnlyList<BatchLiveRoomItemResultDto> Items { get; init; }
}

public sealed class BatchLiveRoomItemResultDto
{
    public Guid LiveRoomId { get; init; }

    public bool Success { get; init; }

    public string? ErrorMessage { get; init; }
}

public sealed class LiveRoomDto
{
    public Guid Id { get; init; }

    public required LivePlatformType Platform { get; init; }

    public required string PlatformName { get; init; }

    public required string SourceUrl { get; init; }

    public required string RoomId { get; init; }

    public required string NormalizedUrl { get; init; }

    public string? Title { get; init; }

    public string? AnchorName { get; init; }

    public string? AnchorId { get; init; }

    public string? AvatarUrl { get; init; }

    public string? CoverUrl { get; init; }

    public string? Remark { get; init; }

    public bool IsPinned { get; init; }

    public string? Alias { get; init; }

    public bool IsPriority { get; init; }

    public int? PollingIntervalSecondsOverride { get; init; }

    public required string OriginalLiveRoomUrl { get; init; }

    public required LiveRoomSettingsOverridesDto Overrides { get; init; }

    public required LiveRoomEffectiveSettingsDto EffectiveSettings { get; init; }

    public bool IsEnabled { get; init; }

    public required LiveRoomAvailabilityStatus AvailabilityStatus { get; init; }

    public required LiveRoomCurrentRecordingState CurrentRecordingState { get; init; }

    public string? LastAutoStartDecisionCode { get; init; }

    public string? LastAutoStartDecisionSummary { get; init; }

    public string? LastAutoStartDecisionDetail { get; init; }

    public DateTimeOffset? LastAutoStartDecisionAt { get; init; }

    public DateTimeOffset? LastCheckedAt { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class UpdateLiveRoomMetadataRequest
{
    public string? Remark { get; set; }

    public bool IsPinned { get; set; }

    public string? Alias { get; set; }

    public bool IsPriority { get; set; }

    public int? PollingIntervalSecondsOverride { get; set; }
}

public sealed class SetLiveRoomEnabledRequest
{
    public bool IsEnabled { get; set; }
}

public sealed class UpdateLiveRoomSettingsRequest
{
    public string? PreferredQualityOverride { get; set; }

    public RecordOutputFormat? OutputFormatOverride { get; set; }

    public RecordSaveMode? SaveModeOverride { get; set; }

    public RecordingTemplateType? RecordingTemplateOverride { get; set; }

    public int? SegmentDurationMinutesOverride { get; set; }

    public bool? EnableAutoReconnectOverride { get; set; }

    public int? ReconnectDelayMaxSecondsOverride { get; set; }

    public int? ReadWriteTimeoutMillisecondsOverride { get; set; }

    public bool? EnableDanmakuRecordingOverride { get; set; }

    public bool? DanmakuIncludeNonChatEventsOverride { get; set; }

    public int? DanmakuMinPollIntervalMillisecondsOverride { get; set; }

    public int? DanmakuRetryDelayMaxSecondsOverride { get; set; }
}

public sealed class LiveRoomSettingsOverridesDto
{
    public string? PreferredQuality { get; init; }

    public RecordOutputFormat? OutputFormat { get; init; }

    public RecordSaveMode? SaveMode { get; init; }

    public RecordingTemplateType? RecordingTemplate { get; init; }

    public int? SegmentDurationMinutes { get; init; }

    public bool? EnableAutoReconnect { get; init; }

    public int? ReconnectDelayMaxSeconds { get; init; }

    public int? ReadWriteTimeoutMilliseconds { get; init; }

    public bool? EnableDanmakuRecording { get; init; }

    public bool? DanmakuIncludeNonChatEvents { get; init; }

    public int? DanmakuMinPollIntervalMilliseconds { get; init; }

    public int? DanmakuRetryDelayMaxSeconds { get; init; }
}

public sealed class LiveRoomEffectiveSettingsDto
{
    public required string PreferredQuality { get; init; }

    public required RecordOutputFormat OutputFormat { get; init; }

    public required RecordSaveMode SaveMode { get; init; }

    public required RecordingTemplateType RecordingTemplate { get; init; }

    public required int SegmentDurationMinutes { get; init; }

    public required bool EnableAutoReconnect { get; init; }

    public required int ReconnectDelayMaxSeconds { get; init; }

    public required int ReadWriteTimeoutMilliseconds { get; init; }

    public required bool EnableDanmakuRecording { get; init; }

    public required bool DanmakuIncludeNonChatEvents { get; init; }

    public required int DanmakuMinPollIntervalMilliseconds { get; init; }

    public required int DanmakuRetryDelayMaxSeconds { get; init; }
}
