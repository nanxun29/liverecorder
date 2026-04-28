using LiveRecorder.Application.Models.Logs;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Abstractions.Logging;

public interface ISystemLogService
{
    Task WriteAsync(
        SystemLogLevel level,
        string category,
        string message,
        string? detail = null,
        Guid? liveRoomId = null,
        Guid? recordSessionId = null,
        Guid? recordTaskId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SystemLogDto>> ListAsync(
        Guid? liveRoomId = null,
        Guid? recordSessionId = null,
        Guid? recordTaskId = null,
        SystemLogLevel? level = null,
        string? content = null,
        int take = 200,
        CancellationToken cancellationToken = default);
}
