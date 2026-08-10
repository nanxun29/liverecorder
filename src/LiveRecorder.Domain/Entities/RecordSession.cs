using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

public class RecordSession
{
    private RecordSession()
    {
    }

    public RecordSession(
        Guid liveRoomId,
        string preferredQuality,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        LiveRoomId = liveRoomId;
        PreferredQuality = preferredQuality;
        OutputFormat = outputFormat;
        SaveMode = saveMode;
        Status = RecordSessionStatus.Pending;
        ActiveSegmentIndex = 0;
        SegmentCount = 0;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid LiveRoomId { get; private set; }

    public LiveRoom? LiveRoom { get; private set; }

    public RecordSessionStatus Status { get; private set; }

    public string PreferredQuality { get; private set; } = "origin";

    public RecordOutputFormat OutputFormat { get; private set; } = RecordOutputFormat.Mp4;

    public RecordSaveMode SaveMode { get; private set; } = RecordSaveMode.SingleFile;

    public string? StreamUrl { get; private set; }

    public string? OutputPathPattern { get; private set; }

    public int ActiveSegmentIndex { get; private set; }

    public int SegmentCount { get; private set; }

    public int? RecorderProcessId { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public ICollection<RecordTask> RecordTasks { get; private set; } = new List<RecordTask>();

    public void MarkStarting(string streamUrl, string outputPathPattern, DateTimeOffset startedAt)
    {
        StreamUrl = streamUrl;
        OutputPathPattern = outputPathPattern;
        StartedAt = startedAt;
        Status = RecordSessionStatus.Starting;
        ErrorMessage = null;
        UpdatedAt = startedAt;
    }

    public void MarkRunning(DateTimeOffset updatedAt)
    {
        Status = RecordSessionStatus.Running;
        StartedAt ??= updatedAt;
        ErrorMessage = null;
        UpdatedAt = updatedAt;
    }

    public void MarkRecovering(string reason, DateTimeOffset updatedAt)
    {
        Status = RecordSessionStatus.Starting;
        RecorderProcessId = null;
        ErrorMessage = string.IsNullOrWhiteSpace(reason) ? "[runtime-recovery]" : reason.Trim();
        UpdatedAt = updatedAt;
    }

    public void MarkStopping(DateTimeOffset updatedAt)
    {
        Status = RecordSessionStatus.Stopping;
        UpdatedAt = updatedAt;
    }

    public void MarkCompleted(DateTimeOffset endedAt)
    {
        Status = RecordSessionStatus.Completed;
        EndedAt = endedAt;
        RecorderProcessId = null;
        ErrorMessage = null;
        UpdatedAt = endedAt;
    }

    public void MarkStopped(DateTimeOffset endedAt, string? errorMessage = null)
    {
        Status = RecordSessionStatus.Stopped;
        EndedAt = endedAt;
        RecorderProcessId = null;
        ErrorMessage = errorMessage;
        UpdatedAt = endedAt;
    }

    public void MarkFailed(string errorMessage, DateTimeOffset endedAt)
    {
        Status = RecordSessionStatus.Failed;
        ErrorMessage = errorMessage;
        EndedAt = endedAt;
        RecorderProcessId = null;
        UpdatedAt = endedAt;
    }

    public void AttachProcess(int processId, DateTimeOffset updatedAt)
    {
        RecorderProcessId = processId;
        UpdatedAt = updatedAt;
    }

    public void ActivateSegment(int segmentIndex, DateTimeOffset updatedAt)
    {
        ActiveSegmentIndex = Math.Max(1, segmentIndex);
        SegmentCount = Math.Max(SegmentCount, ActiveSegmentIndex);
        UpdatedAt = updatedAt;
    }

    public void SyncSegmentCount(int segmentCount, DateTimeOffset updatedAt)
    {
        SegmentCount = Math.Max(0, segmentCount);
        if (ActiveSegmentIndex > SegmentCount)
        {
            ActiveSegmentIndex = SegmentCount;
        }

        UpdatedAt = updatedAt;
    }
}
