using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

public sealed class RecordUploadJob
{
    private RecordUploadJob()
    {
    }

    public RecordUploadJob(
        Guid recordTaskId,
        string providerEndpoint,
        string sourceVideoPath,
        string targetVideoPath,
        long videoSizeBytes,
        string? sourceDanmakuPath,
        string? targetDanmakuPath,
        long? danmakuSizeBytes,
        bool deleteLocalFilesAfterUpload,
        DateTimeOffset requestedAt)
    {
        Id = Guid.NewGuid();
        RecordTaskId = recordTaskId;
        ProviderEndpoint = NormalizeRequired(providerEndpoint);
        SourceVideoPath = NormalizeRequired(sourceVideoPath);
        TargetVideoPath = NormalizeRequired(targetVideoPath);
        VideoSizeBytes = Math.Max(0, videoSizeBytes);
        SourceDanmakuPath = NormalizeNullable(sourceDanmakuPath);
        TargetDanmakuPath = NormalizeNullable(targetDanmakuPath);
        DanmakuSizeBytes = danmakuSizeBytes.HasValue ? Math.Max(0, danmakuSizeBytes.Value) : null;
        DeleteLocalFilesAfterUpload = deleteLocalFilesAfterUpload;
        Status = RecordArtifactUploadStatus.Queued;
        CurrentArtifact = RecordUploadArtifactStage.Video;
        RequestedAt = requestedAt;
        UpdatedAt = requestedAt;
    }

    public Guid Id { get; private set; }

    public Guid RecordTaskId { get; private set; }

    public RecordTask? RecordTask { get; private set; }

    public string ProviderEndpoint { get; private set; } = string.Empty;

    public string SourceVideoPath { get; private set; } = string.Empty;

    public string TargetVideoPath { get; private set; } = string.Empty;

    public long VideoSizeBytes { get; private set; }

    public string? SourceDanmakuPath { get; private set; }

    public string? TargetDanmakuPath { get; private set; }

    public long? DanmakuSizeBytes { get; private set; }

    public bool DeleteLocalFilesAfterUpload { get; private set; }

    public RecordArtifactUploadStatus Status { get; private set; }

    public RecordUploadArtifactStage CurrentArtifact { get; private set; }

    public int AttemptCount { get; private set; }

    public double ProgressPercent { get; private set; }

    public string? ExternalTaskId { get; private set; }

    public string? ExternalTaskType { get; private set; }

    public DateTimeOffset? ExternalTaskStartedAt { get; private set; }

    public DateTimeOffset? LastProgressAt { get; private set; }

    public string? TransferTargetPath { get; private set; }

    public string? PendingCleanupVideoPath { get; private set; }

    public string? PendingCleanupDanmakuPath { get; private set; }

    public string? CleanupErrorMessage { get; private set; }

