using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace LiveRecorder.Application.Services;

public sealed class RecordSessionService
{
    private const int OverviewSessionLimit = 200;
    private const int DefaultPageSize = 20;
    private const int MaximumPageSize = 100;
    private static readonly TimeSpan GracefulDeleteTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ForcedKillTimeout = TimeSpan.FromSeconds(8);

    private readonly IRecordSessionRepository _recordSessionRepository;
    private readonly IRecordTaskRepository _recordTaskRepository;
    private readonly IRecordResultRepository _recordResultRepository;
    private readonly ISystemLogRepository _systemLogRepository;
    private readonly IFfmpegService _ffmpegService;
    private readonly StoppedOrphanRecordSessionCleanupService _stoppedOrphanRecordSessionCleanupService;
    private readonly ISystemLogService _systemLogService;
    private readonly SessionAnalyticsService _sessionAnalyticsService;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IUnitOfWork _unitOfWork;

    public RecordSessionService(
        IRecordSessionRepository recordSessionRepository,
        IRecordTaskRepository recordTaskRepository,
        IRecordResultRepository recordResultRepository,
        ISystemLogRepository systemLogRepository,
        IFfmpegService ffmpegService,
        StoppedOrphanRecordSessionCleanupService stoppedOrphanRecordSessionCleanupService,
        ISystemLogService systemLogService,
        SessionAnalyticsService sessionAnalyticsService,
        IServiceScopeFactory serviceScopeFactory,
        IUnitOfWork unitOfWork)
    {
        _recordSessionRepository = recordSessionRepository;
        _recordTaskRepository = recordTaskRepository;
        _recordResultRepository = recordResultRepository;
        _systemLogRepository = systemLogRepository;
        _ffmpegService = ffmpegService;
        _stoppedOrphanRecordSessionCleanupService = stoppedOrphanRecordSessionCleanupService;
        _systemLogService = systemLogService;
        _sessionAnalyticsService = sessionAnalyticsService;
        _serviceScopeFactory = serviceScopeFactory;
        _unitOfWork = unitOfWork;
    }

