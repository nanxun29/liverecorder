using LiveRecorder.Application.Abstractions.Scripting;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class CompletionDispatchService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);
    private static readonly SemaphoreSlim[] SessionDispatchLocks = Enumerable.Range(0, 64)
        .Select(static _ => new SemaphoreSlim(1, 1))
        .ToArray();
    private readonly LiveRecorderDbContext _dbContext;
    private readonly IEventScriptService _eventScriptService;
    private readonly RecordUploadService _recordUploadService;
    private readonly ShortFragmentConsolidationService _shortFragmentConsolidationService;

    public CompletionDispatchService(
        LiveRecorderDbContext dbContext,
        IEventScriptService eventScriptService,
        RecordUploadService recordUploadService,
        ShortFragmentConsolidationService shortFragmentConsolidationService)
    {
        _dbContext = dbContext;
        _eventScriptService = eventScriptService;
        _recordUploadService = recordUploadService;
        _shortFragmentConsolidationService = shortFragmentConsolidationService;
    }

    public async Task<bool> TryDispatchNextAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var dispatch = await _dbContext.RecordCompletionDispatches
            .Include(item => item.RecordTask)!.ThenInclude(task => task!.LiveRoom)
            .Include(item => item.RecordTask)!.ThenInclude(task => task!.RecordSession)
            .Include(item => item.RecordTask)!.ThenInclude(task => task!.Result)
            .Where(item => item.CompletedAt == null && (!item.NextAttemptAt.HasValue || item.NextAttemptAt <= now))
            .OrderBy(static item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (dispatch is null)
        {
            return false;
        }

        await DispatchAsync(dispatch, cancellationToken);
        return true;
    }

    public async Task TryDispatchTaskAsync(Guid recordTaskId, CancellationToken cancellationToken = default)
    {
        var dispatch = await _dbContext.RecordCompletionDispatches
            .Include(item => item.RecordTask)!.ThenInclude(task => task!.LiveRoom)
            .Include(item => item.RecordTask)!.ThenInclude(task => task!.RecordSession)
            .Include(item => item.RecordTask)!.ThenInclude(task => task!.Result)
            .FirstOrDefaultAsync(item => item.RecordTaskId == recordTaskId, cancellationToken);
        if (dispatch is not null && dispatch.CompletedAt is null)
        {
            await DispatchAsync(dispatch, cancellationToken);
        }
    }

    private async Task DispatchAsync(Domain.Entities.RecordCompletionDispatch dispatch, CancellationToken cancellationToken)
    {
        var task = dispatch.RecordTask;
        if (task?.RecordSession is null || task.Result is null)
        {
            dispatch.ScheduleRetry("录制任务上下文尚未准备完成。", DateTimeOffset.UtcNow.Add(RetryDelay), DateTimeOffset.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        var dispatchLock = GetSessionDispatchLock(task.RecordSessionId);
        await dispatchLock.WaitAsync(cancellationToken);
        try
        {
            await _dbContext.Entry(dispatch).ReloadAsync(cancellationToken);
            if (dispatch.CompletedAt.HasValue)
            {
                return;
            }

            await _dbContext.Entry(task).ReloadAsync(cancellationToken);
            if (task.Result is not null)
            {
                await _dbContext.Entry(task.Result).ReloadAsync(cancellationToken);
            }

            if (task.RecordSession is not null)
            {
                await _dbContext.Entry(task.RecordSession).ReloadAsync(cancellationToken);
            }

            var consolidation = await _shortFragmentConsolidationService.PrepareDispatchAsync(task.Id, cancellationToken);
            if (consolidation.SkipDispatch)
            {
                dispatch.MarkSkipped(consolidation.Reason ?? "该分片无需独立分发。", DateTimeOffset.UtcNow);
                await _dbContext.SaveChangesAsync(cancellationToken);
                return;
            }

            if (!consolidation.CanDispatch)
            {
                var retryAt = DateTimeOffset.UtcNow.Add(consolidation.RetryDelay <= TimeSpan.Zero ? TimeSpan.FromSeconds(2) : consolidation.RetryDelay);
                dispatch.ScheduleRetry(consolidation.Reason ?? "等待短分片判定。", retryAt, DateTimeOffset.UtcNow);
                await _dbContext.SaveChangesAsync(cancellationToken);
                return;
            }

            await _dbContext.Entry(task).ReloadAsync(cancellationToken);
            await _dbContext.Entry(task).Reference(item => item.Result).LoadAsync(cancellationToken);
            var recordSession = task.RecordSession ?? throw new InvalidOperationException();
            var recordResult = task.Result ?? throw new InvalidOperationException();

            var dispatchErrors = new List<string>();
            if (!dispatch.ScriptDispatched)
            {
                try
                {
                    var scriptResult = await _eventScriptService.RunSegmentCompletedAsync(
                        task.LiveRoom,
                        recordSession,
                        task,
                        recordResult,
                        recordResult.FilePath,
                        task.EndedAt ?? DateTimeOffset.UtcNow,
                        eventId: dispatch.Id,
                        cancellationToken: cancellationToken);
                    if (scriptResult is null || scriptResult.Success)
                    {
                        dispatch.MarkScriptDispatched(DateTimeOffset.UtcNow);
                    }
                    else
                    {
                        dispatchErrors.Add($"事件脚本：{scriptResult.Message}");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    dispatchErrors.Add($"事件脚本：{ex.Message}");
                }
            }

            if (!dispatch.UploadDispatched)
            {
                try
                {
                    var uploadResult = await _recordUploadService.TryAutoUploadTaskAsync(task.Id, cancellationToken);
                    if (uploadResult is null || uploadResult.Success)
                    {
                        dispatch.MarkUploadDispatched(DateTimeOffset.UtcNow);
                    }
                    else
                    {
                        dispatchErrors.Add($"自动上传：{uploadResult.Message}");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    dispatchErrors.Add($"自动上传：{ex.Message}");
                }
            }

            if (dispatchErrors.Count > 0)
            {
                ScheduleRetryOrAbandon(dispatch, string.Join("；", dispatchErrors), DateTimeOffset.UtcNow);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            ScheduleRetryOrAbandon(dispatch, ex.Message, DateTimeOffset.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            dispatchLock.Release();
        }
    }

    internal const int MaxDispatchAttempts = 10;

    internal static TimeSpan ComputeRetryDelay(int attemptCount) => attemptCount switch
    {
        <= 0 => TimeSpan.FromMinutes(1),
        1 => TimeSpan.FromMinutes(2),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        _ => TimeSpan.FromMinutes(30)
    };

    private static void ScheduleRetryOrAbandon(
        Domain.Entities.RecordCompletionDispatch dispatch,
        string error,
        DateTimeOffset now)
    {
        if (dispatch.AttemptCount + 1 >= MaxDispatchAttempts)
        {
            dispatch.MarkSkipped($"已达到最大重试次数 ({MaxDispatchAttempts})，停止自动分发：{error}", now);
            return;
        }

        dispatch.ScheduleRetry(error, now.Add(ComputeRetryDelay(dispatch.AttemptCount)), now);
    }

    private static SemaphoreSlim GetSessionDispatchLock(Guid recordSessionId)
    {
        var hash = recordSessionId.GetHashCode() & int.MaxValue;
        return SessionDispatchLocks[hash % SessionDispatchLocks.Length];
    }
}

public sealed class CompletionDispatchBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CompletionDispatchBackgroundService> _logger;

    public CompletionDispatchBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<CompletionDispatchBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<CompletionDispatchService>();
                var processed = await service.TryDispatchNextAsync(stoppingToken);
                await Task.Delay(processed ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Completion dispatch worker iteration failed.");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }
}
