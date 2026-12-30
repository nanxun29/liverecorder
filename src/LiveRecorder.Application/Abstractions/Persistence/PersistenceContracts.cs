using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Abstractions.Persistence;

public interface IAppSettingRepository
{
    Task<AppSetting?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AppSetting>> ListAsync(CancellationToken cancellationToken = default);

    Task AddAsync(AppSetting setting, CancellationToken cancellationToken = default);

    void Update(AppSetting setting);
}

public interface ILiveRoomRepository
{
    Task<LiveRoom?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<LiveRoom?> GetByPlatformRoomIdAsync(
        LivePlatformType platformType,
        string roomId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LiveRoom>> ListAsync(CancellationToken cancellationToken = default);

    Task<int> CountAsync(CancellationToken cancellationToken = default);

    Task<int> CountByAvailabilityAsync(LiveRoomAvailabilityStatus status, CancellationToken cancellationToken = default);

    Task AddAsync(LiveRoom liveRoom, CancellationToken cancellationToken = default);

    void Remove(LiveRoom liveRoom);
}

public interface IRecordTaskRepository
{
    Task<RecordTask?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordTask>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordTask>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordTask>> ListBySessionIdAsync(Guid recordSessionId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordTask>> ListTranscodeCandidatesAsync(int take = 300, CancellationToken cancellationToken = default);

    Task<RecordTask?> GetRunningByLiveRoomIdAsync(Guid liveRoomId, CancellationToken cancellationToken = default);

    Task<double> SumDurationSecondsAsync(DateTimeOffset startedFrom, DateTimeOffset startedTo, CancellationToken cancellationToken = default);

    Task<int> CountByStatusAsync(RecordTaskStatus status, CancellationToken cancellationToken = default);

    Task AddAsync(RecordTask recordTask, CancellationToken cancellationToken = default);

    void Remove(RecordTask recordTask);

    void RemoveRange(IEnumerable<RecordTask> recordTasks);
}

public interface IRecordSessionRepository
{
    Task<RecordSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordSession>> GetByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordSession>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordSession>> ListOverviewAsync(Guid? liveRoomId, int take, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<RecordSession> Items, int TotalCount)> ListPageAsync(
        Guid? liveRoomId,
        IReadOnlyCollection<RecordSessionStatus>? statuses,
        string? search,
        int skip,
        int take,
        CancellationToken cancellationToken = default);

    Task<RecordSessionOverviewTotals> GetOverviewTotalsAsync(
        Guid? liveRoomId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<Guid>> ListActiveIdsAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<Guid>> ListActiveLiveRoomIdsAsync(CancellationToken cancellationToken = default);

    Task<RecordSession?> GetActiveByLiveRoomIdAsync(Guid liveRoomId, CancellationToken cancellationToken = default);

    Task<int> CountByStatusAsync(RecordSessionStatus status, CancellationToken cancellationToken = default);

    Task<int> CountActiveAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordSession>> ListRecentAsync(int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordSession>> ListInDateRangeAsync(DateTimeOffset startedFrom, DateTimeOffset startedTo, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordSession>> ListOverlappingWindowAsync(DateTimeOffset windowStartUtc, DateTimeOffset windowEndUtc, CancellationToken cancellationToken = default);

    Task AddAsync(RecordSession recordSession, CancellationToken cancellationToken = default);

    void Remove(RecordSession recordSession);
}

public sealed record RecordSessionOverviewTotals(
    int TotalSessionCount,
    int ActiveSessionCount,
    int TotalTaskCount,
    int TotalDanmakuCount);

public interface IRecordResultRepository
{
    Task<RecordResult?> GetByTaskIdAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    Task<(long TotalBytes, int TotalDanmaku)> GetTodayAggregateAsync(DateTimeOffset createdFrom, DateTimeOffset createdTo, CancellationToken cancellationToken = default);

    Task<int> CountPendingUploadAsync(CancellationToken cancellationToken = default);

    Task<long> SumPendingUploadBytesAsync(CancellationToken cancellationToken = default);

    Task<PendingUploadMetrics> GetPendingUploadMetricsAsync(CancellationToken cancellationToken = default);

    Task<int> CountFailedArtifactAsync(CancellationToken cancellationToken = default);

    Task<List<(RecordResult Result, RecordTask Task)>> ListUploadStatusAsync(
        RecordArtifactUploadStatus? uploadStatusFilter,
        string? query,
        int skip,
        int take,
        CancellationToken cancellationToken = default);

    Task<int> CountUploadStatusAsync(
        RecordArtifactUploadStatus? uploadStatusFilter,
        string? query,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<RecordArtifactUploadStatus, int>> CountByUploadStatusAsync(
        CancellationToken cancellationToken = default);

    Task AddAsync(RecordResult recordResult, CancellationToken cancellationToken = default);

    void Update(RecordResult recordResult);

    void Remove(RecordResult recordResult);

    void RemoveRange(IEnumerable<RecordResult> recordResults);
}

public interface ISystemLogRepository
{
    Task AddAsync(SystemLogEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SystemLogEntry>> ListAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Bounded, server side filtered log query. Analytics endpoints used <see cref="ListAllAsync"/>
    /// and filtered in memory, which loaded the whole log table into a request.
    /// </summary>
    Task<IReadOnlyList<SystemLogEntry>> ListByWindowAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtcExclusive = null,
        string? category = null,
        string? message = null,
        Guid? recordSessionId = null,
        Guid? liveRoomId = null,
        int limit = 200000,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SystemLogEntry>> ListByRecordTaskIdsAsync(
        IReadOnlyCollection<Guid> recordTaskIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SystemLogEntry>> ListByRecordSessionIdsAsync(
        IReadOnlyCollection<Guid> recordSessionIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SystemLogEntry>> ListAsync(
        Guid? liveRoomId = null,
        Guid? recordSessionId = null,
        Guid? recordTaskId = null,
        SystemLogLevel? level = null,
        string? content = null,
        int take = 200,
        CancellationToken cancellationToken = default);

    Task<int> CountRecentErrorsAsync(DateTimeOffset since, CancellationToken cancellationToken = default);

    void RemoveRange(IEnumerable<SystemLogEntry> entries);

    Task<IReadOnlyList<Guid>> ListSessionIdsWithoutTasksAsync(CancellationToken cancellationToken = default);
}

public interface IOperationsMetricsRepository
{
    Task<OperationsMetricsSnapshot> GetAsync(CancellationToken cancellationToken = default);
}

public sealed record OperationsMetricsSnapshot(
    DateTimeOffset? OldestTranscodeUpdatedAt,
    DateTimeOffset? OldestUploadProgressAt,
    int StalledUploadCount,
    int CleanupFailureCount,
    DateTimeOffset? OldestActionableUploadAt,
    int PendingUploadRecoveryCount);

public interface IUserAccountRepository
{
    Task<UserAccount?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UserAccount?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default);

    Task<UserAccount?> GetByExternalIdentityAsync(
        string provider,
        string subject,
        CancellationToken cancellationToken = default);

    Task<UserAccount?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<bool> UsernameExistsAsync(string username, CancellationToken cancellationToken = default);

    Task AddAsync(UserAccount userAccount, CancellationToken cancellationToken = default);

    void Update(UserAccount userAccount);
}

public interface IUserSessionRepository
{
    Task<UserSession?> GetByTokenAsync(string token, CancellationToken cancellationToken = default);

    Task AddAsync(UserSession session, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserSession>> ListActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);

    void Update(UserSession session);
}

public sealed record PendingUploadMetrics(int Count, long TotalBytes);

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
