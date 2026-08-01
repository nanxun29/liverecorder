namespace LiveRecorder.Domain.Enums;

public enum RecordArtifactUploadStatus
{
    NotUploaded = 0,
    Succeeded = 1,
    Failed = 2,
    Uploading = 3,
    Queued = 4,
    WaitingRetry = 5
}
