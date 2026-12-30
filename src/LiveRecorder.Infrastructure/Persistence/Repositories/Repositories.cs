using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Persistence.Repositories;

public sealed class AppSettingRepository : IAppSettingRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public AppSettingRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<AppSetting?> GetByKeyAsync(string key, CancellationToken cancellationToken = default) =>
        _dbContext.AppSettings.FirstOrDefaultAsync(item => item.Key == key, cancellationToken);

    public async Task<IReadOnlyList<AppSetting>> ListAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.AppSettings.OrderBy(static item => item.Key).ToListAsync(cancellationToken);

    public Task AddAsync(AppSetting setting, CancellationToken cancellationToken = default) =>
        _dbContext.AppSettings.AddAsync(setting, cancellationToken).AsTask();

    public void Update(AppSetting setting) => _dbContext.AppSettings.Update(setting);
}

public sealed class LiveRoomRepository : ILiveRoomRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public LiveRoomRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<LiveRoom?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.LiveRooms.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<LiveRoom?> GetByPlatformRoomIdAsync(
        LivePlatformType platformType,
        string roomId,
        CancellationToken cancellationToken = default) =>
        _dbContext.LiveRooms.FirstOrDefaultAsync(
            item => item.Platform == platformType && item.RoomId == roomId,
            cancellationToken);

    public async Task<IReadOnlyList<LiveRoom>> ListAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.LiveRooms
            .AsNoTracking()
            .OrderByDescending(static item => item.UpdatedAt)
            .ToListAsync(cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        _dbContext.LiveRooms.CountAsync(cancellationToken);

    public Task<int> CountByAvailabilityAsync(LiveRoomAvailabilityStatus status, CancellationToken cancellationToken = default) =>
        _dbContext.LiveRooms.CountAsync(item => item.AvailabilityStatus == status, cancellationToken);

    public Task AddAsync(LiveRoom liveRoom, CancellationToken cancellationToken = default) =>
        _dbContext.LiveRooms.AddAsync(liveRoom, cancellationToken).AsTask();

    public void Remove(LiveRoom liveRoom) => _dbContext.LiveRooms.Remove(liveRoom);
}

