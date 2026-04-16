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
}