    public async Task<IReadOnlyList<RecordSessionDto>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default)
    {
        var sessions = await _recordSessionRepository.ListOverviewAsync(liveRoomId, OverviewSessionLimit, cancellationToken);
        var runtimeStates = _ffmpegService.GetTaskRuntimeStates(
            sessions.SelectMany(static item => item.RecordTasks).Select(static item => item.Id).ToArray());
        return sessions
            .OrderByDescending(static item => item.CreatedAt)
            .Select(item => RecordModelMapper.MapSession(item, runtimeStates))
            .ToList();
    }

    public async Task<RecordSessionListResponse> ListPageAsync(
        Guid? liveRoomId = null,
        string? state = null,
        string? search = null,
        int skip = 0,
        int take = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var normalizedSkip = Math.Max(0, skip);
        var normalizedTake = Math.Clamp(take, 1, MaximumPageSize);
        var (sessions, totalCount) = await _recordSessionRepository.ListPageAsync(
            liveRoomId,
            ResolveStatusFilter(state),
            search,
            normalizedSkip,
            normalizedTake,
            cancellationToken);
        var totals = await _recordSessionRepository.GetOverviewTotalsAsync(liveRoomId, cancellationToken);
        var runtimeStates = _ffmpegService.GetTaskRuntimeStates(
            sessions.SelectMany(static item => item.RecordTasks).Select(static item => item.Id).ToArray());

        return new RecordSessionListResponse
        {
            Items = sessions.Select(item => RecordModelMapper.MapSession(item, runtimeStates)).ToList(),
            TotalCount = totalCount,
            Skip = normalizedSkip,
            Take = normalizedTake,
            TotalSessionCount = totals.TotalSessionCount,
            ActiveSessionCount = totals.ActiveSessionCount,
            TotalTaskCount = totals.TotalTaskCount,
            TotalDanmakuCount = totals.TotalDanmakuCount
        };
    }

    public async Task<RecordSessionDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var session = await _recordSessionRepository.GetByIdAsync(id, cancellationToken);
        if (session is null)
        {
            return null;
        }

        if (IsActiveStatus(session.Status))
        {
            await _ffmpegService.TryReconcileInactiveSessionAsync(id, cancellationToken);
            session = await LoadSessionSnapshotAsync(id, cancellationToken);
            if (session is null)
            {
                return null;
            }
        }

        var relatedLogs = await _sessionAnalyticsService.ListRelatedLogsAsync(session, cancellationToken);
        var runtimeStates = _ffmpegService.GetTaskRuntimeStates(
            session.RecordTasks.Select(static item => item.Id).ToArray());
        return new RecordSessionDetailDto
        {
            Session = RecordModelMapper.MapSession(session, runtimeStates),
            Timeline = await _sessionAnalyticsService.BuildTimelineAsync(session, relatedLogs, cancellationToken),
            Logs = relatedLogs.Select(MapLog).ToList()
        };
    }

    public async Task<RecordSessionDto> StopAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var session = await _recordSessionRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recording session was not found.");

        if (!IsActiveStatus(session.Status))
        {
            throw new InvalidOperationException("The recording session is not running.");
        }

        session.MarkStopping(DateTimeOffset.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _ffmpegService.StopAsync(id, cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "RecordSession",
            "Stop signal sent to the recording session.",
            liveRoomId: session.LiveRoomId,
            recordSessionId: session.Id,
            cancellationToken: cancellationToken);

        var runtimeStates = _ffmpegService.GetTaskRuntimeStates(
            session.RecordTasks.Select(static item => item.Id).ToArray());
        return RecordModelMapper.MapSession(session, runtimeStates);
    }

    public async Task<DeleteCompletedRecordTasksResultDto> DeleteAsync(
        DeleteRecordSessionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await DeleteSessionsByIdsAsync(request.SessionIds, request.DeleteFiles, cancellationToken);

        if (result.DeletedSessionIds.Count > 0)
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "RecordSession",
                $"Deleted {result.DeletedSessionIds.Count} recording session(s).",
                detail: request.DeleteFiles
                    ? $"video-files={result.DeletedFilePaths.Count}; danmaku-files={result.DeletedDanmakuPaths.Count}; tasks={result.DeletedTaskIds.Count}"
                    : $"video-files=0; danmaku-files=0; tasks={result.DeletedTaskIds.Count}",
                cancellationToken: cancellationToken);
        }

        return new DeleteCompletedRecordTasksResultDto
        {
            DeletedTaskIds = result.DeletedTaskIds,
            DeletedFilePaths = result.DeletedFilePaths,
            DeletedDanmakuPaths = result.DeletedDanmakuPaths,
            DeletedSessionIds = result.DeletedSessionIds,
            Warnings = result.Warnings
        };
    }

    public async Task<DeleteCompletedRecordTasksResultDto> DeleteMissingFilesAsync(
        DeleteMissingFileRecordSessionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _stoppedOrphanRecordSessionCleanupService.CleanupAsync(cancellationToken: cancellationToken);
        await ReconcileActiveSessionsAsync(null, cancellationToken);

        var sessions = await _recordSessionRepository.ListAsync(null, cancellationToken);
        var missingFileSessionIds = sessions
            .Where(CanDeleteMissingFileSession)
            .Select(static item => item.Id)
            .Distinct()
            .ToArray();

        if (missingFileSessionIds.Length == 0)
        {
            return RecordService.CreateEmptyDeleteResult();
        }

        var result = await DeleteSessionsByIdsAsync(missingFileSessionIds, request.DeleteFiles, cancellationToken);
        return new DeleteCompletedRecordTasksResultDto
        {
            DeletedTaskIds = result.DeletedTaskIds,
            DeletedFilePaths = result.DeletedFilePaths,
            DeletedDanmakuPaths = result.DeletedDanmakuPaths,
            DeletedSessionIds = result.DeletedSessionIds,
            Warnings = result.Warnings
        };
    }

    public async Task<DeleteCompletedRecordTasksResultDto> DeleteEmptyAsync(
        bool deleteFiles,
        CancellationToken cancellationToken = default)
    {
        await _stoppedOrphanRecordSessionCleanupService.CleanupAsync(cancellationToken: cancellationToken);
        await ReconcileActiveSessionsAsync(null, cancellationToken);

        var emptySessionIds = await _systemLogRepository.ListSessionIdsWithoutTasksAsync(cancellationToken);

        if (emptySessionIds.Count == 0)
        {
            return RecordService.CreateEmptyDeleteResult();
        }

        var result = await DeleteSessionsByIdsAsync(emptySessionIds, deleteFiles, cancellationToken);
        return new DeleteCompletedRecordTasksResultDto
        {
            DeletedTaskIds = result.DeletedTaskIds,
            DeletedFilePaths = result.DeletedFilePaths,
            DeletedDanmakuPaths = result.DeletedDanmakuPaths,
            DeletedSessionIds = result.DeletedSessionIds,
            Warnings = result.Warnings
        };
    }

    public async Task<RecordSessionDeletionBatchResult> DeleteSessionsByIdsAsync(
        IReadOnlyCollection<Guid> requestedSessionIds,
        bool deleteFiles,
        CancellationToken cancellationToken = default)
    {
        var sessionIds = requestedSessionIds
            .Where(static item => item != Guid.Empty)
            .Distinct()
            .ToArray();

        if (sessionIds.Length == 0)
        {
            return new RecordSessionDeletionBatchResult
            {
                DeletedSessionIds = [],
                DeletedTaskIds = [],
                DeletedResultCount = 0,
                DeletedLogCount = 0,
                DeletedFilePaths = [],
                DeletedDanmakuPaths = [],
                Warnings = []
            };
        }

        var warnings = new List<string>();
        var deletedSessionIds = new List<Guid>();
        var deletedTaskIds = new List<Guid>();
        var deletedFilePaths = new List<string>();
        var deletedDanmakuPaths = new List<string>();
        var deletedResultCount = 0;
        var deletedLogCount = 0;

        foreach (var sessionId in sessionIds)
        {
            var session = await _recordSessionRepository.GetByIdAsync(sessionId, cancellationToken);
            if (session is null)
            {
                warnings.Add($"Session {sessionId} was not found.");
                continue;
            }

            if (IsActiveStatus(session.Status))
            {
                var stopped = await _ffmpegService.StopAndWaitAsync(
                    session.Id,
                    markAsCompletedOnExit: false,
                    GracefulDeleteTimeout,
                    cancellationToken);

                if (!stopped)
                {
                    warnings.Add($"Session {session.Id} did not stop gracefully in time. Force killing the ffmpeg process.");
                    var killed = await _ffmpegService.KillAndWaitAsync(session.Id, ForcedKillTimeout, cancellationToken);
                    if (!killed)
                    {
                        warnings.Add($"Session {session.Id} is still shutting down. It was not deleted.");
                        continue;
                    }
                }

                await _ffmpegService.TryReconcileInactiveSessionAsync(session.Id, cancellationToken);
                var sessionSnapshot = await LoadSessionSnapshotAsync(sessionId, cancellationToken);
                if (sessionSnapshot is null)
                {
                    deletedSessionIds.Add(sessionId);
                    continue;
                }

                session = sessionSnapshot;
            }

            if (session.RecordTasks.Any(task => RecordService.IsUploadProtected(task.UploadJob?.Status ?? task.Result?.UploadStatus)))
            {
                warnings.Add($"Session {session.Id} contains OpenList uploads or cleanup retries and was not deleted.");
                continue;
            }

            if (_ffmpegService.IsRunning(session.Id) || IsActiveStatus(session.Status))
            {
                warnings.Add($"Session {session.Id} is still active and could not be deleted.");
                continue;
            }

            session = await _recordSessionRepository.GetByIdAsync(sessionId, cancellationToken);
            if (session is null)
            {
                deletedSessionIds.Add(sessionId);
                continue;
            }

            var taskIds = session.RecordTasks
                .Select(static item => item.Id)
                .Distinct()
                .ToArray();

            if (deleteFiles)
            {
                string? allowedOutputRoot = null;
                try
                {
                    using var settingsScope = _serviceScopeFactory.CreateScope();
                    var settingsService = settingsScope.ServiceProvider.GetService<LiveRecorder.Application.Abstractions.Settings.ISystemSettingsService>();
                    if (settingsService is not null)
                    {
                        var settings = await settingsService.GetAsync(cancellationToken);
                        allowedOutputRoot = settings.OutputRoot;
                    }
                }
                catch
                {
                    // Fall back to default containment rules if settings cannot be resolved.
                }

                foreach (var recordTask in session.RecordTasks)
                {
                    RecordService.TryDeleteRecordOutput(
                        recordTask,
                        warnings,
                        deletedFilePaths,
                        deletedDanmakuPaths,
                        allowedOutputRoot,
                        cancellationToken);
                }
            }

            var relatedLogs = await ListRelatedLogsAsync(session.Id, taskIds, cancellationToken);
            if (relatedLogs.Count > 0)
            {
                deletedLogCount += relatedLogs.Count;
                _systemLogRepository.RemoveRange(relatedLogs);
            }

            var results = session.RecordTasks
                .Select(static item => item.Result)
                .OfType<RecordResult>()
                .ToArray();
            if (results.Length > 0)
            {
                deletedResultCount += results.Length;
                _recordResultRepository.RemoveRange(results);
            }

            if (session.RecordTasks.Count > 0)
            {
                _recordTaskRepository.RemoveRange(session.RecordTasks);
                deletedTaskIds.AddRange(taskIds);
            }

            _recordSessionRepository.Remove(session);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            deletedSessionIds.Add(session.Id);
        }

        return new RecordSessionDeletionBatchResult
        {
            DeletedSessionIds = deletedSessionIds,
            DeletedTaskIds = deletedTaskIds,
            DeletedResultCount = deletedResultCount,
            DeletedLogCount = deletedLogCount,
            DeletedFilePaths = deletedFilePaths,
            DeletedDanmakuPaths = deletedDanmakuPaths,
            Warnings = warnings
        };
    }

    private async Task ReconcileActiveSessionsAsync(Guid? liveRoomId, CancellationToken cancellationToken)
    {
        var activeIds = await _recordSessionRepository.ListActiveIdsAsync(liveRoomId, cancellationToken);

        foreach (var activeId in activeIds)
        {
            await _ffmpegService.TryReconcileInactiveSessionAsync(activeId, cancellationToken);
        }
    }

    private static bool IsActiveStatus(RecordSessionStatus status) =>
        status is RecordSessionStatus.Starting or RecordSessionStatus.Running or RecordSessionStatus.Stopping;

    internal static IReadOnlyCollection<RecordSessionStatus>? ResolveStatusFilter(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        var tokens = state.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return null;
        }

        var resolved = new HashSet<RecordSessionStatus>();
        foreach (var token in tokens)
        {
            var normalized = token.ToLowerInvariant();
            if (normalized == "all")
            {
                return null;
            }

            if (normalized == "active")
            {
                resolved.Add(RecordSessionStatus.Starting);
                resolved.Add(RecordSessionStatus.Running);
                resolved.Add(RecordSessionStatus.Stopping);
                continue;
            }

            if (Enum.TryParse<RecordSessionStatus>(token, ignoreCase: true, out var parsed) &&
                Enum.IsDefined(typeof(RecordSessionStatus), parsed))
            {
                resolved.Add(parsed);
                continue;
            }

            throw new ArgumentException(
                $"Unsupported recording session state filter '{token}'. Supported values: all, active, Pending(0), Starting(1), Running(2), Stopping(3), Completed(4), Failed(5), Stopped(6).",
                nameof(state));
        }

        return resolved.Count == 0 ? null : resolved.ToArray();
    }

    private static bool CanDeleteMissingFileSession(RecordSession session)
    {
        if (IsActiveStatus(session.Status))
        {
            return false;
        }

        if (session.RecordTasks.Count == 0)
        {
            return true;
        }

        return session.RecordTasks.All(static task => !HasExistingVideoFile(task));
    }

    private static bool HasExistingVideoFile(RecordTask task)
    {
        var candidatePath = !string.IsNullOrWhiteSpace(task.Result?.FilePath)
            ? task.Result!.FilePath
            : task.OutputFilePath;

        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            return false;
        }

        var resolvedPath = Path.IsPathRooted(candidatePath)
            ? candidatePath
            : Path.GetFullPath(candidatePath, AppContext.BaseDirectory);

        return File.Exists(resolvedPath);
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

    private async Task<RecordSession?> LoadSessionSnapshotAsync(Guid id, CancellationToken cancellationToken)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRecordSessionRepository>();
        return await repository.GetByIdAsync(id, cancellationToken);
    }

    private static Models.Logs.SystemLogDto MapLog(SystemLogEntry item) => new()
    {
        Id = item.Id,
        Level = item.Level,
        Category = item.Category,
        Message = item.Message,
        Detail = item.Detail,
        LiveRoomId = item.LiveRoomId,
        RecordSessionId = item.RecordSessionId,
        RecordTaskId = item.RecordTaskId,
        CreatedAt = item.CreatedAt
    };
}