public sealed class RecordTaskRepository : IRecordTaskRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public RecordTaskRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<RecordTask?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.Result)
            .Include(item => item.UploadJob)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<IReadOnlyList<RecordTask>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.Result)
            .Include(item => item.UploadJob)
            .Where(item => ids.Contains(item.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RecordTask>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default)
    {
        IQueryable<RecordTask> query = _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .Include(item => item.UploadJob)
            .AsSplitQuery()
            .AsNoTracking();

        query = query.Where(static item => !item.IsHiddenArtifactSource);

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        return await query
            .OrderByDescending(static item => item.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RecordTask>> ListBySessionIdAsync(Guid recordSessionId, CancellationToken cancellationToken = default) =>
        await _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .Include(item => item.UploadJob)
            .AsSplitQuery()
            .AsNoTracking()
            .Where(item => item.RecordSessionId == recordSessionId)
            .OrderBy(static item => item.SegmentIndex)
            .ThenBy(static item => item.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RecordTask>> ListTranscodeCandidatesAsync(
        int take = 300,
        CancellationToken cancellationToken = default)
    {
        var normalizedTake = Math.Clamp(take, 1, 1000);
        return await _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .Include(item => item.UploadJob)
            .AsSplitQuery()
            .AsNoTracking()
            .Where(static item =>
                !item.IsHiddenArtifactSource &&
                item.OutputFormat == RecordOutputFormat.Mp4 &&
                (item.Status == RecordTaskStatus.Processing ||
                 item.Status == RecordTaskStatus.Failed ||
                 item.Status == RecordTaskStatus.Stopped ||
                 (item.Result != null && item.Result.FilePath.EndsWith(".ts"))))
            .OrderByDescending(static item => item.CreatedAt)
            .Take(normalizedTake)
            .ToListAsync(cancellationToken);
    }

    public Task<RecordTask?> GetRunningByLiveRoomIdAsync(Guid liveRoomId, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .FirstOrDefaultAsync(
                item => item.LiveRoomId == liveRoomId &&
                        (item.Status == RecordTaskStatus.Starting || item.Status == RecordTaskStatus.Running),
                cancellationToken);

    public Task<double> SumDurationSecondsAsync(DateTimeOffset startedFrom, DateTimeOffset startedTo, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks
            .Include(item => item.RecordSession)
            .Where(item => !item.IsHiddenArtifactSource && item.RecordSession != null && item.RecordSession.StartedAt >= startedFrom && item.RecordSession.StartedAt <= startedTo)
            .SumAsync(item => item.DurationSeconds ?? 0, cancellationToken);

    public Task<int> CountByStatusAsync(RecordTaskStatus status, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks.CountAsync(item => !item.IsHiddenArtifactSource && item.Status == status, cancellationToken);

    public Task AddAsync(RecordTask recordTask, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks.AddAsync(recordTask, cancellationToken).AsTask();

    public void Remove(RecordTask recordTask) => _dbContext.RecordTasks.Remove(recordTask);

    public void RemoveRange(IEnumerable<RecordTask> recordTasks) => _dbContext.RecordTasks.RemoveRange(recordTasks);
}

public sealed class OperationsMetricsRepository : IOperationsMetricsRepository
{
    private static readonly TimeSpan UploadStallThreshold = TimeSpan.FromMinutes(60);
    private readonly LiveRecorderDbContext _dbContext;

    public OperationsMetricsRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<OperationsMetricsSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var stalledBefore = now.Subtract(UploadStallThreshold);
        var oldestTranscodeUpdatedAt = await _dbContext.RecordTasks
            .AsNoTracking()
            .Where(static task => task.Status == RecordTaskStatus.Processing)
            .Select(static task => (DateTimeOffset?)task.UpdatedAt)
            .MinAsync(cancellationToken);
        var oldestUploadProgressAt = await _dbContext.RecordUploadJobs
            .AsNoTracking()
            .Where(static job => job.Status == RecordArtifactUploadStatus.Uploading)
            .Select(job => (DateTimeOffset?)(job.LastProgressAt ?? job.ExternalTaskStartedAt ?? job.UpdatedAt))
            .MinAsync(cancellationToken);
        var stalledUploadCount = await _dbContext.RecordUploadJobs.CountAsync(
            job => (job.Status == RecordArtifactUploadStatus.Queued ||
                    job.Status == RecordArtifactUploadStatus.Uploading ||
                    (job.Status == RecordArtifactUploadStatus.WaitingRetry &&
                     (!job.NextAttemptAt.HasValue || job.NextAttemptAt <= now))) &&
                   (job.LastProgressAt ?? job.ExternalTaskStartedAt ?? job.UpdatedAt) < stalledBefore,
            cancellationToken);
        var oldestActionableUploadAt = await _dbContext.RecordUploadJobs
            .AsNoTracking()
            .Where(job => job.Status == RecordArtifactUploadStatus.Queued ||
                          job.Status == RecordArtifactUploadStatus.Uploading ||
                          (job.Status == RecordArtifactUploadStatus.WaitingRetry &&
                           (!job.NextAttemptAt.HasValue || job.NextAttemptAt <= now)))
            .Select(job => (DateTimeOffset?)(job.LastProgressAt ?? job.ExternalTaskStartedAt ?? job.UpdatedAt))
            .MinAsync(cancellationToken);
        var pendingUploadRecoveryCount = await _dbContext.RecordTasks.CountAsync(
            task => (task.Status == RecordTaskStatus.Completed || task.Status == RecordTaskStatus.Stopped) &&
                    !task.IsHiddenArtifactSource &&
                    task.Result != null &&
                    task.Result.UploadStatus == RecordArtifactUploadStatus.NotUploaded &&
                    task.Result.FilePath != string.Empty,
            cancellationToken);
        var cleanupFailureCount = await _dbContext.RecordUploadJobs.CountAsync(
            static job => job.Status == RecordArtifactUploadStatus.WaitingRetry &&
                          job.CurrentArtifact == RecordUploadArtifactStage.Completed,
            cancellationToken);
        return new OperationsMetricsSnapshot(
            oldestTranscodeUpdatedAt,
            oldestUploadProgressAt,
            stalledUploadCount,
            cleanupFailureCount,
            oldestActionableUploadAt,
            pendingUploadRecoveryCount);
    }
}

public sealed class RecordSessionRepository : IRecordSessionRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public RecordSessionRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<RecordSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .Include(item => item.RecordTasks)
            .ThenInclude(item => item.UploadJob)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<IReadOnlyList<RecordSession>> GetByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .Include(item => item.RecordTasks)
            .ThenInclude(item => item.UploadJob)
            .AsSplitQuery()
            .Where(item => ids.Contains(item.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RecordSession>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default)
    {
        IQueryable<RecordSession> query = _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .Include(item => item.RecordTasks)
            .ThenInclude(item => item.UploadJob)
            .AsSplitQuery()
            .AsNoTracking();

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        return await query
            .OrderByDescending(static item => item.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RecordSession>> ListOverviewAsync(
        Guid? liveRoomId,
        int take,
        CancellationToken cancellationToken = default)
    {
        IQueryable<RecordSession> query = _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsSplitQuery()
            .AsNoTracking();

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        var recent = await query
            .OrderByDescending(static item => item.CreatedAt)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(cancellationToken);

        var recentIds = recent.Select(static item => item.Id).ToHashSet();
        var missingActiveIds = (await ListActiveIdsAsync(liveRoomId, cancellationToken))
            .Where(id => !recentIds.Contains(id))
            .ToArray();
        if (missingActiveIds.Length == 0)
        {
            return recent;
        }

        var missingActive = await _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsSplitQuery()
            .AsNoTracking()
            .Where(item => missingActiveIds.Contains(item.Id))
            .ToListAsync(cancellationToken);

        return recent
            .Concat(missingActive)
            .OrderByDescending(static item => item.CreatedAt)
            .ToList();
    }

    public async Task<(IReadOnlyList<RecordSession> Items, int TotalCount)> ListPageAsync(
        Guid? liveRoomId,
        IReadOnlyCollection<RecordSessionStatus>? statuses,
        string? search,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        var query = BuildPageQuery(liveRoomId, statuses, search);
        var totalCount = await query.CountAsync(cancellationToken);
        var normalizedSkip = Math.Max(0, skip);
        var normalizedTake = Math.Clamp(take, 1, 100);
        var items = await query
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsSplitQuery()
            .AsNoTracking()
            .OrderBy(static item =>
                item.Status == RecordSessionStatus.Pending ||
                item.Status == RecordSessionStatus.Starting ||
                item.Status == RecordSessionStatus.Running ||
                item.Status == RecordSessionStatus.Stopping
                    ? 0
                    : 1)
            .ThenByDescending(static item => item.CreatedAt)
            .Skip(normalizedSkip)
            .Take(normalizedTake)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<RecordSessionOverviewTotals> GetOverviewTotalsAsync(
        Guid? liveRoomId = null,
        CancellationToken cancellationToken = default)
    {
        IQueryable<RecordSession> sessions = _dbContext.RecordSessions.AsNoTracking();
        if (liveRoomId.HasValue)
        {
            sessions = sessions.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        var totalSessionCount = await sessions.CountAsync(cancellationToken);
        var activeSessionCount = await sessions.CountAsync(
            item => item.Status == RecordSessionStatus.Starting ||
                    item.Status == RecordSessionStatus.Running ||
                    item.Status == RecordSessionStatus.Stopping,
            cancellationToken);
        var totalTaskCount = await sessions
            .SelectMany(static item => item.RecordTasks)
            .Where(static item => !item.IsHiddenArtifactSource)
            .CountAsync(cancellationToken);
        var totalDanmakuCount = await sessions
            .SelectMany(static item => item.RecordTasks)
            .Where(static item => !item.IsHiddenArtifactSource && item.Result != null)
            .SumAsync(static item => (int?)item.Result!.DanmakuMessageCount, cancellationToken) ?? 0;

        return new RecordSessionOverviewTotals(
            totalSessionCount,
            activeSessionCount,
            totalTaskCount,
            totalDanmakuCount);
    }

    private IQueryable<RecordSession> BuildPageQuery(
        Guid? liveRoomId,
        IReadOnlyCollection<RecordSessionStatus>? statuses,
        string? search)
    {
        IQueryable<RecordSession> query = _dbContext.RecordSessions.AsNoTracking();
        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        if (statuses is { Count: > 0 })
        {
            query = query.Where(item => statuses.Contains(item.Status));
        }

        var normalizedSearch = search?.Trim().ToLower();
        if (!string.IsNullOrEmpty(normalizedSearch))
        {
            query = query.Where(item =>
                item.Id.ToString().Contains(normalizedSearch) ||
                (item.LiveRoom != null &&
                 ((item.LiveRoom.Title != null && item.LiveRoom.Title.ToLower().Contains(normalizedSearch)) ||
                  (item.LiveRoom.AnchorName != null && item.LiveRoom.AnchorName.ToLower().Contains(normalizedSearch)) ||
                  item.LiveRoom.RoomId.ToLower().Contains(normalizedSearch))) ||
                item.RecordTasks.Any(task =>
                    task.Id.ToString().Contains(normalizedSearch) ||
                    (task.OutputFilePath != null && task.OutputFilePath.ToLower().Contains(normalizedSearch))));
        }

        return query;
    }

    public async Task<IReadOnlyCollection<Guid>> ListActiveIdsAsync(
        Guid? liveRoomId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.RecordSessions
            .AsNoTracking()
            .Where(item => item.Status == RecordSessionStatus.Starting ||
                           item.Status == RecordSessionStatus.Pending ||
                           item.Status == RecordSessionStatus.Running ||
                           item.Status == RecordSessionStatus.Stopping);

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        return await query
            .OrderBy(static item => item.CreatedAt)
            .Select(static item => item.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<Guid>> ListActiveLiveRoomIdsAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.RecordSessions
            .AsNoTracking()
            .Where(item => item.Status == RecordSessionStatus.Starting ||
                           item.Status == RecordSessionStatus.Pending ||
                           item.Status == RecordSessionStatus.Running ||
                           item.Status == RecordSessionStatus.Stopping)
            .Select(item => item.LiveRoomId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public Task<RecordSession?> GetActiveByLiveRoomIdAsync(Guid liveRoomId, CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks)
            .ThenInclude(item => item.Result)
            .Include(item => item.RecordTasks)
            .ThenInclude(item => item.UploadJob)
            .FirstOrDefaultAsync(
                item => item.LiveRoomId == liveRoomId &&
                        (item.Status == RecordSessionStatus.Pending ||
                         item.Status == RecordSessionStatus.Starting ||
                         item.Status == RecordSessionStatus.Running ||
                         item.Status == RecordSessionStatus.Stopping),
                cancellationToken);

    public Task<int> CountByStatusAsync(RecordSessionStatus status, CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions.CountAsync(item => item.Status == status, cancellationToken);

    public Task<int> CountActiveAsync(CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions.CountAsync(item =>
            item.Status == RecordSessionStatus.Starting ||
            item.Status == RecordSessionStatus.Running ||
            item.Status == RecordSessionStatus.Stopping, cancellationToken);

    public async Task<IReadOnlyList<RecordSession>> ListRecentAsync(int take, CancellationToken cancellationToken = default) =>
        await _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsNoTracking()
            .OrderByDescending(item => item.CreatedAt)
            .Take(Math.Clamp(take, 1, 50))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RecordSession>> ListInDateRangeAsync(DateTimeOffset startedFrom, DateTimeOffset startedTo, CancellationToken cancellationToken = default) =>
        await _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsSplitQuery()
            .AsNoTracking()
            .Where(item => item.StartedAt >= startedFrom && item.StartedAt <= startedTo)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RecordSession>> ListOverlappingWindowAsync(
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken = default)
    {
        var startUtc = windowStartUtc.ToUniversalTime();
        var endUtc = windowEndUtc.ToUniversalTime();
        return await _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsSplitQuery()
            .AsNoTracking()
            .Where(item =>
                (item.StartedAt ?? item.CreatedAt) < endUtc &&
                (item.EndedAt == null || item.EndedAt > startUtc))
            .OrderByDescending(static item => item.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task AddAsync(RecordSession recordSession, CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions.AddAsync(recordSession, cancellationToken).AsTask();

    public void Remove(RecordSession recordSession) => _dbContext.RecordSessions.Remove(recordSession);
}

public sealed class RecordResultRepository : IRecordResultRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public RecordResultRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<RecordResult?> GetByTaskIdAsync(Guid recordTaskId, CancellationToken cancellationToken = default) =>
        _dbContext.RecordResults.FirstOrDefaultAsync(item => item.RecordTaskId == recordTaskId, cancellationToken);

    public async Task<(long TotalBytes, int TotalDanmaku)> GetTodayAggregateAsync(DateTimeOffset createdFrom, DateTimeOffset createdTo, CancellationToken cancellationToken = default)
    {
        var result = await _dbContext.RecordResults
            .AsNoTracking()
            .Where(item => item.CreatedAt >= createdFrom && item.CreatedAt <= createdTo &&
                           (item.RecordTask == null || !item.RecordTask.IsHiddenArtifactSource))
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalBytes = g.Sum(item => item.FileSizeBytes ?? 0L),
                TotalDanmaku = g.Sum(item => item.DanmakuMessageCount)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return (result?.TotalBytes ?? 0L, result?.TotalDanmaku ?? 0);
    }

    public async Task<int> CountPendingUploadAsync(CancellationToken cancellationToken = default) =>
        (await GetPendingUploadMetricsAsync(cancellationToken)).Count;

    public async Task<long> SumPendingUploadBytesAsync(CancellationToken cancellationToken = default) =>
        (await GetPendingUploadMetricsAsync(cancellationToken)).TotalBytes;

    public async Task<PendingUploadMetrics> GetPendingUploadMetricsAsync(CancellationToken cancellationToken = default)
    {
        var candidatePaths = await _dbContext.RecordResults
            .AsNoTracking()
            .Where(item => item.UploadStatus == RecordArtifactUploadStatus.NotUploaded &&
                           item.RecordTask != null &&
                           !item.RecordTask.IsHiddenArtifactSource &&
                           item.RecordTask.MergedIntoRecordTaskId == null &&
                           (item.RecordTask.Status == RecordTaskStatus.Completed ||
                            item.RecordTask.Status == RecordTaskStatus.Stopped) &&
                           item.FilePath != null &&
                           item.FilePath != string.Empty &&
                           (item.FileSizeBytes == null || item.FileSizeBytes > 0))
            .Select(item => item.FilePath)
            .ToListAsync(cancellationToken);

        var count = 0;
        long totalBytes = 0;
        foreach (var path in candidatePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length <= 0)
                {
                    continue;
                }

                count++;
                totalBytes += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return new PendingUploadMetrics(count, totalBytes);
    }

    public Task<int> CountFailedArtifactAsync(CancellationToken cancellationToken = default) =>
        _dbContext.RecordResults.CountAsync(
            item => item.UploadStatus == RecordArtifactUploadStatus.NotUploaded &&
                    item.RecordTask != null &&
                    item.RecordTask.Status == RecordTaskStatus.Failed,
            cancellationToken);

    public async Task<List<(RecordResult Result, RecordTask Task)>> ListUploadStatusAsync(
        RecordArtifactUploadStatus? uploadStatusFilter,
        string? searchQuery,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.RecordResults
            .AsNoTracking()
            .Include(item => item.RecordTask!)
            .ThenInclude(task => task.LiveRoom)
            .Include(item => item.RecordTask!)
            .ThenInclude(task => task.UploadJob)
            .AsSplitQuery()
            .AsQueryable();

        if (uploadStatusFilter.HasValue)
        {
            query = query.Where(item => item.UploadStatus == uploadStatusFilter.Value);
        }

        query = ApplyUploadSearch(query, searchQuery);

        var normalizedSkip = Math.Max(0, skip);
        var normalizedTake = Math.Clamp(take, 1, 200);
        var results = await query
            .OrderByDescending(item => item.CreatedAt)
            .Skip(normalizedSkip)
            .Take(normalizedTake)
            .ToListAsync(cancellationToken);

        return results
            .Where(item => item.RecordTask is not null)
            .Select(item => (item, item.RecordTask!))
            .ToList();
    }

    public Task<int> CountUploadStatusAsync(
        RecordArtifactUploadStatus? uploadStatusFilter,
        string? searchQuery,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.RecordResults.AsNoTracking();

        if (uploadStatusFilter.HasValue)
        {
            query = query.Where(item => item.UploadStatus == uploadStatusFilter.Value);
        }

        query = ApplyUploadSearch(query, searchQuery);

        return query.CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<RecordArtifactUploadStatus, int>> CountByUploadStatusAsync(
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.RecordResults
            .AsNoTracking()
            .GroupBy(static item => item.UploadStatus)
            .Select(static group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(static item => item.Status, static item => item.Count, cancellationToken);
    }

    private static IQueryable<RecordResult> ApplyUploadSearch(
        IQueryable<RecordResult> query,
        string? searchQuery)
    {
        var normalized = searchQuery?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return query;
        }

        var parsedTaskId = Guid.TryParse(normalized, out var taskId) ? taskId : (Guid?)null;
        return query.Where(item =>
            parsedTaskId.HasValue && item.RecordTaskId == parsedTaskId.Value ||
            item.FilePath.ToLower().Contains(normalized) ||
            item.RemoteVideoPath != null && item.RemoteVideoPath.ToLower().Contains(normalized) ||
            item.UploadErrorMessage != null && item.UploadErrorMessage.ToLower().Contains(normalized) ||
            item.RecordTask != null && item.RecordTask.LiveRoom != null &&
            ((item.RecordTask.LiveRoom.Title != null && item.RecordTask.LiveRoom.Title.ToLower().Contains(normalized)) ||
             item.RecordTask.LiveRoom.AnchorName != null && item.RecordTask.LiveRoom.AnchorName.ToLower().Contains(normalized) ||
             item.RecordTask.LiveRoom.RoomId.ToLower().Contains(normalized)));
    }

    public Task AddAsync(RecordResult recordResult, CancellationToken cancellationToken = default) =>
        _dbContext.RecordResults.AddAsync(recordResult, cancellationToken).AsTask();

    public void Update(RecordResult recordResult) => _dbContext.RecordResults.Update(recordResult);

    public void Remove(RecordResult recordResult) => _dbContext.RecordResults.Remove(recordResult);

    public void RemoveRange(IEnumerable<RecordResult> recordResults) => _dbContext.RecordResults.RemoveRange(recordResults);
}

public sealed class SystemLogRepository : ISystemLogRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public SystemLogRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task AddAsync(SystemLogEntry entry, CancellationToken cancellationToken = default) =>
        _dbContext.SystemLogEntries.AddAsync(entry, cancellationToken).AsTask();

    public async Task<IReadOnlyList<SystemLogEntry>> ListAllAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.SystemLogEntries.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SystemLogEntry>> ListByWindowAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtcExclusive = null,
        string? category = null,
        string? message = null,
        Guid? recordSessionId = null,
        Guid? liveRoomId = null,
        int limit = 200000,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.SystemLogEntries.AsNoTracking();
        if (fromUtc.HasValue)
        {
            var normalizedFromUtc = fromUtc.Value.ToUniversalTime();
            query = query.Where(item => item.CreatedAt >= normalizedFromUtc);
        }

        if (toUtcExclusive.HasValue)
        {
            var normalizedToUtc = toUtcExclusive.Value.ToUniversalTime();
            query = query.Where(item => item.CreatedAt < normalizedToUtc);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(item => item.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            query = query.Where(item => item.Message == message);
        }

        if (recordSessionId.HasValue)
        {
            query = query.Where(item => item.RecordSessionId == recordSessionId.Value);
        }

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        return await query
            .OrderBy(static item => item.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500000))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SystemLogEntry>> ListByRecordTaskIdsAsync(
        IReadOnlyCollection<Guid> recordTaskIds,
        CancellationToken cancellationToken = default)
    {
        if (recordTaskIds.Count == 0)
        {
            return [];
        }

        return await _dbContext.SystemLogEntries
            .Where(item => item.RecordTaskId.HasValue && recordTaskIds.Contains(item.RecordTaskId.Value))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SystemLogEntry>> ListByRecordSessionIdsAsync(
        IReadOnlyCollection<Guid> recordSessionIds,
        CancellationToken cancellationToken = default)
    {
        if (recordSessionIds.Count == 0)
        {
            return [];
        }

        return await _dbContext.SystemLogEntries
            .Where(item => item.RecordSessionId.HasValue && recordSessionIds.Contains(item.RecordSessionId.Value))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SystemLogEntry>> ListAsync(
        Guid? liveRoomId = null,
        Guid? recordSessionId = null,
        Guid? recordTaskId = null,
        SystemLogLevel? level = null,
        string? content = null,
        int take = 200,
        CancellationToken cancellationToken = default)
    {
        IQueryable<SystemLogEntry> query = _dbContext.SystemLogEntries.AsNoTracking();

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        if (recordTaskId.HasValue)
        {
            query = query.Where(item => item.RecordTaskId == recordTaskId.Value);
        }

        if (recordSessionId.HasValue)
        {
            query = query.Where(item => item.RecordSessionId == recordSessionId.Value);
        }

        if (level.HasValue)
        {
            query = query.Where(item => item.Level == level.Value);
        }

        if (!string.IsNullOrWhiteSpace(content))
        {
            query = query.Where(item =>
                item.Message.Contains(content) ||
                (item.Detail != null && item.Detail.Contains(content)));
        }

        return await query
            .OrderByDescending(static item => item.CreatedAt)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(cancellationToken);
    }

    public Task<int> CountRecentErrorsAsync(DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        var sinceUtc = since.ToUniversalTime();
        return _dbContext.SystemLogEntries.CountAsync(item => item.Level == SystemLogLevel.Error && item.CreatedAt >= sinceUtc, cancellationToken);
    }

    public void RemoveRange(IEnumerable<SystemLogEntry> entries) => _dbContext.SystemLogEntries.RemoveRange(entries);

    public async Task<IReadOnlyList<Guid>> ListSessionIdsWithoutTasksAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.RecordSessions
            .AsNoTracking()
            .Where(static session => !session.RecordTasks.Any())
            .Select(static session => session.Id)
            .ToListAsync(cancellationToken);
}

public sealed class UserAccountRepository : IUserAccountRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public UserAccountRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<UserAccount?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.UserAccounts.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<UserAccount?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
        _dbContext.UserAccounts.FirstOrDefaultAsync(item => item.Username == username, cancellationToken);

    public Task<UserAccount?> GetByExternalIdentityAsync(
        string provider,
        string subject,
        CancellationToken cancellationToken = default) =>
        _dbContext.UserAccounts.FirstOrDefaultAsync(
            item => item.ExternalProvider == provider && item.ExternalSubject == subject,
            cancellationToken);

    public Task<UserAccount?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        _dbContext.UserAccounts.FirstOrDefaultAsync(item => item.Email == email, cancellationToken);

    public Task<bool> UsernameExistsAsync(string username, CancellationToken cancellationToken = default) =>
        _dbContext.UserAccounts.AnyAsync(item => item.Username == username, cancellationToken);

    public Task AddAsync(UserAccount userAccount, CancellationToken cancellationToken = default) =>
        _dbContext.UserAccounts.AddAsync(userAccount, cancellationToken).AsTask();

    public void Update(UserAccount userAccount) =>
        _dbContext.UserAccounts.Update(userAccount);
}

public sealed class UserSessionRepository : IUserSessionRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public UserSessionRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<UserSession?> GetByTokenAsync(string token, CancellationToken cancellationToken = default) =>
        _dbContext.UserSessions.FirstOrDefaultAsync(item => item.Token == token, cancellationToken);

    public Task AddAsync(UserSession session, CancellationToken cancellationToken = default) =>
        _dbContext.UserSessions.AddAsync(session, cancellationToken).AsTask();

    public async Task<IReadOnlyList<UserSession>> ListActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _dbContext.UserSessions
            .Where(item => item.UserAccountId == userId && item.RevokedAt == null)
            .ToListAsync(cancellationToken);

    public void Update(UserSession session) => _dbContext.UserSessions.Update(session);
}

public sealed class ApiKeyRepository : IApiKeyRepository
{
    private readonly LiveRecorderDbContext _dbContext;

    public ApiKeyRepository(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ApiKey>> ListByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _dbContext.ApiKeys
            .AsNoTracking()
            .Where(item => item.UserAccountId == userId && item.RevokedAt == null)
            .OrderByDescending(static item => item.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<ApiKey?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.ApiKeys.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<ApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancellationToken = default) =>
        _dbContext.ApiKeys
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.KeyHash == keyHash, cancellationToken);

    public Task AddAsync(ApiKey apiKey, CancellationToken cancellationToken = default) =>
        _dbContext.ApiKeys.AddAsync(apiKey, cancellationToken).AsTask();

    public void Update(ApiKey apiKey) => _dbContext.ApiKeys.Update(apiKey);

    public async Task RecordUsageAsync(
        Guid id,
        DateTimeOffset usedAt,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        var normalizedIp = string.IsNullOrWhiteSpace(remoteIp)
            ? null
            : remoteIp.Trim().Length > 64
                ? remoteIp.Trim()[..64]
                : remoteIp.Trim();

        if (_dbContext.Database.IsRelational())
        {
            await _dbContext.ApiKeys
                .Where(item => item.Id == id)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static item => item.LastUsedAt, usedAt)
                        .SetProperty(static item => item.LastUsedIp, normalizedIp),
                    cancellationToken);
            return;
        }

        var existing = await _dbContext.ApiKeys.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (existing is null)
        {
            return;
        }

        existing.RecordUsage(usedAt, normalizedIp);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
