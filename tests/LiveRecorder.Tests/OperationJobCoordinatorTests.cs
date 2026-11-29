using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveRecorder.Tests;

/// <summary>
/// Covers the generic cancellable job queue: execution, progress/result persistence, cancel of queued
/// and running work, restart recovery and concurrency-key de-duplication.
/// </summary>
public sealed class OperationJobCoordinatorTests
{
    [Fact]
    public async Task ProcessNextQueuedOperation_generates_progress_and_result()
    {
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.RecordTaskDelete, (context, _) =>
            {
                context.Report(1, 3, "processing", "handled 1/3", "items");
                context.AddWarning("a warning");
                context.Report(3, 3, "processing", "handled 3/3", "items");
                context.SetResult(new { DeletedTaskCount = 2 });
                return Task.CompletedTask;
            }));

        var job = await harness.Coordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskDelete,
            new { TaskIds = Array.Empty<Guid>() });
        Assert.Equal(OperationJobStatuses.Queued, job.Status);

        var processed = await harness.Coordinator.ProcessNextQueuedOperationAsync();

        Assert.True(processed);
        var stored = await harness.GetJobAsync(job.Id);
        Assert.Equal(OperationJobStatus.Succeeded, stored.Status);
        Assert.NotNull(stored.StartedAt);
        Assert.NotNull(stored.CompletedAt);

        var dto = await harness.Coordinator.GetAsync(job.Id);
        Assert.NotNull(dto);
        Assert.Equal(3, dto!.ProgressCurrent);
        Assert.Equal(3, dto.ProgressTotal);
        Assert.Equal(100, dto.ProgressPercent);
        Assert.Contains("a warning", dto.Warnings);
        Assert.NotNull(dto.Result);
    }

    [Fact]
    public async Task ProcessNextQueuedOperation_records_failures_without_breaking_the_worker()
    {
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.RecordTaskDelete, (_, _) =>
                throw new InvalidOperationException("delete failed")));

        var job = await harness.Coordinator.EnqueueAsync(OperationJobKinds.RecordTaskDelete, new { });

        await harness.Coordinator.ProcessNextQueuedOperationAsync();

        var stored = await harness.GetJobAsync(job.Id);
        Assert.Equal(OperationJobStatus.Failed, stored.Status);
        Assert.Equal("delete failed", stored.ErrorMessage);
    }

    [Fact]
    public async Task RequestCancel_cancels_a_queued_job_without_running_it()
    {
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.RecordTaskDelete, (_, _) => Task.CompletedTask));

        var job = await harness.Coordinator.EnqueueAsync(OperationJobKinds.RecordTaskDelete, new { });

        var cancelled = await harness.Coordinator.RequestCancelAsync(job.Id);

        Assert.NotNull(cancelled);
        Assert.Equal(OperationJobStatuses.Cancelled, cancelled!.Status);
        Assert.False(await harness.Coordinator.ProcessNextQueuedOperationAsync());
        Assert.Equal(0, harness.Handler.InvocationCount);
    }

    [Fact]
    public async Task RequestCancel_interrupts_a_running_job_and_marks_it_cancelled()
    {
        var started = new TaskCompletionSource();
        var observedCancel = new TaskCompletionSource();
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.MediaTranscodeFile, async (_, cancellationToken) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    observedCancel.TrySetResult();
                    throw;
                }
            }));

        var job = await harness.Coordinator.EnqueueAsync(OperationJobKinds.MediaTranscodeFile, new { });
        var runTask = harness.Coordinator.ProcessNextQueuedOperationAsync();

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await harness.Coordinator.RequestCancelAsync(job.Id);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        await observedCancel.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stored = await harness.GetJobAsync(job.Id);
        Assert.Equal(OperationJobStatus.Cancelled, stored.Status);
        Assert.NotNull(stored.CancelRequestedAt);
    }

    [Fact]
    public async Task RecoverInterruptedOperations_requeues_running_jobs_and_cancels_requested_ones()
    {
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.RecordTaskDelete, (_, _) => Task.CompletedTask));

        var interrupted = new OperationJob(OperationJobKinds.RecordTaskDelete, "{}", null, null, DateTimeOffset.UtcNow);
        interrupted.MarkRunning(DateTimeOffset.UtcNow);
        var cancelRequested = new OperationJob(OperationJobKinds.RecordTaskDelete, "{}", null, null, DateTimeOffset.UtcNow);
        cancelRequested.MarkRunning(DateTimeOffset.UtcNow);
        cancelRequested.RequestCancel(DateTimeOffset.UtcNow);

        await harness.AddJobAsync(interrupted);
        await harness.AddJobAsync(cancelRequested);

        await harness.Coordinator.RecoverInterruptedOperationsAsync();

        Assert.Equal(OperationJobStatus.Queued, (await harness.GetJobAsync(interrupted.Id)).Status);
        Assert.Equal(OperationJobStatus.Cancelled, (await harness.GetJobAsync(cancelRequested.Id)).Status);
    }

    [Fact]
    public async Task Enqueue_deduplicates_active_jobs_by_concurrency_key()
    {
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.RecordTaskDelete, (_, _) => Task.CompletedTask));

        var first = await harness.Coordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskDelete,
            new { },
            concurrencyKey: "recordTasks.delete");
        var second = await harness.Coordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskDelete,
            new { },
            concurrencyKey: "recordTasks.delete");

        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task Enqueue_rejects_unknown_kinds()
    {
        await using var harness = await JobHarness.CreateAsync(() =>
            new TestJobHandler(OperationJobKinds.RecordTaskDelete, (_, _) => Task.CompletedTask));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Coordinator.EnqueueAsync("not.a.real.kind", new { }));
    }

    private sealed class TestJobHandler : IOperationJobHandler
    {
        private readonly Func<OperationJobExecutionContext, CancellationToken, Task> _execute;
        private int _invocationCount;

        public TestJobHandler(string kind, Func<OperationJobExecutionContext, CancellationToken, Task> execute)
        {
            Kind = kind;
            _execute = execute;
        }

        public string Kind { get; }

        public int InvocationCount => Volatile.Read(ref _invocationCount);

        public Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _invocationCount);
            return _execute(context, cancellationToken);
        }
    }

    private sealed class JobHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        private JobHarness(
            ServiceProvider provider,
            OperationJobCoordinator coordinator,
            TestJobHandler handler)
        {
            _provider = provider;
            Coordinator = coordinator;
            Handler = handler;
        }

        public OperationJobCoordinator Coordinator { get; }

        public TestJobHandler Handler { get; }

        public static Task<JobHarness> CreateAsync(Func<TestJobHandler> handlerFactory)
        {
            var databaseName = $"operation-jobs-{Guid.NewGuid():N}";
            var services = new ServiceCollection();
            services.AddDbContext<LiveRecorderDbContext>(options => options.UseInMemoryDatabase(databaseName));
            var provider = services.BuildServiceProvider();

            var handler = handlerFactory();
            var scope = provider.CreateScope();

            var registry = new OperationCancellationRegistry();
            var broadcaster = new OperationJobBroadcaster();
            var coordinator = new OperationJobCoordinator(
                scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>(),
                provider.GetRequiredService<IServiceScopeFactory>(),
                [handler],
                registry,
                broadcaster,
                NullLogger<OperationJobCoordinator>.Instance);

            return Task.FromResult(new JobHarness(provider, coordinator, handler));
        }

        public async Task<OperationJob> GetJobAsync(Guid id)
        {
            using var scope = _provider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            return await dbContext.OperationJobs.AsNoTracking().FirstAsync(item => item.Id == id);
        }

        public async Task AddJobAsync(OperationJob job)
        {
            using var scope = _provider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            await dbContext.OperationJobs.AddAsync(job);
            await dbContext.SaveChangesAsync();
        }

        public ValueTask DisposeAsync()
        {
            _provider.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
