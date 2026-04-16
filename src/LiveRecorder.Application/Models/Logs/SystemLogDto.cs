using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.Logs;

public sealed class SystemLogDto
{
    public Guid Id { get; init; }

    public required SystemLogLevel Level { get; init; }

    public required string Category { get; init; }

    public required string Message { get; init; }

    public string? Detail { get; init; }

    public Guid? LiveRoomId { get; init; }

    public Guid? RecordSessionId { get; init; }

    public Guid? RecordTaskId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
