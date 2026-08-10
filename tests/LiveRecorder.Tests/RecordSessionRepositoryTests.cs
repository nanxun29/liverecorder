using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Tests;

public sealed class RecordSessionRepositoryTests
{
    [Fact]
    public async Task Overview_IsBoundedButAlwaysIncludesOlderActiveSessions()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"record-session-overview-{Guid.NewGuid():N}")
            .Options;
        await using var context = new LiveRecorderDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var room = new LiveRoom(
            LivePlatformType.Douyin,
            "https://live.example/room",
            "room-1",
            "https://live.example/room",
            now.AddDays(-2));
        var oldActive = new RecordSession(
            room.Id,
            "origin",
            RecordOutputFormat.Mp4,
            RecordSaveMode.Segmented,
            now.AddDays(-1));
        oldActive.MarkStarting("https://stream.example/live", "/records/active.mp4", now.AddDays(-1));
        oldActive.MarkRunning(now.AddDays(-1));

        var completed = Enumerable.Range(0, 205)
            .Select(index =>
            {
                var createdAt = now.AddMinutes(index);
                var session = new RecordSession(
                    room.Id,
                    "origin",
                    RecordOutputFormat.Mp4,
                    RecordSaveMode.Segmented,
                    createdAt);
                session.MarkCompleted(createdAt.AddMinutes(1));
                return session;
            })
            .ToArray();
        context.Add(room);
        context.Add(oldActive);
        context.AddRange(completed);
        await context.SaveChangesAsync();

        var repository = new RecordSessionRepository(context);
        var overview = await repository.ListOverviewAsync(null, 200);
        var activeIds = await repository.ListActiveIdsAsync();

        Assert.Equal(201, overview.Count);
        Assert.Contains(overview, item => item.Id == oldActive.Id);
        Assert.Equal([oldActive.Id], activeIds);
        Assert.True(overview.SequenceEqual(overview.OrderByDescending(static item => item.CreatedAt)));
    }

    [Fact]
    public async Task Page_IsBoundedFilterableAndReturnsGlobalTotals()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"record-session-page-{Guid.NewGuid():N}")
            .Options;
        await using var context = new LiveRecorderDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var room = new LiveRoom(
            LivePlatformType.Douyin,
            "https://live.example/page-room",
            "page-room",
            "https://live.example/page-room",
            now.AddDays(-3));
        room.UpdateMetadata("分页测试直播间", "分页主播", null, null, null, now.AddDays(-3));

        var oldActive = new RecordSession(
            room.Id,
            "origin",
            RecordOutputFormat.Mp4,
            RecordSaveMode.Segmented,
            now.AddDays(-2));
        oldActive.MarkStarting("https://stream.example/live", "/records/active.mp4", now.AddDays(-2));
        oldActive.MarkRunning(now.AddDays(-2));

        var completed = Enumerable.Range(0, 29)
            .Select(index =>
            {
                var createdAt = now.AddMinutes(index);
                var session = new RecordSession(
                    room.Id,
                    "origin",
                    RecordOutputFormat.Mp4,
                    RecordSaveMode.Segmented,
                    createdAt);
                session.MarkCompleted(createdAt.AddMinutes(1));
                return session;
            })
            .ToArray();
        var searchableTask = new RecordTask(
            room.Id,
            completed[0].Id,
            1,
            "origin",
            RecordOutputFormat.Mp4,
            now);
        searchableTask.MarkStarting("https://stream.example/archive", "/records/needle-video.mp4", now);
        searchableTask.MarkCompleted(now.AddMinutes(1), 60);
        var result = new RecordResult(
            searchableTask.Id,
            "/records/needle-video.mp4",
            1024,
            60,
            "/records/needle-video.xml",
            37,
            RecordTaskStatus.Completed,
            null,
            now.AddMinutes(1));

        context.Add(room);
        context.Add(oldActive);
        context.AddRange(completed);
        context.Add(searchableTask);
        context.Add(result);
        await context.SaveChangesAsync();

        var repository = new RecordSessionRepository(context);
        var firstPage = await repository.ListPageAsync(null, null, null, 0, 10);
        var completedPage = await repository.ListPageAsync(
            null,
            [RecordSessionStatus.Completed],
            null,
            0,
            10);
        var searchPage = await repository.ListPageAsync(null, null, "needle-video", 0, 10);
        var totals = await repository.GetOverviewTotalsAsync();

        Assert.Equal(30, firstPage.TotalCount);
        Assert.Equal(10, firstPage.Items.Count);
        Assert.Equal(oldActive.Id, firstPage.Items[0].Id);
        Assert.Equal("分页主播", firstPage.Items[0].LiveRoom?.AnchorName);
        Assert.Equal(29, completedPage.TotalCount);
        Assert.DoesNotContain(completedPage.Items, item => item.Id == oldActive.Id);
        Assert.Single(searchPage.Items);
        Assert.Equal(completed[0].Id, searchPage.Items[0].Id);
        Assert.Equal(new RecordSessionOverviewTotals(30, 1, 1, 37), totals);
    }

    [Fact]
    public async Task TrackedBatchLookup_ReusesLiveRoomAfterTasksAreDeleted()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"record-session-delete-{Guid.NewGuid():N}")
            .Options;
        await using var context = new LiveRecorderDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var room = new LiveRoom(
            LivePlatformType.Douyin,
            "https://live.example/delete-room",
            "delete-room",
            "https://live.example/delete-room",
            now.AddHours(-2));
        var sessions = Enumerable.Range(0, 2)
            .Select(index =>
            {
                var createdAt = now.AddMinutes(index - 10);
                var session = new RecordSession(
                    room.Id,
                    "origin",
                    RecordOutputFormat.Mp4,
                    RecordSaveMode.Segmented,
                    createdAt);
                session.MarkCompleted(createdAt.AddMinutes(1));
                return session;
            })
            .ToArray();
        var tasks = sessions
            .Select((session, index) =>
            {
                var task = new RecordTask(
                    room.Id,
                    session.Id,
                    1,
                    "origin",
                    RecordOutputFormat.Mp4,
                    now.AddMinutes(index - 10));
                task.MarkStarting(
                    "https://stream.example/archive",
                    $"/records/delete-{index}.mp4",
                    now.AddMinutes(index - 10));
                task.MarkFailed("invalid media", now.AddMinutes(index - 9), durationSeconds: null);
                return task;
            })
            .ToArray();

        context.Add(room);
        context.AddRange(sessions);
        context.AddRange(tasks);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var taskRepository = new RecordTaskRepository(context);
        var sessionRepository = new RecordSessionRepository(context);
        var trackedTasks = await taskRepository.GetByIdsAsync(tasks.Select(static item => item.Id).ToArray());
        var trackedRoom = Assert.Single(trackedTasks.Select(static item => item.LiveRoom).Distinct());
        taskRepository.RemoveRange(trackedTasks);
        await context.SaveChangesAsync();

        var trackedSessions = await sessionRepository.GetByIdsAsync(
            sessions.Select(static item => item.Id).ToArray());

        Assert.Equal(2, trackedSessions.Count);
        Assert.All(trackedSessions, session =>
        {
            Assert.Same(trackedRoom, session.LiveRoom);
            Assert.Empty(session.RecordTasks);
            sessionRepository.Remove(session);
        });
        await context.SaveChangesAsync();

        Assert.Empty(await context.RecordSessions.ToListAsync());
        Assert.Empty(await context.RecordTasks.ToListAsync());
        Assert.Single(await context.LiveRooms.ToListAsync());
    }
}
