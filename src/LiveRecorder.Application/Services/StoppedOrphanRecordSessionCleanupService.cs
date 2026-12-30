using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class StoppedOrphanRecordSessionCleanupService
{
    private readonly IRecordSessionRepository _recordSessionRepository;
    private readonly IRecordTaskRepository _recordTaskRepository;
    private readonly IRecordResultRepository _recordResultRepository;
    private readonly ISystemLogRepository _systemLogRepository;
    private readonly ISystemLogService _systemLogService;
    private readonly IUnitOfWork _unitOfWork;

    public StoppedOrphanRecordSessionCleanupService(
        IRecordSessionRepository recordSessionRepository,
        IRecordTaskRepository recordTaskRepository,
        IRecordResultRepository recordResultRepository,
        ISystemLogRepository systemLogRepository,
        ISystemLogService systemLogService,
        IUnitOfWork unitOfWork)
    {
        _recordSessionRepository = recordSessionRepository;
        _recordTaskRepository = recordTaskRepository;
        _recordResultRepository = recordResultRepository;
        _systemLogRepository = systemLogRepository;
        _systemLogService = systemLogService;
        _unitOfWork = unitOfWork;
    }

    public async Task<IReadOnlyList<Guid>> CleanupAsync(
        Guid? liveRoomId = null,
        bool treatMatchingLiveRoomAsMissing = false,
        CancellationToken cancellationToken = default)
    {
        var sessions = await _recordSessionRepository.ListAsync(liveRoomId, cancellationToken);
        var candidates = sessions
            .Where(item => ShouldCleanup(item, liveRoomId, treatMatchingLiveRoomAsMissing))
            .Select(static item => item.Id)
            .Distinct()
            .ToArray();

        if (candidates.Length == 0)
        {
            return [];
        }

        var cleanedSessionIds = new List<Guid>();
        foreach (var sessionId in candidates)
        {
            var trackedSession = await _recordSessionRepository.GetByIdAsync(sessionId, cancellationToken);
            if (trackedSession is null || !ShouldCleanup(trackedSession, liveRoomId, treatMatchingLiveRoomAsMissing))
            {
                continue;
            }

            var taskIds = trackedSession.RecordTasks
                .Select(static item => item.Id)
                .Distinct()
                .ToArray();
            var results = trackedSession.RecordTasks
                .Select(static item => item.Result)
                .OfType<RecordResult>()
                .ToArray();
            var relatedLogs = await ListRelatedLogsAsync(trackedSession.Id, taskIds, cancellationToken);
            var taskCount = trackedSession.RecordTasks.Count;
            var relatedLiveRoomId = trackedSession.LiveRoomId;

            var warnings = new List<string>();
            var deletedFiles = new List<string>();
            var deletedDanmaku = new List<string>();
            foreach (var task in trackedSession.RecordTasks)
            {
                RecordService.TryDeleteRecordOutput(
                    task,
                    warnings,
                    deletedFiles,
                    deletedDanmaku,
                    allowedOutputRoot: null,
                    cancellationToken);
            }

            if (relatedLogs.Count > 0)
            {
                _systemLogRepository.RemoveRange(relatedLogs);
            }

            if (results.Length > 0)
            {
                _recordResultRepository.RemoveRange(results);
            }

            if (trackedSession.RecordTasks.Count > 0)
            {
                _recordTaskRepository.RemoveRange(trackedSession.RecordTasks);
            }

            _recordSessionRepository.Remove(trackedSession);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            cleanedSessionIds.Add(trackedSession.Id);

            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "RecordSession",
                "Automatically cleaned a stopped orphan session without valid video segments.",
                detail: $"sessionId={trackedSession.Id}; taskCount={taskCount}; liveRoomId={relatedLiveRoomId}; deletedFiles={deletedFiles.Count}; deletedDanmaku={deletedDanmaku.Count}",
                cancellationToken: cancellationToken);
        }

        return cleanedSessionIds;
    }

    private async Task<IReadOnlyList<SystemLogEntry>> ListRelatedLogsAsync(
        Guid recordSessionId,
        IReadOnlyCollection<Guid> taskIds,
        CancellationToken cancellationToken)
    {
        var bySession = await _systemLogRepository.ListByRecordSessionIdsAsync([recordSessionId], cancellationToken);
        var byTask = await _systemLogRepository.ListByRecordTaskIdsAsync(taskIds, cancellationToken);

        return bySession
            .Concat(byTask)
            .GroupBy(static item => item.Id)
            .Select(static group => group.First())
            .ToArray();
    }

    private static bool ShouldCleanup(
        RecordSession session,
        Guid? liveRoomId,
        bool treatMatchingLiveRoomAsMissing)
    {
        if (session.Status != RecordSessionStatus.Stopped)
        {
            return false;
        }

        var liveRoomMissing = session.LiveRoom is null ||
                              (treatMatchingLiveRoomAsMissing &&
                               liveRoomId.HasValue &&
                               session.LiveRoomId == liveRoomId.Value);

        if (!liveRoomMissing)
        {
            return false;
        }

        return !HasAnyValidVideoSegments(session.RecordTasks);
    }

    private static bool HasAnyValidVideoSegments(IEnumerable<RecordTask> tasks)
    {
        foreach (var task in tasks)
        {
            if (!TryResolveVideoPath(task, out var absolutePath))
            {
                continue;
            }

            try
            {
                var fileInfo = new FileInfo(absolutePath);
                if (fileInfo.Exists && fileInfo.Length > 0)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore malformed or inaccessible paths and continue scanning the session.
            }
        }

        return false;
    }

    private static bool TryResolveVideoPath(RecordTask task, out string absolutePath)
    {
        var candidatePath = !string.IsNullOrWhiteSpace(task.Result?.FilePath)
            ? task.Result!.FilePath
            : task.OutputFilePath;

        if (string.IsNullOrWhiteSpace(candidatePath) || candidatePath.Contains('%'))
        {
            absolutePath = string.Empty;
            return false;
        }

        absolutePath = Path.IsPathRooted(candidatePath)
            ? candidatePath
            : Path.GetFullPath(candidatePath, AppContext.BaseDirectory);

        return true;
    }
}
