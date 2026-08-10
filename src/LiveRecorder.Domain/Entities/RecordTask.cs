using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

public class RecordTask
{
    private RecordTask()
    {
    }

    public RecordTask(
        Guid liveRoomId,
        Guid recordSessionId,
        int segmentIndex,
        string preferredQuality,
        RecordOutputFormat outputFormat,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        LiveRoomId = liveRoomId;
        RecordSessionId = recordSessionId;
        SegmentIndex = Math.Max(1, segmentIndex);
        PreferredQuality = preferredQuality;
        OutputFormat = outputFormat;
        Status = RecordTaskStatus.Pending;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid LiveRoomId { get; private set; }

    public LiveRoom? LiveRoom { get; private set; }

    public Guid RecordSessionId { get; private set; }

    public RecordSession? RecordSession { get; private set; }

    public int SegmentIndex { get; private set; }

    public RecordTaskStatus Status { get; private set; }

    public string PreferredQuality { get; private set; } = "origin";

    public RecordOutputFormat OutputFormat { get; private set; } = RecordOutputFormat.Mp4;

    public string? StreamUrl { get; private set; }

    public string? OutputFilePath { get; private set; }

    public int? RecorderProcessId { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public double? DurationSeconds { get; private set; }

    public RecordResult? Result { get; private set; }

    public RecordUploadJob? UploadJob { get; private set; }

    public bool IsHiddenArtifactSource { get; private set; }

    public Guid? MergedIntoRecordTaskId { get; private set; }

    public void AssignToSession(Guid recordSessionId, int segmentIndex, DateTimeOffset updatedAt)
    {
        RecordSessionId = recordSessionId;
        SegmentIndex = Math.Max(1, segmentIndex);
        UpdatedAt = updatedAt;
    }

    public void MarkStarting(string streamUrl, string outputFilePath, DateTimeOffset startedAt)
    {
        StreamUrl = streamUrl;
        OutputFilePath = outputFilePath;
        StartedAt = startedAt;
        Status = RecordTaskStatus.Starting;
        ErrorMessage = null;
        UpdatedAt = startedAt;
    }

    public void AttachProcess(int processId, DateTimeOffset updatedAt)
    {
        RecorderProcessId = processId;
        UpdatedAt = updatedAt;
    }

    public void DetachProcess(DateTimeOffset updatedAt)
    {
        RecorderProcessId = null;
        UpdatedAt = updatedAt;
    }

    public void MarkRunning(DateTimeOffset updatedAt)
    {
        Status = RecordTaskStatus.Running;
        StartedAt ??= updatedAt;
        ErrorMessage = null;
        UpdatedAt = updatedAt;
    }

    public void MarkStopping(DateTimeOffset updatedAt)
    {
        Status = RecordTaskStatus.Stopping;
        UpdatedAt = updatedAt;
    }

    public void MarkProcessing(string? statusMessage, DateTimeOffset updatedAt)
    {
        Status = RecordTaskStatus.Processing;
        ErrorMessage = statusMessage;
        RecorderProcessId = null;
        UpdatedAt = updatedAt;
    }

    public void MarkCompleted(DateTimeOffset endedAt, double? durationSeconds)
    {
        Status = RecordTaskStatus.Completed;
        EndedAt = endedAt;
        DurationSeconds = durationSeconds;
        ErrorMessage = null;
        RecorderProcessId = null;
        UpdatedAt = endedAt;
    }

    public void MarkStopped(DateTimeOffset endedAt, double? durationSeconds, string? errorMessage = null)
    {
        Status = RecordTaskStatus.Stopped;
        EndedAt = endedAt;
        DurationSeconds = durationSeconds;
        ErrorMessage = errorMessage;
        RecorderProcessId = null;
        UpdatedAt = endedAt;
    }

    public void MarkFailed(string errorMessage, DateTimeOffset endedAt) =>
        MarkFailed(
            errorMessage,
            endedAt,
            StartedAt.HasValue ? Math.Max(0, (endedAt - StartedAt.Value).TotalSeconds) : null);

    public void MarkFailed(string errorMessage, DateTimeOffset endedAt, double? durationSeconds)
    {
        Status = RecordTaskStatus.Failed;
        ErrorMessage = errorMessage;
        EndedAt = endedAt;
        DurationSeconds = durationSeconds;
        RecorderProcessId = null;
        UpdatedAt = endedAt;
    }

    public void MarkMergedSource(Guid mergedIntoRecordTaskId, DateTimeOffset updatedAt)
    {
        if (mergedIntoRecordTaskId == Guid.Empty || mergedIntoRecordTaskId == Id)
        {
            throw new ArgumentException("Merged target must be another recording task.", nameof(mergedIntoRecordTaskId));
        }

        IsHiddenArtifactSource = true;
        MergedIntoRecordTaskId = mergedIntoRecordTaskId;
        RecorderProcessId = null;
        UpdatedAt = updatedAt;
    }

    public void MarkRecoveryOnly(DateTimeOffset updatedAt)
    {
        IsHiddenArtifactSource = true;
        MergedIntoRecordTaskId = null;
        RecorderProcessId = null;
        UpdatedAt = updatedAt;
    }
}
