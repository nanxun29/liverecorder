using LiveRecorder.Application.Models.RecordTasks;

namespace LiveRecorder.Application.Abstractions.Recording;

/// <summary>
/// Service for reading and parsing danmaku XML files produced by the recording system.
/// </summary>
public interface IDanmakuService
{
    /// <summary>
    /// Returns parsed danmaku events for a single recording task (one segment).
    /// Returns null if the task does not exist or has no danmaku file.
    /// </summary>
    Task<DanmakuResponseDto?> GetTaskDanmakuAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns aggregated danmaku events for all tasks in a recording session.
    /// Returns null if the session does not exist or has no tasks with danmaku.
    /// Offsets for segments beyond the first are adjusted so they are relative to the session start.
    /// </summary>
    Task<SessionDanmakuResponseDto?> GetSessionDanmakuAsync(Guid recordSessionId, CancellationToken cancellationToken = default);
}
