using System.Text.Json;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RecordSessionCleanupResolver
{
    private const int CandidateBatchSize = 128;
    private readonly LiveRecorderDbContext _dbContext;
    private readonly IFfmpegService _ffmpegService;

    public RecordSessionCleanupResolver(
        LiveRecorderDbContext dbContext,
        IFfmpegService ffmpegService)
    {
        _dbContext = dbContext;
        _ffmpegService = ffmpegService;
    }

    public async Task<IReadOnlyList<Guid>> ResolveSessionIdsAsync(
        CleanupOperation operation,
        CancellationToken cancellationToken = default)
    {
        return operation.Kind switch
        {
            CleanupOperationKind.Selected => ResolveSelectedSessionIds(operation),
            CleanupOperationKind.Conditional => await ResolveConditionalSessionIdsAsync(
                Deserialize<ConditionalCleanupOperationFilters>(operation.FiltersJson),
                createdBeforeUtc: null,
                cancellationToken),
            CleanupOperationKind.Empty => await ResolveEmptySessionIdsAsync(
                createdBeforeUtc: null,
                cancellationToken),
            CleanupOperationKind.Retention => await ResolveRetentionSessionIdsAsync(
                Deserialize<RetentionCleanupOperationFilters>(operation.FiltersJson),
                cancellationToken),
            _ => []
        };
    }

    private async Task<IReadOnlyList<Guid>> ResolveRetentionSessionIdsAsync(
        RetentionCleanupOperationFilters filters,
        CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, filters.RetentionDays));
        var nonEmptySessionIds = await ResolveConditionalSessionIdsAsync(filters, cutoff, cancellationToken);
        if (filters.RequireUploadSuccess && nonEmptySessionIds.Count > 0)
        {
            nonEmptySessionIds = await _dbContext.RecordSessions
                .AsNoTracking()
                .Where(session => nonEmptySessionIds.Contains(session.Id) &&
                    _dbContext.RecordTasks
                        .Where(task => task.RecordSessionId == session.Id && !task.IsHiddenArtifactSource)
                        .All(task => task.Result != null && task.Result.UploadStatus == RecordArtifactUploadStatus.Succeeded))
                .Select(static session => session.Id)
                .ToArrayAsync(cancellationToken);
        }
        var emptySessionIds = await ResolveEmptySessionIdsAsync(cutoff, cancellationToken);

        return nonEmptySessionIds
            .Concat(emptySessionIds)
            .Distinct()
            .ToArray();
    }

    private IReadOnlyList<Guid> ResolveSelectedSessionIds(CleanupOperation operation)
    {
        var filters = Deserialize<SelectedCleanupOperationFilters>(operation.FiltersJson);
        return filters.SessionIds
            .Where(static item => item != Guid.Empty)
            .Distinct()
            .ToArray();
    }

    private async Task<IReadOnlyList<Guid>> ResolveConditionalSessionIdsAsync(
        ConditionalCleanupOperationFilters filters,
        DateTimeOffset? createdBeforeUtc,
        CancellationToken cancellationToken)
    {
        await ReconcileActiveSessionsAsync(cancellationToken);

        IQueryable<RecordSession> query = _dbContext.RecordSessions
            .AsNoTracking()
            .Where(static item => item.Status != RecordSessionStatus.Starting &&
                                  item.Status != RecordSessionStatus.Pending &&
                                  item.Status != RecordSessionStatus.Running &&
                                  item.Status != RecordSessionStatus.Stopping)
            .Where(item => !_dbContext.RecordTasks.Any(task =>
                task.RecordSessionId == item.Id && task.UploadJob != null &&
                (task.UploadJob.Status == RecordArtifactUploadStatus.Queued ||
                 task.UploadJob.Status == RecordArtifactUploadStatus.Uploading ||
                 task.UploadJob.Status == RecordArtifactUploadStatus.WaitingRetry ||
                 task.UploadJob.PendingCleanupVideoPath != null ||
                 task.UploadJob.PendingCleanupDanmakuPath != null)))
            .Where(item => _dbContext.RecordTasks.Any(task => task.RecordSessionId == item.Id && !task.IsHiddenArtifactSource));

        if (createdBeforeUtc.HasValue)
        {
            query = query.Where(item => item.CreatedAt < createdBeforeUtc.Value);
        }

        var candidateSessionIds = await query
            .OrderBy(static item => item.CreatedAt)
            .Select(static item => item.Id)
            .ToListAsync(cancellationToken);

        if (candidateSessionIds.Count == 0)
        {
            return [];
        }

        var matchedSessionIds = new List<Guid>();
        var allowedStatuses = CleanupOperationSupport.ParseTaskStatuses(filters.TaskStatuses);
        var videoFileCondition = CleanupOperationSupport.ParseVideoFileCondition(filters.VideoFileCondition);

        foreach (var batch in candidateSessionIds.Chunk(CandidateBatchSize))
        {
            var taskCandidates = await _dbContext.RecordTasks
                .AsNoTracking()
                .Where(item => batch.Contains(item.RecordSessionId) && !item.IsHiddenArtifactSource)
                .Select(item => new CleanupTaskCandidate
                {
                    SessionId = item.RecordSessionId,
                    Status = item.Status,
                    ResultFilePath = item.Result != null ? item.Result.FilePath : null,
                    OutputFilePath = item.OutputFilePath
                })
                .ToListAsync(cancellationToken);

            foreach (var group in taskCandidates.GroupBy(static item => item.SessionId))
            {
                if (MatchesAllTaskConditions(group, allowedStatuses, videoFileCondition))
                {
                    matchedSessionIds.Add(group.Key);
                }
            }
        }

        return matchedSessionIds;
    }

    private async Task<IReadOnlyList<Guid>> ResolveEmptySessionIdsAsync(
        DateTimeOffset? createdBeforeUtc,
        CancellationToken cancellationToken)
    {
        await ReconcileActiveSessionsAsync(cancellationToken);

        IQueryable<RecordSession> query = _dbContext.RecordSessions
            .AsNoTracking()
            .Where(static item => item.Status != RecordSessionStatus.Starting &&
                                  item.Status != RecordSessionStatus.Pending &&
                                  item.Status != RecordSessionStatus.Running &&
                                  item.Status != RecordSessionStatus.Stopping)
            .Where(item => !_dbContext.RecordTasks.Any(task => task.RecordSessionId == item.Id && !task.IsHiddenArtifactSource))
            .Where(item => !_dbContext.RecordTasks.Any(task =>
                task.RecordSessionId == item.Id && task.UploadJob != null &&
                (task.UploadJob.Status == RecordArtifactUploadStatus.Queued ||
                 task.UploadJob.Status == RecordArtifactUploadStatus.Uploading ||
                 task.UploadJob.Status == RecordArtifactUploadStatus.WaitingRetry ||
                 task.UploadJob.PendingCleanupVideoPath != null ||
                 task.UploadJob.PendingCleanupDanmakuPath != null)));

        if (createdBeforeUtc.HasValue)
        {
            query = query.Where(item => item.CreatedAt < createdBeforeUtc.Value);
        }

        return await query
            .OrderBy(static item => item.CreatedAt)
            .Select(static item => item.Id)
            .ToListAsync(cancellationToken);
    }

    private async Task ReconcileActiveSessionsAsync(CancellationToken cancellationToken)
    {
        var activeSessionIds = await _dbContext.RecordSessions
            .AsNoTracking()
            .Where(static item => item.Status == RecordSessionStatus.Starting ||
                                  item.Status == RecordSessionStatus.Pending ||
                                  item.Status == RecordSessionStatus.Running ||
                                  item.Status == RecordSessionStatus.Stopping)
            .Select(static item => item.Id)
            .Distinct()
            .ToListAsync(cancellationToken);

        foreach (var activeSessionId in activeSessionIds)
        {
            await _ffmpegService.TryReconcileInactiveSessionAsync(activeSessionId, cancellationToken);
        }
    }

    private static bool MatchesAllTaskConditions(
        IEnumerable<CleanupTaskCandidate> tasks,
        IReadOnlySet<RecordTaskStatus> allowedStatuses,
        CleanupVideoFileCondition videoFileCondition)
    {
        var taskList = tasks.ToList();
        if (taskList.Count == 0)
        {
            return false;
        }

        if (allowedStatuses.Count > 0 && !taskList.All(task => allowedStatuses.Contains(task.Status)))
        {
            return false;
        }

        return videoFileCondition switch
        {
            CleanupVideoFileCondition.AllMissing => taskList.All(static task => !HasExistingVideoFile(task)),
            CleanupVideoFileCondition.AllPresent => taskList.All(HasExistingVideoFile),
            _ => true
        };
    }

    private static bool HasExistingVideoFile(CleanupTaskCandidate task)
    {
        var candidatePath = !string.IsNullOrWhiteSpace(task.ResultFilePath)
            ? task.ResultFilePath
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

    private static T Deserialize<T>(string? json)
        where T : new()
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new T();
        }

        return JsonSerializer.Deserialize<T>(json, CleanupOperationSupport.JsonOptions) ?? new T();
    }
}
