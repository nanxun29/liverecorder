namespace LiveRecorder.Application.Models.Reports;

/// <summary>
/// Real-time system dashboard overview DTO.
/// </summary>
public sealed class DashboardDto
{
    /// <summary>
    /// Number of sessions currently recording (Running status).
    /// </summary>
    public int ActiveRecordingCount { get; init; }

    /// <summary>
    /// Number of live rooms currently live.
    /// </summary>
    public int LiveRoomCount { get; init; }

    /// <summary>
    /// Number of live rooms currently offline.
    /// </summary>
    public int OfflineRoomCount { get; init; }

    /// <summary>
    /// Total number of live rooms in the system.
    /// </summary>
    public int TotalRoomCount { get; init; }

    /// <summary>
    /// Total recording duration in seconds for sessions started today (Beijing time).
    /// </summary>
    public double TodayRecordingSeconds { get; init; }

    /// <summary>
    /// Total data recorded today in bytes (sum of FileSizeBytes).
    /// </summary>
    public long TodayDataBytes { get; init; }

    /// <summary>
    /// Total danmaku events recorded today.
    /// </summary>
    public int TodayDanmakuCount { get; init; }

    /// <summary>
    /// Number of sessions with Starting or Running status.
    /// </summary>
    public int ActiveSessionCount { get; init; }

    /// <summary>
    /// Number of Error-level system logs in the last 24 hours.
    /// </summary>
    public int RecentErrorCount { get; init; }

    /// <summary>
    /// Number of Error-level system logs in the last 30 minutes. This drives the current-health warning.
    /// </summary>
    public int CurrentErrorCount { get; init; }

    /// <summary>
    /// Current storage guard status.
    /// </summary>
    public StorageStatusDto StorageStatus { get; init; } = new();

    /// <summary>
    /// Most recent active/completed sessions (up to 5).
    /// </summary>
    public required IReadOnlyList<RecentSessionItemDto> RecentSessions { get; init; }

    /// <summary>
    /// Top live rooms by recording duration today (up to 5).
    /// </summary>
    public required IReadOnlyList<TopRoomItemDto> TopRooms { get; init; }

    /// <summary>
    /// Number of recording tasks currently in Processing (transcoding) status.
    /// </summary>
    public int PendingTranscodeCount { get; init; }

    /// <summary>
    /// Number of recording results with NotUploaded status where local file still exists.
    /// </summary>
    public int PendingUploadCount { get; init; }

    /// <summary>
    /// Total file size in bytes of files awaiting upload.
    /// </summary>
    public long QueuedDataBytes { get; init; }

    public DateTimeOffset? OldestTranscodeUpdatedAt { get; init; }

    public DateTimeOffset? OldestUploadProgressAt { get; init; }

    public int StalledUploadCount { get; init; }

    public int UploadCleanupFailureCount { get; init; }
}

public sealed class StorageStatusDto
{
    public bool IsEnabled { get; init; }
    public bool IsAvailable { get; init; }
    public bool HasEnoughSpace { get; init; }
    public string Message { get; init; } = string.Empty;
    public string CheckedPath { get; init; } = string.Empty;
    public string VolumeRoot { get; init; } = string.Empty;
    public long TotalBytes { get; init; }
    public long UsedBytes { get; init; }
    public long AvailableBytes { get; init; }
    public long RequiredBytes { get; init; }
    public string Tier { get; init; } = "Green";
    public double UsagePercent { get; init; }
    public double FreePercent { get; init; }
    public double GreenThresholdPercent { get; init; }
    public double RedThresholdPercent { get; init; }
}

public sealed class RecentSessionItemDto
{
    public Guid Id { get; init; }
    public Guid LiveRoomId { get; init; }
    public string LiveRoomTitle { get; init; } = string.Empty;
    public string PlatformName { get; init; } = string.Empty;
    public int SegmentCount { get; init; }
    public int Status { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public double? DurationSeconds { get; init; }
}

public sealed class TopRoomItemDto
{
    public Guid LiveRoomId { get; init; }
    public string? Title { get; init; }
    public string? AnchorName { get; init; }
    public string PlatformName { get; init; } = string.Empty;
    public string RoomId { get; init; } = string.Empty;
    public int SessionCount { get; init; }
    public double TotalDurationSeconds { get; init; }
}
