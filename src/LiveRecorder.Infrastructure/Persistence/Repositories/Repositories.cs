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
        (await _dbContext.LiveRooms.AsNoTracking().ToListAsync(cancellationToken))
        .OrderByDescending(static item => item.UpdatedAt)
        .ToList();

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
            .Where(item => ids.Contains(item.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RecordTask>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default)
    {
        IQueryable<RecordTask> query = _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .AsNoTracking();

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        var items = await query.ToListAsync(cancellationToken);
        return items
            .OrderByDescending(static item => item.CreatedAt)
            .ToList();
    }

    public async Task<IReadOnlyList<RecordTask>> ListBySessionIdAsync(Guid recordSessionId, CancellationToken cancellationToken = default)
    {
        var items = await _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .AsNoTracking()
            .Where(item => item.RecordSessionId == recordSessionId)
            .ToListAsync(cancellationToken);

        return items
            .OrderBy(static item => item.SegmentIndex)
            .ThenBy(static item => item.CreatedAt)
            .ToList();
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
            .Where(item => item.RecordSession != null && item.RecordSession.StartedAt >= startedFrom && item.RecordSession.StartedAt <= startedTo)
            .SumAsync(item => item.DurationSeconds ?? 0, cancellationToken);

    public Task<int> CountByStatusAsync(RecordTaskStatus status, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks.CountAsync(item => item.Status == status, cancellationToken);

    public Task AddAsync(RecordTask recordTask, CancellationToken cancellationToken = default) =>
        _dbContext.RecordTasks.AddAsync(recordTask, cancellationToken).AsTask();

    public void Remove(RecordTask recordTask) => _dbContext.RecordTasks.Remove(recordTask);

    public void RemoveRange(IEnumerable<RecordTask> recordTasks) => _dbContext.RecordTasks.RemoveRange(recordTasks);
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
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<IReadOnlyList<RecordSession>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default)
    {
        IQueryable<RecordSession> query = _dbContext.RecordSessions
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordTasks.OrderBy(task => task.SegmentIndex))
            .ThenInclude(item => item.Result)
            .AsNoTracking();

        if (liveRoomId.HasValue)
        {
            query = query.Where(item => item.LiveRoomId == liveRoomId.Value);
        }

        var items = await query.ToListAsync(cancellationToken);
        return items
            .OrderByDescending(static item => item.CreatedAt)
            .ToList();
    }

    public async Task<IReadOnlyCollection<Guid>> ListActiveLiveRoomIdsAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.RecordSessions
            .AsNoTracking()
            .Where(item => item.Status == RecordSessionStatus.Starting ||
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
            .FirstOrDefaultAsync(
                item => item.LiveRoomId == liveRoomId &&
                        (item.Status == RecordSessionStatus.Starting ||
                         item.Status == RecordSessionStatus.Running ||
                         item.Status == RecordSessionStatus.Stopping),
                cancellationToken);

    public Task<int> CountByStatusAsync(RecordSessionStatus status, CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions.CountAsync(item => item.Status == status, cancellationToken);

    public Task<int> CountActiveAsync(CancellationToken cancellationToken = default) =>
        _dbContext.RecordSessions.CountAsync(item =>
            item.Status == RecordSessionStatus.Starting || item.Status == RecordSessionStatus.Running, cancellationToken);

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
            .AsNoTracking()
            .Where(item => item.StartedAt >= startedFrom && item.StartedAt <= startedTo)
            .ToListAsync(cancellationToken);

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
            .Where(item => item.CreatedAt >= createdFrom && item.CreatedAt <= createdTo)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalBytes = g.Sum(item => item.FileSizeBytes ?? 0L),
                TotalDanmaku = g.Sum(item => item.DanmakuMessageCount)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return (result?.TotalBytes ?? 0L, result?.TotalDanmaku ?? 0);
    }

    public Task<int> CountPendingUploadAsync(CancellationToken cancellationToken = default) =>
        _dbContext.RecordResults.CountAsync(item => item.UploadStatus == RecordArtifactUploadStatus.NotUploaded, cancellationToken);

    public Task<long> SumPendingUploadBytesAsync(CancellationToken cancellationToken = default) =>
        _dbContext.RecordResults
            .Where(item => item.UploadStatus == RecordArtifactUploadStatus.NotUploaded)
            .SumAsync(item => item.FileSizeBytes ?? 0L, cancellationToken);

    public async Task<List<(RecordResult Result, RecordTask Task)>> ListUploadStatusAsync(
        RecordArtifactUploadStatus? uploadStatusFilter,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.RecordResults
            .Include(item => item.RecordTask!)
            .ThenInclude(task => task.LiveRoom)
            .Include(item => item.RecordTask!)
            .ThenInclude(task => task.UploadJob)
            .AsQueryable();

        if (uploadStatusFilter.HasValue)
        {
            query = query.Where(item => item.UploadStatus == uploadStatusFilter.Value);
        }

        var results = await query
            .OrderByDescending(item => item.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return results
            .Where(item => item.RecordTask is not null)
            .Select(item => (item, item.RecordTask!))
            .ToList();
    }

    public Task<int> CountUploadStatusAsync(
        RecordArtifactUploadStatus? uploadStatusFilter,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.RecordResults.AsQueryable();

        if (uploadStatusFilter.HasValue)
        {
            query = query.Where(item => item.UploadStatus == uploadStatusFilter.Value);
        }

        return query.CountAsync(cancellationToken);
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

    public Task<int> CountRecentErrorsAsync(DateTimeOffset since, CancellationToken cancellationToken = default) =>
        _dbContext.SystemLogEntries.CountAsync(item => item.Level == SystemLogLevel.Error && item.CreatedAt >= since, cancellationToken);

    public void RemoveRange(IEnumerable<SystemLogEntry> entries) => _dbContext.SystemLogEntries.RemoveRange(entries);

    public async Task<IReadOnlyList<Guid>> ListSessionIdsWithoutTasksAsync(CancellationToken cancellationToken = default)
    {
        var sessionIdsWithTasks = await _dbContext.RecordTasks
            .Select(item => item.RecordSessionId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var allSessionIds = await _dbContext.RecordSessions
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);

        return allSessionIds.Except(sessionIdsWithTasks).ToList();
    }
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

    public void Update(UserSession session) => _dbContext.UserSessions.Update(session);
}
