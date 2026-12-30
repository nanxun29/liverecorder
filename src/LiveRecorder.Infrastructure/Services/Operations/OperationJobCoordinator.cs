using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services.Operations;

/// <summary>
/// Queue, progress and cancellation coordinator for <see cref="OperationJob"/> rows. Mirrors the
/// established <c>CleanupOperationCoordinator</c> pattern (enqueue a row, run it on a background
/// worker, poll the row) and adds the missing piece: a real cancel signal for work already running.
/// </summary>
public sealed class OperationJobCoordinator
{
    private const int MaxListSize = 100;
    private readonly LiveRecorderDbContext _dbContext;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IEnumerable<IOperationJobHandler> _handlers;
    private readonly OperationCancellationRegistry _cancellationRegistry;
    private readonly OperationJobBroadcaster _broadcaster;
    private readonly ILogger<OperationJobCoordinator> _logger;

    public OperationJobCoordinator(
        LiveRecorderDbContext dbContext,
        IServiceScopeFactory serviceScopeFactory,
        IEnumerable<IOperationJobHandler> handlers,
        OperationCancellationRegistry cancellationRegistry,
        OperationJobBroadcaster broadcaster,
        ILogger<OperationJobCoordinator> logger)
    {
        _dbContext = dbContext;
        _serviceScopeFactory = serviceScopeFactory;
        _handlers = handlers;
        _cancellationRegistry = cancellationRegistry;
        _broadcaster = broadcaster;
        _logger = logger;
    }

    public async Task<OperationJobDto> EnqueueAsync<TPayload>(
        string kind,
        TPayload payload,
        string? concurrencyKey = null,
        Guid? requestedByUserId = null,
        CancellationToken cancellationToken = default)
        where TPayload : class
    {
        return await EnqueueAsync(
            kind,
            OperationJobSupport.SerializePayload(payload),
            concurrencyKey,
            requestedByUserId,
            cancellationToken);
    }

    public async Task<OperationJobDto> EnqueueAsync(
        string kind,
        string? payloadJson,
        string? concurrencyKey = null,
        Guid? requestedByUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            throw new InvalidOperationException("操作类型不能为空。");
        }

        if (!_handlers.Any(handler => string.Equals(handler.Kind, kind, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"不支持的操作类型：{kind}。");
        }

        var normalizedKey = string.IsNullOrWhiteSpace(concurrencyKey) ? null : concurrencyKey.Trim();
        if (normalizedKey is not null)
        {
            var existing = await _dbContext.OperationJobs
                .AsNoTracking()
                .Where(item => item.ConcurrencyKey == normalizedKey &&
                               (item.Status == OperationJobStatus.Queued || item.Status == OperationJobStatus.Running))
                .OrderByDescending(static item => item.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            if (existing is not null)
            {
                return OperationJobSupport.Map(existing);
            }
        }

        var job = new OperationJob(kind, payloadJson, normalizedKey, requestedByUserId, DateTimeOffset.UtcNow);
        await _dbContext.OperationJobs.AddAsync(job, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var dto = OperationJobSupport.Map(job);
        _broadcaster.Publish(dto);
        return dto;
    }

    public async Task<OperationJobDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var job = await _dbContext.OperationJobs
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        return job is null ? null : OperationJobSupport.Map(job);
    }

    public async Task<OperationJobListResponse> ListAsync(
        bool activeOnly,
        int take,
        CancellationToken cancellationToken = default)
    {
        var limit = Math.Clamp(take, 1, MaxListSize);
        var query = _dbContext.OperationJobs.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(static item => item.Status == OperationJobStatus.Queued || item.Status == OperationJobStatus.Running);
        }

        var jobs = await query
            .OrderByDescending(static item => item.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return new OperationJobListResponse
        {
            Items = jobs.Select(OperationJobSupport.Map).ToList(),
            TotalCount = jobs.Count
        };
    }

    /// <summary>Requests cancellation. Queued work is cancelled immediately; running work is signalled.</summary>
    public async Task<OperationJobDto?> RequestCancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var job = await _dbContext.OperationJobs
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (job is null)
        {
            return null;
        }

        if (job.IsTerminal)
        {
            return OperationJobSupport.Map(job);
        }

        var now = DateTimeOffset.UtcNow;
        if (job.Status == OperationJobStatus.Queued)
        {
            job.RequestCancel(now);
            job.MarkCancelled("操作在开始执行前已被取消。", now);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            job.RequestCancel(now);
            await _dbContext.SaveChangesAsync(cancellationToken);
            _cancellationRegistry.TryCancel(job.Id);
        }

        var dto = OperationJobSupport.Map(job);
        _broadcaster.Publish(dto);
        return dto;
    }

