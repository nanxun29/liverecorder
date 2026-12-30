using System.Text.Json;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class CleanupOperationCoordinator
{
    private const int SessionDeleteBatchSize = 32;
    private readonly LiveRecorderDbContext _dbContext;
    private readonly RecordSessionCleanupResolver _cleanupResolver;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly OperationCancellationRegistry _cancellationRegistry;
    private readonly ILogger<CleanupOperationCoordinator> _logger;

    public CleanupOperationCoordinator(
        LiveRecorderDbContext dbContext,
        RecordSessionCleanupResolver cleanupResolver,
        IServiceScopeFactory serviceScopeFactory,
        OperationCancellationRegistry cancellationRegistry,
        ILogger<CleanupOperationCoordinator> logger)
    {
        _dbContext = dbContext;
        _cleanupResolver = cleanupResolver;
        _serviceScopeFactory = serviceScopeFactory;
        _cancellationRegistry = cancellationRegistry;
        _logger = logger;
    }

    public async Task<CleanupOperationDto> EnqueueSelectedAsync(
        DeleteRecordSessionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var operation = new CleanupOperation(
            CleanupOperationKind.Selected,
            request.DeleteFiles,
            JsonSerializer.Serialize(
                new SelectedCleanupOperationFilters
                {
                    SessionIds = request.SessionIds
                },
                CleanupOperationSupport.JsonOptions),
            DateTimeOffset.UtcNow);

        await _dbContext.CleanupOperations.AddAsync(operation, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return CleanupOperationSupport.Map(operation);
    }

    public async Task<CleanupOperationDto> EnqueueConditionalAsync(
        DeleteConditionalSessionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var operation = new CleanupOperation(
            CleanupOperationKind.Conditional,
            request.DeleteFiles,
            JsonSerializer.Serialize(
                new ConditionalCleanupOperationFilters
                {
                    VideoFileCondition = request.VideoFileCondition,
                    TaskStatuses = request.TaskStatuses
                },
                CleanupOperationSupport.JsonOptions),
            DateTimeOffset.UtcNow);

        await _dbContext.CleanupOperations.AddAsync(operation, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return CleanupOperationSupport.Map(operation);
    }

    public async Task<CleanupOperationDto> EnqueueEmptyAsync(
        DeleteEmptyRecordSessionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var operation = new CleanupOperation(
            CleanupOperationKind.Empty,
            request.DeleteFiles,
            JsonSerializer.Serialize(new EmptyCleanupOperationFilters(), CleanupOperationSupport.JsonOptions),
            DateTimeOffset.UtcNow);

        await _dbContext.CleanupOperations.AddAsync(operation, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return CleanupOperationSupport.Map(operation);
    }

    public async Task<CleanupOperationDto> EnqueueRetentionAsync(
        SystemSettingsDto settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var existing = await _dbContext.CleanupOperations
            .AsNoTracking()
            .Where(item => item.Kind == CleanupOperationKind.Retention &&
                           (item.Status == CleanupOperationStatus.Queued || item.Status == CleanupOperationStatus.Running))
            .OrderByDescending(static item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            return CleanupOperationSupport.Map(existing);
        }

        var operation = new CleanupOperation(
            CleanupOperationKind.Retention,
            settings.RetentionDeleteFiles,
            JsonSerializer.Serialize(
                new RetentionCleanupOperationFilters
                {
                    RetentionDays = settings.RetentionDays,
                    RequireUploadSuccess = settings.RetentionRequireUploadSuccess,
                    VideoFileCondition = settings.RetentionVideoFileCondition,
                    TaskStatuses = settings.RetentionTaskStatuses
                },
                CleanupOperationSupport.JsonOptions),
            DateTimeOffset.UtcNow);

        await _dbContext.CleanupOperations.AddAsync(operation, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return CleanupOperationSupport.Map(operation);
    }

    public async Task<CleanupOperationDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var operation = await _dbContext.CleanupOperations
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        return operation is null ? null : CleanupOperationSupport.Map(operation);
    }

    public async Task RequeueRunningOperationsAsync(CancellationToken cancellationToken = default)
    {
        var runningOperations = await _dbContext.CleanupOperations
            .Where(item => item.Status == CleanupOperationStatus.Running)
            .ToListAsync(cancellationToken);

        if (runningOperations.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var operation in runningOperations)
        {
            if (operation.CancelRequestedAt is not null)
            {
                operation.MarkCancelled(now);
                continue;
            }

            operation.Requeue("Cleanup operation was interrupted by an application restart and has been queued again.");
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Requests cancellation of a cleanup operation (queued rows stop immediately).</summary>
    public async Task<CleanupOperationDto?> RequestCancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var operation = await _dbContext.CleanupOperations
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (operation is null)
        {
            return null;
        }

        if (operation.IsTerminal)
        {
            return CleanupOperationSupport.Map(operation);
        }

        var now = DateTimeOffset.UtcNow;
        operation.RequestCancel(now);
        if (operation.Status == CleanupOperationStatus.Queued)
        {
            operation.MarkCancelled(now);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        if (operation.Status == CleanupOperationStatus.Running)
        {
            _cancellationRegistry.TryCancel(operation.Id);
        }

        return CleanupOperationSupport.Map(operation);
    }

    public async Task<bool> ProcessNextQueuedOperationAsync(CancellationToken cancellationToken = default)
    {
        var operation = await _dbContext.CleanupOperations
            .OrderBy(static item => item.CreatedAt)
            .FirstOrDefaultAsync(item => item.Status == CleanupOperationStatus.Queued, cancellationToken);

        if (operation is null)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (_dbContext.Database.IsRelational())
        {
            var claimed = await _dbContext.CleanupOperations
                .Where(item => item.Id == operation.Id &&
                               item.Status == CleanupOperationStatus.Queued &&
                               item.CancelRequestedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static item => item.Status, CleanupOperationStatus.Running)
                        .SetProperty(static item => item.StartedAt, now),
                    cancellationToken);

            if (claimed == 0)
            {
                return true;
            }

            await _dbContext.Entry(operation).ReloadAsync(cancellationToken);
        }
        else
        {
            if (operation.CancelRequestedAt is not null)
            {
                operation.MarkCancelled(now);
                await _dbContext.SaveChangesAsync(cancellationToken);
                return true;
            }

            operation.MarkRunning(now);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        using var registration = _cancellationRegistry.Register(operation.Id);

        var cancelRequested = await _dbContext.CleanupOperations
            .AsNoTracking()
            .Where(item => item.Id == operation.Id)
            .Select(static item => item.CancelRequestedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (cancelRequested is not null)
        {
            await MarkCancelledAsync(operation.Id);
            return true;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(registration.Token, cancellationToken);
        var operationToken = linked.Token;

        try
        {
            var sessionIds = await _cleanupResolver.ResolveSessionIdsAsync(operation, operationToken);
            operation.SetTotalSessionCount(sessionIds.Count);
            await _dbContext.SaveChangesAsync(operationToken);

            foreach (var batch in sessionIds.Chunk(SessionDeleteBatchSize))
            {
                operationToken.ThrowIfCancellationRequested();

                using var batchScope = _serviceScopeFactory.CreateScope();
                var batchDbContext = batchScope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
                var recordSessionService = batchScope.ServiceProvider.GetRequiredService<RecordSessionService>();
                var trackedOperation = await batchDbContext.CleanupOperations
                    .FirstAsync(item => item.Id == operation.Id, operationToken);

                var batchResult = await recordSessionService.DeleteSessionsByIdsAsync(batch, trackedOperation.DeleteFiles, operationToken);
                trackedOperation.ApplyBatchProgress(
                    processedSessionCount: batch.Length,
                    deletedSessionCount: batchResult.DeletedSessionIds.Count,
                    deletedTaskCount: batchResult.DeletedTaskIds.Count,
                    deletedResultCount: batchResult.DeletedResultCount,
                    deletedLogCount: batchResult.DeletedLogCount,
                    deletedFileCount: batchResult.DeletedFilePaths.Count,
                    deletedDanmakuFileCount: batchResult.DeletedDanmakuPaths.Count,
                    warnings: batchResult.Warnings);

                await batchDbContext.SaveChangesAsync(operationToken);
            }

            using var completionScope = _serviceScopeFactory.CreateScope();
            var completionDbContext = completionScope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var completedOperation = await completionDbContext.CleanupOperations
                .FirstAsync(item => item.Id == operation.Id, operationToken);
            completedOperation.MarkCompleted(DateTimeOffset.UtcNow);
            await completionDbContext.SaveChangesAsync(operationToken);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            await MarkCancelledAsync(operation.Id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cleanup operation {CleanupOperationId} failed", operation.Id);

            using var failureScope = _serviceScopeFactory.CreateScope();
            var failureDbContext = failureScope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var failedOperation = await failureDbContext.CleanupOperations
                .FirstAsync(item => item.Id == operation.Id, CancellationToken.None);
            failedOperation.MarkFailed(ex.ToString(), DateTimeOffset.UtcNow);
            await failureDbContext.SaveChangesAsync(CancellationToken.None);
        }

        return true;
    }

    private async Task MarkCancelledAsync(Guid operationId)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var operation = await dbContext.CleanupOperations
                .FirstAsync(item => item.Id == operationId, CancellationToken.None);
            operation.MarkCancelled(DateTimeOffset.UtcNow);
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to mark cleanup operation {CleanupOperationId} as cancelled", operationId);
        }
    }
}