    public DateTimeOffset? NextCleanupAttemptAt { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset? VerificationStartedAt { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public void RefreshRequest(
        string providerEndpoint,
        string sourceVideoPath,
        string targetVideoPath,
        long videoSizeBytes,
        string? sourceDanmakuPath,
        string? targetDanmakuPath,
        long? danmakuSizeBytes,
        bool deleteLocalFilesAfterUpload,
        DateTimeOffset requestedAt,
        bool preserveCompletedVideo = false)
    {
        ProviderEndpoint = NormalizeRequired(providerEndpoint);
        SourceVideoPath = NormalizeRequired(sourceVideoPath);
        TargetVideoPath = NormalizeRequired(targetVideoPath);
        VideoSizeBytes = Math.Max(0, videoSizeBytes);
        SourceDanmakuPath = NormalizeNullable(sourceDanmakuPath);
        TargetDanmakuPath = NormalizeNullable(targetDanmakuPath);
        DanmakuSizeBytes = danmakuSizeBytes.HasValue ? Math.Max(0, danmakuSizeBytes.Value) : null;
        DeleteLocalFilesAfterUpload = deleteLocalFilesAfterUpload;
        Status = RecordArtifactUploadStatus.Queued;
        CurrentArtifact = preserveCompletedVideo && SourceDanmakuPath is not null
            ? RecordUploadArtifactStage.Danmaku
            : RecordUploadArtifactStage.Video;
        AttemptCount = 0;
        ProgressPercent = preserveCompletedVideo && SourceDanmakuPath is not null
            ? CalculateCompletedVideoProgress()
            : 0;
        ExternalTaskId = null;
        ExternalTaskType = null;
        ExternalTaskStartedAt = null;
        LastProgressAt = null;
        TransferTargetPath = null;
        NextAttemptAt = null;
        VerificationStartedAt = null;
        ErrorMessage = null;
        RequestedAt = requestedAt;
        StartedAt = null;
        CompletedAt = null;
        UpdatedAt = requestedAt;
    }

    public void SyncDeleteLocalFilesAfterUpload(bool deleteLocalFilesAfterUpload, DateTimeOffset updatedAt)
    {
        if (DeleteLocalFilesAfterUpload == deleteLocalFilesAfterUpload)
        {
            return;
        }

        DeleteLocalFilesAfterUpload = deleteLocalFilesAfterUpload;
        UpdatedAt = updatedAt;
    }

    public bool HasArtifactDrift(
        string providerEndpoint,
        string sourceVideoPath,
        string targetVideoPath,
        long videoSizeBytes,
        string? sourceDanmakuPath,
        string? targetDanmakuPath,
        long? danmakuSizeBytes) =>
        !string.Equals(ProviderEndpoint, NormalizeRequired(providerEndpoint), StringComparison.Ordinal) ||
        !string.Equals(SourceVideoPath, NormalizeRequired(sourceVideoPath), StringComparison.Ordinal) ||
        !MatchesTargetPathOrConflictVariant(TargetVideoPath, NormalizeRequired(targetVideoPath), RecordTaskId) ||
        VideoSizeBytes != Math.Max(0, videoSizeBytes) ||
        !string.Equals(SourceDanmakuPath, NormalizeNullable(sourceDanmakuPath), StringComparison.Ordinal) ||
        !MatchesNullableTargetPathOrConflictVariant(TargetDanmakuPath, NormalizeNullable(targetDanmakuPath), RecordTaskId) ||
        DanmakuSizeBytes != (danmakuSizeBytes.HasValue ? Math.Max(0, danmakuSizeBytes.Value) : null);

    private static bool MatchesNullableTargetPathOrConflictVariant(string? actual, string? canonical, Guid recordTaskId) =>
        actual is null && canonical is null
        || (actual is not null && canonical is not null && MatchesTargetPathOrConflictVariant(actual, canonical, recordTaskId));

    private static bool MatchesTargetPathOrConflictVariant(string actual, string canonical, Guid recordTaskId)
    {
        if (string.Equals(actual, canonical, StringComparison.Ordinal))
        {
            return true;
        }

        var suffix = "_" + recordTaskId.ToString("N")[..8];
        var lastSlash = canonical.LastIndexOf('/');
        var directory = lastSlash >= 0 ? canonical[..(lastSlash + 1)] : string.Empty;
        var fileName = lastSlash >= 0 ? canonical[(lastSlash + 1)..] : canonical;
        var dotIndex = fileName.LastIndexOf('.');
        var conflictVariant = dotIndex > 0
            ? $"{directory}{fileName[..dotIndex]}{suffix}{fileName[dotIndex..]}"
            : $"{directory}{fileName}{suffix}";
        return string.Equals(actual, conflictVariant, StringComparison.Ordinal);
    }

    public void RefreshForArtifactDrift(
        string providerEndpoint,
        string sourceVideoPath,
        string targetVideoPath,
        long videoSizeBytes,
        string? sourceDanmakuPath,
        string? targetDanmakuPath,
        long? danmakuSizeBytes,
        bool deleteLocalFilesAfterUpload,
        string? uploadedVideoPath,
        string? uploadedDanmakuPath,
        DateTimeOffset requestedAt)
    {
        TrackCleanupPath(uploadedVideoPath, isVideo: true, targetVideoPath);
        TrackCleanupPath(uploadedDanmakuPath, isVideo: false, targetDanmakuPath);
        RefreshRequest(
            providerEndpoint,
            sourceVideoPath,
            targetVideoPath,
            videoSizeBytes,
            sourceDanmakuPath,
            targetDanmakuPath,
            danmakuSizeBytes,
            deleteLocalFilesAfterUpload,
            requestedAt);
    }

    public bool HasPendingRemoteCleanup =>
        !string.IsNullOrWhiteSpace(PendingCleanupVideoPath) ||
        !string.IsNullOrWhiteSpace(PendingCleanupDanmakuPath);

    public void MarkRemoteCleanupFailed(string errorMessage, DateTimeOffset nextAttemptAt, DateTimeOffset updatedAt)
    {
        CleanupErrorMessage = NormalizeNullable(errorMessage);
        NextCleanupAttemptAt = nextAttemptAt;
        UpdatedAt = updatedAt;
    }

    public void MarkRemoteCleanupCompleted(DateTimeOffset updatedAt)
    {
        PendingCleanupVideoPath = null;
        PendingCleanupDanmakuPath = null;
        CleanupErrorMessage = null;
        NextCleanupAttemptAt = null;
        UpdatedAt = updatedAt;
    }

    public void MarkProcessing(DateTimeOffset updatedAt)
    {
        Status = RecordArtifactUploadStatus.Uploading;
        StartedAt ??= updatedAt;
        NextAttemptAt = null;
        ErrorMessage = null;
        UpdatedAt = updatedAt;
    }

    public void RequestImmediateRetry(DateTimeOffset requestedAt)
    {
        if (Status is not (RecordArtifactUploadStatus.Failed or RecordArtifactUploadStatus.WaitingRetry))
        {
            throw new InvalidOperationException("Only failed or waiting upload jobs can be retried immediately.");
        }

        Status = RecordArtifactUploadStatus.Queued;
        AttemptCount = 0;
        NextAttemptAt = null;
        ErrorMessage = null;
        CompletedAt = null;
        RequestedAt = requestedAt;
        UpdatedAt = requestedAt;
    }

    public void SuspendForProviderFailure(string? errorMessage, DateTimeOffset updatedAt, bool rollbackAttempt)
    {
        Status = RecordArtifactUploadStatus.WaitingRetry;
        if (rollbackAttempt)
        {
            AttemptCount = Math.Max(0, AttemptCount - 1);
        }
        NextAttemptAt = null;
        ErrorMessage = NormalizeNullable(errorMessage);
        UpdatedAt = updatedAt;
    }

    public void BeginAttempt(DateTimeOffset updatedAt)
    {
        MarkProcessing(updatedAt);
        AttemptCount++;
    }

    public void TrackExternalTask(string taskId, string taskType, double progressPercent, DateTimeOffset updatedAt)
    {
        ExternalTaskId = NormalizeRequired(taskId);
        ExternalTaskType = NormalizeRequired(taskType);
        ExternalTaskStartedAt ??= updatedAt;
        LastProgressAt ??= updatedAt;
        SetProgress(progressPercent, updatedAt);
    }

    public void SetProgress(double progressPercent, DateTimeOffset updatedAt)
    {
        var normalizedProgress = Math.Clamp(progressPercent, 0, 100);
        if (normalizedProgress > ProgressPercent + 0.001)
        {
            LastProgressAt = updatedAt;
        }

        ProgressPercent = normalizedProgress;
        UpdatedAt = updatedAt;
    }

    public void StartVerification(DateTimeOffset updatedAt)
    {
        VerificationStartedAt ??= updatedAt;
        UpdatedAt = updatedAt;
    }

    public void CompleteCurrentArtifact(DateTimeOffset updatedAt)
    {
        ExternalTaskId = null;
        ExternalTaskType = null;
        ExternalTaskStartedAt = null;
        LastProgressAt = null;
        TransferTargetPath = null;
        VerificationStartedAt = null;
        ErrorMessage = null;

        if (CurrentArtifact == RecordUploadArtifactStage.Video && !string.IsNullOrWhiteSpace(SourceDanmakuPath))
        {
            CurrentArtifact = RecordUploadArtifactStage.Danmaku;
            ProgressPercent = CalculateCompletedVideoProgress();
        }
        else
        {
            CurrentArtifact = RecordUploadArtifactStage.Completed;
            ProgressPercent = 100;
        }

        UpdatedAt = updatedAt;
    }

    public void ScheduleRetry(string? errorMessage, DateTimeOffset nextAttemptAt, DateTimeOffset updatedAt, bool clearExternalTask)
    {
        Status = RecordArtifactUploadStatus.WaitingRetry;
        ErrorMessage = NormalizeNullable(errorMessage);
        NextAttemptAt = nextAttemptAt;
        if (clearExternalTask)
        {
            ExternalTaskId = null;
            ExternalTaskType = null;
            ExternalTaskStartedAt = null;
            LastProgressAt = null;
            VerificationStartedAt = null;
        }

        UpdatedAt = updatedAt;
    }

    public void MarkSucceeded(DateTimeOffset completedAt)
    {
        Status = RecordArtifactUploadStatus.Succeeded;
        CurrentArtifact = RecordUploadArtifactStage.Completed;
        ProgressPercent = 100;
        ExternalTaskId = null;
        ExternalTaskType = null;
        ExternalTaskStartedAt = null;
        LastProgressAt = null;
        TransferTargetPath = null;
        NextAttemptAt = null;
        VerificationStartedAt = null;
        ErrorMessage = null;
        CompletedAt = completedAt;
        UpdatedAt = completedAt;
    }

    public void MarkFailed(string? errorMessage, DateTimeOffset completedAt)
    {
        Status = RecordArtifactUploadStatus.Failed;
        ExternalTaskId = null;
        ExternalTaskType = null;
        ExternalTaskStartedAt = null;
        LastProgressAt = null;
        TransferTargetPath = null;
        NextAttemptAt = null;
        VerificationStartedAt = null;
        ErrorMessage = NormalizeNullable(errorMessage);
        CompletedAt = completedAt;
        UpdatedAt = completedAt;
    }

    public string GetCurrentSourcePath() => CurrentArtifact switch
    {
        RecordUploadArtifactStage.Video => SourceVideoPath,
        RecordUploadArtifactStage.Danmaku => SourceDanmakuPath
            ?? throw new InvalidOperationException("Danmaku source path is not configured."),
        _ => throw new InvalidOperationException("The upload job has no remaining artifact.")
    };

    public string GetCurrentTargetPath() => CurrentArtifact switch
    {
        RecordUploadArtifactStage.Video => TargetVideoPath,
        RecordUploadArtifactStage.Danmaku => TargetDanmakuPath
            ?? throw new InvalidOperationException("Danmaku target path is not configured."),
        _ => throw new InvalidOperationException("The upload job has no remaining artifact.")
    };

    public string GetCurrentTransferTargetPath() => TransferTargetPath ?? GetCurrentTargetPath();

    public void ResolveCurrentTargetConflict(string targetPath, string transferTargetPath, DateTimeOffset updatedAt)
    {
        if (CurrentArtifact == RecordUploadArtifactStage.Video)
        {
            TargetVideoPath = NormalizeRequired(targetPath);
        }
        else if (CurrentArtifact == RecordUploadArtifactStage.Danmaku)
        {
            TargetDanmakuPath = NormalizeRequired(targetPath);
        }
        else
        {
            throw new InvalidOperationException("The upload job has no remaining artifact.");
        }

        TransferTargetPath = NormalizeRequired(transferTargetPath);
        VerificationStartedAt = null;
        UpdatedAt = updatedAt;
    }

    public void CompleteTransferPromotion(DateTimeOffset updatedAt)
    {
        TransferTargetPath = null;
        VerificationStartedAt = null;
        UpdatedAt = updatedAt;
    }

    public void UpdateTransferTargetPath(string transferTargetPath, DateTimeOffset updatedAt)
    {
        TransferTargetPath = NormalizeRequired(transferTargetPath);
        UpdatedAt = updatedAt;
    }

    public long GetCurrentSizeBytes() => CurrentArtifact switch
    {
        RecordUploadArtifactStage.Video => VideoSizeBytes,
        RecordUploadArtifactStage.Danmaku => DanmakuSizeBytes ?? 0,
        _ => 0
    };

    public double CalculateOverallProgress(double currentArtifactProgress)
    {
        var danmakuSize = SourceDanmakuPath is null ? 0 : Math.Max(0, DanmakuSizeBytes ?? 0);
        var totalSize = Math.Max(1, VideoSizeBytes + danmakuSize);
        var completedSize = CurrentArtifact switch
        {
            RecordUploadArtifactStage.Video => 0,
            RecordUploadArtifactStage.Danmaku => VideoSizeBytes,
            _ => totalSize
        };
        var currentSize = CurrentArtifact switch
        {
            RecordUploadArtifactStage.Video => VideoSizeBytes,
            RecordUploadArtifactStage.Danmaku => danmakuSize,
            _ => 0
        };

        return Math.Clamp((completedSize + currentSize * Math.Clamp(currentArtifactProgress, 0, 100) / 100d) * 100d / totalSize, 0, 100);
    }

    private double CalculateCompletedVideoProgress()
    {
        var totalSize = Math.Max(1, VideoSizeBytes + Math.Max(0, DanmakuSizeBytes ?? 0));
        return Math.Clamp(VideoSizeBytes * 100d / totalSize, 0, 100);
    }

    private void TrackCleanupPath(string? uploadedPath, bool isVideo, string? replacementPath)
    {
        var normalized = NormalizeNullable(uploadedPath);
        if (normalized is null || string.Equals(normalized, replacementPath, StringComparison.Ordinal))
        {
            return;
        }

        if (isVideo)
        {
            PendingCleanupVideoPath = normalized;
        }
        else
        {
            PendingCleanupDanmakuPath = normalized;
        }
    }

    private static string NormalizeRequired(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A non-empty value is required.", nameof(value));
        }

        return value.Trim();
    }

    private static string? NormalizeNullable(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