    /// <summary>Restart recovery: interrupted work is requeued, cancelled work stays cancelled.</summary>
    public async Task RecoverInterruptedOperationsAsync(CancellationToken cancellationToken = default)
    {
        var running = await _dbContext.OperationJobs
            .Where(item => item.Status == OperationJobStatus.Running)
            .ToListAsync(cancellationToken);

        if (running.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var job in running)
        {
            if (job.CancelRequestedAt is not null)
            {
                job.MarkCancelled("操作在取消请求后被应用重启中断。", now);
            }
            else
            {
                job.Requeue("Operation was interrupted by an application restart and has been queued again.");
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> ProcessNextQueuedOperationAsync(CancellationToken cancellationToken = default)
    {
        var job = await _dbContext.OperationJobs
            .Where(static item => item.Status == OperationJobStatus.Queued)
            .OrderBy(static item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (job is null)
        {
            return false;
        }

        var claimedAt = DateTimeOffset.UtcNow;
        if (_dbContext.Database.IsRelational())
        {
            var claimed = await _dbContext.OperationJobs
                .Where(item => item.Id == job.Id &&
                               item.Status == OperationJobStatus.Queued &&
                               item.CancelRequestedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static item => item.Status, OperationJobStatus.Running)
                        .SetProperty(static item => item.StartedAt, claimedAt),
                    cancellationToken);

            if (claimed == 0)
            {
                return true;
            }

            await _dbContext.Entry(job).ReloadAsync(cancellationToken);
        }
        else
        {
            if (job.CancelRequestedAt is not null)
            {
                job.MarkCancelled("操作在开始执行前已被取消。", claimedAt);
                await _dbContext.SaveChangesAsync(cancellationToken);
                _broadcaster.Publish(OperationJobSupport.Map(job));
                return true;
            }

            job.MarkRunning(claimedAt);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        using var registration = _cancellationRegistry.Register(job.Id);

        // Re-check CancelRequestedAt after registering so a cancel arriving between
        // claim and registration is never missed.
        var cancelRequested = await _dbContext.OperationJobs
            .AsNoTracking()
            .Where(item => item.Id == job.Id)
            .Select(static item => item.CancelRequestedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (cancelRequested is not null)
        {
            await CompleteAsync(
                job.Id,
                new OperationJobProgressSnapshot(null, null, null, null, null, [], null),
                static (entity, _) => entity.MarkCancelled("操作已取消。", DateTimeOffset.UtcNow),
                CancellationToken.None);
            return true;
        }

        _broadcaster.Publish(OperationJobSupport.Map(job));

        var handler = _handlers.FirstOrDefault(item => string.Equals(item.Kind, job.Kind, StringComparison.Ordinal));
        if (handler is null)
        {
            await CompleteAsync(
                job.Id,
                new OperationJobProgressSnapshot(null, null, null, null, null, [], null),
                static (entity, _) => entity.MarkFailed("No handler is registered for this operation kind.", DateTimeOffset.UtcNow),
                CancellationToken.None);
            return true;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(registration.Token, cancellationToken);
        var context = new OperationJobExecutionContext(
            job.Id,
            job.RequestedByUserId,
            job.PayloadJson,
            (snapshot, token) => PersistProgressAsync(job.Id, snapshot, token));

        try
        {
            await handler.ExecuteAsync(context, linked.Token);
            await context.FlushAsync(CancellationToken.None);
            await CompleteAsync(
                job.Id,
                context.Snapshot(),
                static (entity, snapshot) =>
                {
                    entity.SetResult(snapshot.ResultJson);
                    entity.MarkSucceeded(DateTimeOffset.UtcNow);
                },
                CancellationToken.None);
        }
        catch (OperationCanceledException) when (registration.Token.IsCancellationRequested)
        {
            await context.FlushAsync(CancellationToken.None);
            await CompleteAsync(
                job.Id,
                context.Snapshot(),
                static (entity, _) => entity.MarkCancelled("操作已取消。", DateTimeOffset.UtcNow),
                CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Host shutdown: leave the row Running so RecoverInterruptedOperationsAsync
            // requeues it on the next startup instead of permanently cancelling it.
            await context.FlushAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Operation job {OperationJobId} ({OperationJobKind}) failed", job.Id, job.Kind);
            await context.FlushAsync(CancellationToken.None);
            await CompleteAsync(
                job.Id,
                context.Snapshot(),
                (entity, _) => entity.MarkFailed(ex.Message, DateTimeOffset.UtcNow),
                CancellationToken.None);
        }

        return true;
    }

    private async Task PersistProgressAsync(
        Guid jobId,
        OperationJobProgressSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var job = await dbContext.OperationJobs.FirstOrDefaultAsync(item => item.Id == jobId, cancellationToken);
            if (job is null || job.IsTerminal)
            {
                return;
            }

            job.ApplyProgress(
                snapshot.ProgressCurrent,
                snapshot.ProgressTotal,
                snapshot.Stage,
                snapshot.Message,
                snapshot.ProgressUnit);
            if (snapshot.Warnings.Count > 0)
            {
                job.AppendWarnings(snapshot.Warnings);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            _broadcaster.Publish(OperationJobSupport.Map(job));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to persist operation job progress");
        }
    }

    private async Task CompleteAsync(
        Guid jobId,
        OperationJobProgressSnapshot snapshot,
        Action<OperationJob, OperationJobProgressSnapshot> apply,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var job = await dbContext.OperationJobs.FirstAsync(item => item.Id == jobId, cancellationToken);
            job.ApplyProgress(
                snapshot.ProgressCurrent,
                snapshot.ProgressTotal,
                snapshot.Stage,
                snapshot.Message,
                snapshot.ProgressUnit);
            if (snapshot.Warnings.Count > 0)
            {
                job.AppendWarnings(snapshot.Warnings);
            }

            apply(job, snapshot);
            await dbContext.SaveChangesAsync(cancellationToken);
            _broadcaster.Publish(OperationJobSupport.Map(job));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to finalize operation job {OperationJobId}", jobId);
        }
    }
}
