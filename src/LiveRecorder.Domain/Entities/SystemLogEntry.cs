using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

public class SystemLogEntry
{
    private SystemLogEntry()
    {
    }

    public SystemLogEntry(
        SystemLogLevel level,
        string category,
        string message,
        string? detail,
        Guid? liveRoomId,
        Guid? recordSessionId,
        Guid? recordTaskId,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        Level = level;
        Category = category;
        Message = message;
        Detail = detail;
        LiveRoomId = liveRoomId;
        RecordSessionId = recordSessionId;
        RecordTaskId = recordTaskId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public SystemLogLevel Level { get; private set; }

    public string Category { get; private set; } = string.Empty;

    public string Message { get; private set; } = string.Empty;

    public string? Detail { get; private set; }

    public Guid? LiveRoomId { get; private set; }

    public Guid? RecordSessionId { get; private set; }

    public Guid? RecordTaskId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
