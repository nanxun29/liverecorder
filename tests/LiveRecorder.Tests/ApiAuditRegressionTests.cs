using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LiveRecorder.Tests;

public sealed class ApiAuditRegressionTests
{
    [Theory]
    [InlineData(480)]
    [InlineData(-480)]
    [InlineData(99999)]
    [InlineData(-99999)]
    public async Task BandwidthStatisticsService_GetDailySummaryAsync_AlwaysQueriesUtcOffsetsAndClampsExtremeOffsets(int utcOffsetMinutes)
    {
        var capturingRepo = new CapturingSystemLogRepository();
        var service = new BandwidthStatisticsService(capturingRepo);

        var summary = await service.GetDailySummaryAsync(new DateOnly(2026, 12, 30), utcOffsetMinutes);

        Assert.Null(summary);
        Assert.NotNull(capturingRepo.LastFromUtc);
        Assert.NotNull(capturingRepo.LastToUtcExclusive);
        Assert.Equal(TimeSpan.Zero, capturingRepo.LastFromUtc!.Value.Offset);
        Assert.Equal(TimeSpan.Zero, capturingRepo.LastToUtcExclusive!.Value.Offset);
        Assert.Equal(TimeSpan.FromDays(1), capturingRepo.LastToUtcExclusive.Value - capturingRepo.LastFromUtc.Value);
    }

    [Fact]
    public async Task RecordResultRepository_ListUploadStatusAsync_ClampsNegativeSkipAndTake()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"upload-clamp-{Guid.NewGuid()}")
            .Options;
        await using var dbContext = new LiveRecorderDbContext(options);
        var repository = new RecordResultRepository(dbContext);

        var items = await repository.ListUploadStatusAsync(
            uploadStatusFilter: null,
            searchQuery: null,
            skip: -10,
            take: -5);

        Assert.Empty(items);
    }

    private sealed class CapturingSystemLogRepository : ISystemLogRepository
    {
        public DateTimeOffset? LastFromUtc { get; private set; }
        public DateTimeOffset? LastToUtcExclusive { get; private set; }

        public Task AddAsync(SystemLogEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<SystemLogEntry>> ListAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SystemLogEntry>>([]);

        public Task<IReadOnlyList<SystemLogEntry>> ListByWindowAsync(
            DateTimeOffset? fromUtc = null,
            DateTimeOffset? toUtcExclusive = null,
            string? category = null,
            string? message = null,
            Guid? recordSessionId = null,
            Guid? liveRoomId = null,
            int limit = 200000,
            CancellationToken cancellationToken = default)
        {
            LastFromUtc = fromUtc;
            LastToUtcExclusive = toUtcExclusive;
            return Task.FromResult<IReadOnlyList<SystemLogEntry>>([]);
        }

        public Task<IReadOnlyList<SystemLogEntry>> ListByRecordTaskIdsAsync(IReadOnlyCollection<Guid> recordTaskIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SystemLogEntry>>([]);

        public Task<IReadOnlyList<SystemLogEntry>> ListByRecordSessionIdsAsync(IReadOnlyCollection<Guid> recordSessionIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SystemLogEntry>>([]);

        public Task<IReadOnlyList<SystemLogEntry>> ListAsync(
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            SystemLogLevel? level = null,
            string? content = null,
            int take = 200,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SystemLogEntry>>([]);

        public Task<int> CountRecentErrorsAsync(DateTimeOffset since, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public void RemoveRange(IEnumerable<SystemLogEntry> entries) { }

        public Task<IReadOnlyList<Guid>> ListSessionIdsWithoutTasksAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);
    }
}
