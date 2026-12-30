using System.Text.Json;

namespace LiveRecorder.Application.Models.Operations;

public static class OperationJobKinds
{
    public const string LiveRoomCreate = "liveRooms.create";

    public const string LiveRoomImport = "liveRooms.import";

    public const string LiveRoomRefresh = "liveRooms.refresh";

    public const string LiveRoomDelete = "liveRooms.delete";

    public const string RecordTaskStart = "recordTasks.start";

    public const string RecordTaskDelete = "recordTasks.delete";

    public const string RecordTaskDeleteMissingFiles = "recordTasks.deleteMissingFiles";

    public const string RecordTaskTranscode = "recordTasks.transcode";

    public const string RecordTaskEventScript = "recordTasks.eventScript";

    public const string RecoveryRetryLiveRoom = "recovery.retryLiveRoom";

    public const string RecoveryRetryLiveRooms = "recovery.retryLiveRooms";

    public const string RecoveryResumeFinalizations = "recovery.resumeFinalizations";

    public const string RecoveryResumeFinalization = "recovery.resumeFinalization";

    public const string RecoveryRepairArtifact = "recovery.repairArtifact";

    public const string RecoveryAcceptArtifact = "recovery.acceptArtifact";

    public const string MediaTranscodeFile = "media.transcodeFile";

    public const string UploadSession = "upload.session";

    public const string UploadTask = "upload.task";

    public const string UploadBatchTasks = "upload.batchTasks";

    public const string UploadRetryMatching = "upload.retryMatching";

    public const string DailyReportPush = "reports.dailyPush";

    public const string SettingsTestEventScript = "settings.testEventScript";
}

public static class OperationJobStatuses
{
    public const string Queued = "queued";

    public const string Running = "running";

    public const string Succeeded = "succeeded";

    public const string Failed = "failed";

    public const string Cancelled = "cancelled";
}

public sealed class OperationJobDto
{
    public Guid Id { get; init; }

    public required string Kind { get; init; }

    public required string Status { get; init; }

    public string? Stage { get; init; }

    public string? Message { get; init; }

    public double ProgressCurrent { get; init; }

    public double ProgressTotal { get; init; }

    public double? ProgressPercent { get; init; }

    public string? ProgressUnit { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    public string? ErrorMessage { get; init; }

    public JsonElement? Result { get; init; }

    public string? ConcurrencyKey { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public DateTimeOffset? CancelRequestedAt { get; init; }

    public bool CanCancel { get; init; }
}

public sealed class OperationJobListResponse
{
    public required IReadOnlyList<OperationJobDto> Items { get; init; }

    public int TotalCount { get; init; }
}
