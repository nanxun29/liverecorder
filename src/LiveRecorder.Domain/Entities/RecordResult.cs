using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

public class RecordResult
{
    private RecordResult()
    {
    }

    public RecordResult(
        Guid recordTaskId,
        string filePath,
        long? fileSizeBytes,
        double? durationSeconds,
        string? danmakuFilePath,
        int danmakuMessageCount,
        RecordTaskStatus finalStatus,
        string? errorMessage,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        RecordTaskId = recordTaskId;
        FilePath = filePath;
        FileSizeBytes = fileSizeBytes;
        DurationSeconds = durationSeconds;
        DanmakuFilePath = danmakuFilePath;
        DanmakuMessageCount = Math.Max(0, danmakuMessageCount);
        FinalStatus = finalStatus;
        ErrorMessage = errorMessage;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid RecordTaskId { get; private set; }

    public RecordTask? RecordTask { get; private set; }

    public string FilePath { get; private set; } = string.Empty;

    public long? FileSizeBytes { get; private set; }

    public double? DurationSeconds { get; private set; }

    public string? DanmakuFilePath { get; private set; }

    public int DanmakuMessageCount { get; private set; }

    public RecordTaskStatus FinalStatus { get; private set; }

    public string? ErrorMessage { get; private set; }

    public RecordArtifactUploadStatus UploadStatus { get; private set; }

    public string? LastUploadProvider { get; private set; }

    public string? RemoteVideoPath { get; private set; }

    public string? RemoteDanmakuPath { get; private set; }

    public DateTimeOffset? LastUploadedAt { get; private set; }

    public string? UploadErrorMessage { get; private set; }

    public bool DeletedLocalFilesAfterUpload { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Update(
        string filePath,
        long? fileSizeBytes,
        double? durationSeconds,
        string? danmakuFilePath,
        int danmakuMessageCount,
        RecordTaskStatus finalStatus,
        string? errorMessage)
    {
        FilePath = filePath;
        FileSizeBytes = fileSizeBytes;
        DurationSeconds = durationSeconds;
        DanmakuFilePath = danmakuFilePath;
        DanmakuMessageCount = Math.Max(0, danmakuMessageCount);
        FinalStatus = finalStatus;
        ErrorMessage = errorMessage;
    }

    public void MarkUploadStarted(string provider, DateTimeOffset startedAt)
    {
        UploadStatus = RecordArtifactUploadStatus.Uploading;
        LastUploadProvider = NormalizeNullable(provider);
        LastUploadedAt = startedAt;
        UploadErrorMessage = null;
        DeletedLocalFilesAfterUpload = false;
    }

    public void MarkUploadQueued(string provider, DateTimeOffset requestedAt)
    {
        UploadStatus = RecordArtifactUploadStatus.Queued;
        LastUploadProvider = NormalizeNullable(provider);
        LastUploadedAt = requestedAt;
        UploadErrorMessage = null;
        DeletedLocalFilesAfterUpload = false;
    }

    public void ResetRemoteArtifactsForReplacement(DateTimeOffset updatedAt)
    {
        RemoteVideoPath = null;
        RemoteDanmakuPath = null;
        LastUploadedAt = updatedAt;
        UploadErrorMessage = null;
        DeletedLocalFilesAfterUpload = false;
    }

    public void MarkUploadWaitingRetry(string provider, string? errorMessage, DateTimeOffset updatedAt)
    {
        UploadStatus = RecordArtifactUploadStatus.WaitingRetry;
        LastUploadProvider = NormalizeNullable(provider);
        LastUploadedAt = updatedAt;
        UploadErrorMessage = NormalizeNullable(errorMessage);
        DeletedLocalFilesAfterUpload = false;
    }

    public void MarkRemoteVideoUploaded(string remoteVideoPath, DateTimeOffset uploadedAt)
    {
        RemoteVideoPath = NormalizeNullable(remoteVideoPath);
        LastUploadedAt = uploadedAt;
    }

    public void MarkRemoteDanmakuUploaded(string remoteDanmakuPath, DateTimeOffset uploadedAt)
    {
        RemoteDanmakuPath = NormalizeNullable(remoteDanmakuPath);
        LastUploadedAt = uploadedAt;
    }

    public void MarkUploadSucceeded(
        string provider,
        string? remoteVideoPath,
        string? remoteDanmakuPath,
        bool deletedLocalFilesAfterUpload,
        DateTimeOffset uploadedAt)
    {
        UploadStatus = RecordArtifactUploadStatus.Succeeded;
        LastUploadProvider = NormalizeNullable(provider);
        RemoteVideoPath = NormalizeNullable(remoteVideoPath);
        RemoteDanmakuPath = NormalizeNullable(remoteDanmakuPath);
        LastUploadedAt = uploadedAt;
        UploadErrorMessage = null;
        DeletedLocalFilesAfterUpload = deletedLocalFilesAfterUpload;
    }

    public void MarkUploadFailed(string provider, string? errorMessage, DateTimeOffset uploadedAt)
    {
        UploadStatus = RecordArtifactUploadStatus.Failed;
        LastUploadProvider = NormalizeNullable(provider);
        LastUploadedAt = uploadedAt;
        UploadErrorMessage = NormalizeNullable(errorMessage);
        DeletedLocalFilesAfterUpload = false;
    }

    public void ResetUploadForRecoveredArtifact()
    {
        UploadStatus = RecordArtifactUploadStatus.NotUploaded;
        LastUploadProvider = null;
        RemoteVideoPath = null;
        RemoteDanmakuPath = null;
        LastUploadedAt = null;
        UploadErrorMessage = null;
        DeletedLocalFilesAfterUpload = false;
    }

    private static string? NormalizeNullable(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
