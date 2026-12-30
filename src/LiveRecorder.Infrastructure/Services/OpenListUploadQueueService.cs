using System.Security.Cryptography;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class OpenListUploadQueueService
{
    private const int MaxAttempts = 6;
    private const int MaxAutomaticRecoveryBatchSize = 100;
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ExternalTaskTimeout = TimeSpan.FromHours(24);
    private static readonly TimeSpan ExternalTaskStallTimeout = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan CleanupRetryDelay = TimeSpan.FromHours(1);
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(6)
    ];

    private readonly LiveRecorderDbContext _dbContext;
    private readonly ISystemSettingsService _settingsService;
    private readonly IOpenListClient _openListClient;
    private readonly OpenListUploadHealthState _healthState;
    private readonly ISystemLogService _systemLogService;
    private readonly IVideoMetadataService _videoMetadataService;

    public OpenListUploadQueueService(
        LiveRecorderDbContext dbContext,
        ISystemSettingsService settingsService,
        IOpenListClient openListClient,
        OpenListUploadHealthState healthState,
        ISystemLogService systemLogService,
        IVideoMetadataService videoMetadataService)
    {
        _dbContext = dbContext;
        _settingsService = settingsService;
        _openListClient = openListClient;
        _healthState = healthState;
        _systemLogService = systemLogService;
        _videoMetadataService = videoMetadataService;
    }

    public OpenListQueueHealthSnapshot GetHealthSnapshot() => _healthState.GetSnapshot();

    public async Task<OpenListQueueHealthSnapshot> ResumeProviderAsync(
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload || settings.UploadTarget != UploadTargetType.OpenList)
        {
            _healthState.MarkDisabled("OpenList 上传未启用。");
            return _healthState.GetSnapshot();
        }

        ValidateSettings(settings.OpenListUpload);
        _healthState.MarkEnabled();
        var connection = new OpenListConnectionRequest
        {
            BaseUrl = settings.OpenListUpload.BaseUrl,
            Username = settings.OpenListUpload.Username,
            Password = settings.OpenListUpload.Password
        };
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
        await _openListClient.EnsureAuthenticatedAsync(connection, forceRefresh: true, timeoutCts.Token);
        _healthState.MarkHealthy();
        return _healthState.GetSnapshot();
    }

    public async Task<RecordArtifactUploadItemResultDto?> TryEnqueueAutomaticAsync(
        Guid recordTaskId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload ||
            !settings.EnableAutoUpload ||
            settings.UploadTarget != UploadTargetType.OpenList)
        {
            return null;
        }

        return await EnqueueInternalAsync(recordTaskId, settings, cancellationToken);
    }

    public async Task<int> RecoverPendingAutomaticUploadsAsync(
        int take = MaxAutomaticRecoveryBatchSize,
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload ||
            !settings.EnableAutoUpload ||
            settings.UploadTarget != UploadTargetType.OpenList)
        {
            return 0;
        }

        var completedBefore = DateTimeOffset.UtcNow.AddSeconds(-30);
        var taskIds = await _dbContext.RecordTasks
            .AsNoTracking()
            .Where(item =>
                (item.Status == RecordTaskStatus.Completed || item.Status == RecordTaskStatus.Stopped) &&
                !item.IsHiddenArtifactSource &&
                (!item.DurationSeconds.HasValue || item.DurationSeconds.Value >= 5) &&
                item.Result != null &&
                item.Result.UploadStatus == RecordArtifactUploadStatus.NotUploaded &&
                item.UpdatedAt <= completedBefore &&
                !string.IsNullOrWhiteSpace(item.Result.FilePath) &&
                !_dbContext.RecordCompletionDispatches.Any(dispatch =>
                    dispatch.RecordTaskId == item.Id &&
                    dispatch.CompletedAt != null &&
                    dispatch.UploadDispatched))
            .OrderBy(static item => item.UpdatedAt)
            .Select(static item => item.Id)
            .Take(Math.Clamp(take, 1, MaxAutomaticRecoveryBatchSize))
            .ToArrayAsync(cancellationToken);

        var changedArtifactTaskIds = await _dbContext.RecordTasks
            .AsNoTracking()
            .Where(item =>
                (item.Status == RecordTaskStatus.Completed || item.Status == RecordTaskStatus.Stopped) &&
                !item.IsHiddenArtifactSource &&
                item.Result != null &&
                item.UploadJob != null &&
                item.Result.UploadStatus == RecordArtifactUploadStatus.Succeeded &&
                item.UploadJob.Status == RecordArtifactUploadStatus.Succeeded &&
                item.Result.FileSizeBytes != item.UploadJob.VideoSizeBytes &&
                !string.IsNullOrWhiteSpace(item.Result.FilePath))
            .OrderBy(static item => item.UpdatedAt)
            .Select(static item => item.Id)
            .Take(Math.Clamp(take, 1, MaxAutomaticRecoveryBatchSize))
            .ToArrayAsync(cancellationToken);

        taskIds = taskIds
            .Concat(changedArtifactTaskIds)
            .Distinct()
            .Take(Math.Clamp(take, 1, MaxAutomaticRecoveryBatchSize))
            .ToArray();

        var recovered = 0;
        foreach (var taskId in taskIds)
        {
            try
            {
                var result = await EnqueueInternalAsync(taskId, settings, cancellationToken);
                if (result.Success && result.UploadStatus == RecordArtifactUploadStatus.Queued)
                {
                    recovered++;
                }
                else if (!result.Success)
                {
                    // Persist terminal validation failure so automatic recovery does not re-probe
                    // the same invalid/missing/short recording every 60 seconds and starve newer tasks.
                    var recordResult = await _dbContext.RecordResults
                        .FirstOrDefaultAsync(
                            item => item.RecordTaskId == taskId && item.UploadStatus == RecordArtifactUploadStatus.NotUploaded,
                            cancellationToken);
                    if (recordResult is not null)
                    {
                        recordResult.MarkUploadFailed("openlist", result.Message, DateTimeOffset.UtcNow);
                        await _dbContext.SaveChangesAsync(cancellationToken);
                    }

                    await _systemLogService.WriteAsync(
                        SystemLogLevel.Warning,
                        "Upload",
                        "跳过一个无法恢复的 OpenList 自动上传任务。",
                        $"recordTaskId={taskId}; error={result.Message}",
                        recordTaskId: taskId,
                        cancellationToken: cancellationToken);
                }
            }
            catch (Exception ex)
            {
                await _systemLogService.WriteAsync(
                    SystemLogLevel.Warning,
                    "Upload",
                    "跳过一个无法恢复的 OpenList 自动上传任务。",
                    $"recordTaskId={taskId}; error={ex.Message}",
                    recordTaskId: taskId,
                    cancellationToken: cancellationToken);
            }
        }

        if (recovered > 0)
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "Upload",
                "Recovered completed recording segments that had not entered the automatic OpenList upload queue.",
                $"count={recovered}",
                cancellationToken: cancellationToken);
        }

        return recovered;
    }

    public async Task<RecordArtifactUploadItemResultDto> EnqueueAsync(
        Guid recordTaskId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload || settings.UploadTarget != UploadTargetType.OpenList)
        {
            return Failure(recordTaskId, "OpenList 上传未启用。", "openlist");
        }

        return await EnqueueInternalAsync(recordTaskId, settings, cancellationToken);
    }

    public async Task<RecordArtifactUploadBatchResultDto> EnqueueSessionAsync(
        Guid recordSessionId,
        CancellationToken cancellationToken = default)
    {
        var taskIds = await _dbContext.RecordTasks
            .AsNoTracking()
            .Where(item => item.RecordSessionId == recordSessionId && !item.IsHiddenArtifactSource)
            .OrderBy(static item => item.SegmentIndex)
            .ThenBy(static item => item.CreatedAt)
            .Select(static item => item.Id)
            .ToArrayAsync(cancellationToken);

        if (taskIds.Length == 0)
        {
            return new RecordArtifactUploadBatchResultDto
            {
                RequestedCount = 0,
                SuccessCount = 0,
                FailedCount = 1,
                Items = [Failure(Guid.Empty, "录制会话不存在或没有可上传分片。", "openlist")]
            };
        }

        var items = new List<RecordArtifactUploadItemResultDto>(taskIds.Length);
        foreach (var taskId in taskIds)
        {
            items.Add(await EnqueueAsync(taskId, cancellationToken));
        }

        return new RecordArtifactUploadBatchResultDto
        {
            RequestedCount = taskIds.Length,
            SuccessCount = items.Count(static item => item.Success),
            FailedCount = items.Count(static item => !item.Success),
            Items = items
        };
    }

    public async Task<RecordArtifactUploadItemResultDto> RetryAsync(
        Guid recordTaskId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload || settings.UploadTarget != UploadTargetType.OpenList)
        {
            return Failure(recordTaskId, "OpenList 上传未启用。", "openlist");
        }

        var recordTask = await _dbContext.RecordTasks
            .Include(static item => item.Result)
            .Include(static item => item.UploadJob)
            .FirstOrDefaultAsync(item => item.Id == recordTaskId, cancellationToken);
        if (recordTask?.Result is null || recordTask.UploadJob is null || recordTask.IsHiddenArtifactSource)
        {
            return Failure(recordTaskId, "该任务没有可重试的上传作业。", "openlist");
        }

        if (recordTask.UploadJob.Status == RecordArtifactUploadStatus.Failed)
        {
            return await EnqueueInternalAsync(recordTaskId, settings, cancellationToken);
        }

        if (recordTask.UploadJob.Status != RecordArtifactUploadStatus.WaitingRetry)
        {
            return Failure(recordTaskId, "只有上传失败或等待重试的任务可以立即重试。", "openlist");
        }

        var now = DateTimeOffset.UtcNow;
        recordTask.UploadJob.RequestImmediateRetry(now);
        recordTask.Result.MarkUploadQueued("openlist", now);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return QueuedResult(recordTaskId, recordTask.Result, recordTask.UploadJob, "已重置重试次数并立即加入队列。");
    }

    public async Task<RecordArtifactUploadBatchResultDto> RetryMatchingAsync(
        RecordArtifactUploadStatus? uploadStatus,
        string? query,
        CancellationToken cancellationToken = default)
    {
        if (uploadStatus.HasValue && uploadStatus is not (RecordArtifactUploadStatus.Failed or RecordArtifactUploadStatus.WaitingRetry))
        {
            return new RecordArtifactUploadBatchResultDto
            {
                RequestedCount = 0,
                SuccessCount = 0,
                FailedCount = 1,
                Items = [Failure(Guid.Empty, "批量重试仅支持上传失败和等待重试状态。", "openlist")]
            };
        }

        var statuses = uploadStatus.HasValue
            ? new[] { uploadStatus.Value }
            : new[] { RecordArtifactUploadStatus.Failed, RecordArtifactUploadStatus.WaitingRetry };
        var normalizedQuery = query?.Trim().ToLowerInvariant();
        var taskQuery = _dbContext.RecordResults
            .AsNoTracking()
            .Where(item => statuses.Contains(item.UploadStatus) && item.RecordTask != null);
        if (!string.IsNullOrWhiteSpace(normalizedQuery))
        {
            var parsedTaskId = Guid.TryParse(normalizedQuery, out var taskId) ? taskId : (Guid?)null;
            taskQuery = taskQuery.Where(item =>
                parsedTaskId.HasValue && item.RecordTaskId == parsedTaskId.Value ||
                item.FilePath.ToLower().Contains(normalizedQuery) ||
                item.RemoteVideoPath != null && item.RemoteVideoPath.ToLower().Contains(normalizedQuery) ||
                item.UploadErrorMessage != null && item.UploadErrorMessage.ToLower().Contains(normalizedQuery) ||
                item.RecordTask!.LiveRoom != null &&
                ((item.RecordTask.LiveRoom.Title != null && item.RecordTask.LiveRoom.Title.ToLower().Contains(normalizedQuery)) ||
                 item.RecordTask.LiveRoom.RoomId.ToLower().Contains(normalizedQuery)));
        }

        var taskIds = await taskQuery
            .OrderBy(static item => item.CreatedAt)
            .Select(static item => item.RecordTaskId)
            .ToArrayAsync(cancellationToken);
        var items = new List<RecordArtifactUploadItemResultDto>(taskIds.Length);
        foreach (var taskId in taskIds)
        {
            items.Add(await RetryAsync(taskId, cancellationToken));
        }

        return new RecordArtifactUploadBatchResultDto
        {
            RequestedCount = taskIds.Length,
            SuccessCount = items.Count(static item => item.Success),
            FailedCount = items.Count(static item => !item.Success),
            Items = items
        };
    }

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var settings = await _settingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload || settings.UploadTarget != UploadTargetType.OpenList)
        {
            _healthState.MarkDisabled("OpenList 上传已在设置中关闭。");
            return false;
        }

        _healthState.MarkEnabled();
        if (!_healthState.CanProcess(now))
        {
            return false;
        }

        var cleanupJob = await _dbContext.RecordUploadJobs
            .Include(static item => item.RecordTask)
            .Where(item => (item.Status == RecordArtifactUploadStatus.Succeeded ||
                            item.Status == RecordArtifactUploadStatus.Failed) &&
                           (item.PendingCleanupVideoPath != null || item.PendingCleanupDanmakuPath != null) &&
                           (!item.NextCleanupAttemptAt.HasValue || item.NextCleanupAttemptAt <= now))
            .OrderBy(static item => item.NextCleanupAttemptAt)
            .FirstOrDefaultAsync(cancellationToken);
        var configuredBaseUrl = !string.IsNullOrWhiteSpace(settings.OpenListUpload.BaseUrl)
            ? OpenListClient.NormalizeBaseUrl(settings.OpenListUpload.BaseUrl)
            : null;
        if (cleanupJob is not null)
        {
            await TryCleanupReplacedRemoteArtifactsAsync(cleanupJob, new OpenListConnectionRequest
            {
                BaseUrl = configuredBaseUrl ?? cleanupJob.ProviderEndpoint,
                Username = settings.OpenListUpload.Username,
                Password = settings.OpenListUpload.Password
            }, cancellationToken);
            return true;
        }

        var jobs = _dbContext.RecordUploadJobs
            .Include(static item => item.RecordTask)
            .ThenInclude(static item => item!.Result)
            .Include(static item => item.RecordTask)
            .ThenInclude(static item => item!.LiveRoom);

        var job = await jobs
            .Where(item =>
                item.Status == RecordArtifactUploadStatus.Uploading ||
                item.Status == RecordArtifactUploadStatus.Queued)
            .OrderByDescending(static item => item.Status == RecordArtifactUploadStatus.Uploading)
            .ThenBy(static item => item.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (job is null)
        {
            job = await jobs
                .Where(item => item.Status == RecordArtifactUploadStatus.WaitingRetry &&
                               (!item.NextAttemptAt.HasValue || item.NextAttemptAt <= now))
                .OrderBy(static item => item.NextAttemptAt ?? DateTimeOffset.MinValue)
                .ThenBy(static item => item.RequestedAt)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (job?.RecordTask?.Result is null)
        {
            return false;
        }

        var result = job.RecordTask.Result;
        var connection = new OpenListConnectionRequest
        {
            BaseUrl = configuredBaseUrl ?? job.ProviderEndpoint,
            Username = settings.OpenListUpload.Username,
            Password = settings.OpenListUpload.Password
        };

        // If remote upload already completed and this job is only retrying post-upload local cleanup,
        // skip remote auth and local video existence validation so a previously deleted video never
        // turns a completed upload into Failed.
        if (job.CurrentArtifact == RecordUploadArtifactStage.Completed)
        {
            job.SyncDeleteLocalFilesAfterUpload(settings.DeleteLocalFilesAfterUpload, now);
            if (job.Status != RecordArtifactUploadStatus.Uploading)
            {
                job.BeginAttempt(now);
            }

            await CompleteJobAsync(job, result, connection, settings.OutputRoot, cancellationToken);
            return true;
        }

        try
        {
            await _openListClient.EnsureAuthenticatedAsync(connection, cancellationToken: cancellationToken);
        }
        catch (OpenListApiException ex) when (ex.IsRateLimited || ex.IsAuthenticationFailure)
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "Upload",
                "OpenList 上传队列已暂停，任务重试次数未消耗。",
                ex.Message,
                cancellationToken: cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            if (job.Status != RecordArtifactUploadStatus.Uploading)
            {
                job.BeginAttempt(now);
                result.MarkUploadStarted("openlist", now);
            }

            await ScheduleRetryOrFailAsync(job, result, ex.Message, clearExternalTask: false, cancellationToken, connection);
            return true;
        }

        if (await RefreshJobForCurrentArtifactsAsync(job, result, settings, connection, cancellationToken))
        {
            return true;
        }

        job.SyncDeleteLocalFilesAfterUpload(settings.DeleteLocalFilesAfterUpload, now);

        var validationError = await GetUploadValidationErrorAsync(
            job.RecordTask,
            NormalizeAbsolutePath(result.FilePath),
            cancellationToken);
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            await MarkFailedAsync(job, result, validationError, cancellationToken, connection);
            return true;
        }

        var attemptStartedThisRun = job.Status != RecordArtifactUploadStatus.Uploading;
        if (attemptStartedThisRun)
        {
            job.BeginAttempt(now);
            result.MarkUploadStarted("openlist", now);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        try
        {
            await ProcessJobStepAsync(job, result, connection, settings.OutputRoot, cancellationToken);
        }
        catch (OpenListUploadConflictException ex)
        {
            await MarkFailedAsync(job, result, ex.Message, cancellationToken, connection);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OpenListApiException ex) when (ex.IsRateLimited || ex.IsAuthenticationFailure)
        {
            var pausedAt = DateTimeOffset.UtcNow;
            job.SuspendForProviderFailure(ex.Message, pausedAt, attemptStartedThisRun);
            result.MarkUploadWaitingRetry("openlist", ex.Message, pausedAt);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "Upload",
                "OpenList 上传队列已暂停，当前任务重试次数已回退。",
                ex.Message,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            await ScheduleRetryOrFailAsync(job, result, ex.Message, clearExternalTask: false, cancellationToken, connection);
        }

        return true;
    }

    private async Task<RecordArtifactUploadItemResultDto> EnqueueInternalAsync(
        Guid recordTaskId,
        SystemSettingsDto settings,
        CancellationToken cancellationToken)
    {
        ValidateSettings(settings.OpenListUpload);
        var recordTask = await _dbContext.RecordTasks
            .Include(static item => item.Result)
            .Include(static item => item.UploadJob)
            .FirstOrDefaultAsync(item => item.Id == recordTaskId, cancellationToken);
        if (recordTask?.Result is null)
        {
            return Failure(recordTaskId, "录制结果尚未生成，不能上传。", "openlist");
        }

        if (recordTask.IsHiddenArtifactSource)
        {
            return Failure(recordTaskId, "该源分片已被短片合并流程收纳，不能单独上传。", "openlist");
        }

        var result = recordTask.Result;
        var localVideoPath = NormalizeAbsolutePath(result.FilePath);
        if (string.IsNullOrWhiteSpace(localVideoPath) || !File.Exists(localVideoPath))
        {
            if (result.UploadStatus == RecordArtifactUploadStatus.Succeeded)
            {
                return SuccessFromExisting(recordTaskId, result);
            }

            return Failure(recordTaskId, "本地视频文件不存在，不能加入上传队列。", "openlist");
        }

        var validationError = await GetUploadValidationErrorAsync(recordTask, localVideoPath, cancellationToken);
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            return Failure(recordTaskId, validationError, "openlist");
        }

        var outputRoot = Path.GetFullPath(settings.OutputRoot, AppContext.BaseDirectory);
        var videoRelativePath = GetSafeRelativePath(outputRoot, localVideoPath);
        var sourceVideoPath = OpenListClient.CombinePath(settings.OpenListUpload.SourcePath, videoRelativePath);
        var targetVideoPath = OpenListClient.CombinePath(settings.OpenListUpload.DestinationPath, videoRelativePath);

        string? sourceDanmakuPath = null;
        string? targetDanmakuPath = null;
        long? danmakuSizeBytes = null;
        var localDanmakuPath = NormalizeNullableAbsolutePath(result.DanmakuFilePath);
        if (!string.IsNullOrWhiteSpace(localDanmakuPath) && File.Exists(localDanmakuPath))
        {
            var danmakuRelativePath = GetSafeRelativePath(outputRoot, localDanmakuPath);
            sourceDanmakuPath = OpenListClient.CombinePath(settings.OpenListUpload.SourcePath, danmakuRelativePath);
            targetDanmakuPath = OpenListClient.CombinePath(settings.OpenListUpload.DestinationPath, danmakuRelativePath);
            danmakuSizeBytes = new FileInfo(localDanmakuPath).Length;
        }

        if (string.Equals(sourceVideoPath, targetVideoPath, StringComparison.Ordinal))
        {
            return Failure(recordTaskId, "OpenList 源路径和目标路径不能相同。", "openlist");
        }

        var now = DateTimeOffset.UtcNow;
        var endpoint = OpenListClient.NormalizeBaseUrl(settings.OpenListUpload.BaseUrl);
        var videoSizeBytes = new FileInfo(localVideoPath).Length;
        var job = recordTask.UploadJob;
        if (job is null)
        {
            job = new RecordUploadJob(
                recordTask.Id,
                endpoint,
                sourceVideoPath,
                targetVideoPath,
                videoSizeBytes,
                sourceDanmakuPath,
                targetDanmakuPath,
                danmakuSizeBytes,
                settings.DeleteLocalFilesAfterUpload,
                now);
            await _dbContext.RecordUploadJobs.AddAsync(job, cancellationToken);
        }
        else if (job.Status == RecordArtifactUploadStatus.Succeeded &&
                 !job.HasArtifactDrift(endpoint, sourceVideoPath, targetVideoPath, videoSizeBytes, sourceDanmakuPath, targetDanmakuPath, danmakuSizeBytes))
        {
            return SuccessFromExisting(recordTaskId, result);
        }
        else if (job.Status is RecordArtifactUploadStatus.Queued or RecordArtifactUploadStatus.Uploading or RecordArtifactUploadStatus.WaitingRetry &&
                 !job.HasArtifactDrift(endpoint, sourceVideoPath, targetVideoPath, videoSizeBytes, sourceDanmakuPath, targetDanmakuPath, danmakuSizeBytes))
        {
            return QueuedResult(recordTaskId, result, job, "该分片已在 OpenList 上传队列中。");
        }
        else if (job.HasArtifactDrift(endpoint, sourceVideoPath, targetVideoPath, videoSizeBytes, sourceDanmakuPath, targetDanmakuPath, danmakuSizeBytes))
        {
            var connection = new OpenListConnectionRequest
            {
                BaseUrl = endpoint,
                Username = settings.OpenListUpload.Username,
                Password = settings.OpenListUpload.Password
            };
            if (!string.IsNullOrWhiteSpace(job.ExternalTaskId))
            {
                _ = await _openListClient.TryCancelCopyTaskAsync(connection, job.ExternalTaskId, cancellationToken);
            }

            await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);
            job.RefreshForArtifactDrift(
                endpoint, sourceVideoPath, targetVideoPath, videoSizeBytes,
                sourceDanmakuPath, targetDanmakuPath, danmakuSizeBytes,
                settings.DeleteLocalFilesAfterUpload,
                result.RemoteVideoPath, result.RemoteDanmakuPath, now);
            result.ResetRemoteArtifactsForReplacement(now);
        }
        else
        {
            var preserveCompletedVideo =
                job.CurrentArtifact == RecordUploadArtifactStage.Danmaku &&
                !string.IsNullOrWhiteSpace(sourceDanmakuPath) &&
                !string.IsNullOrWhiteSpace(result.RemoteVideoPath) &&
                string.Equals(
                    OpenListClient.NormalizePath(result.RemoteVideoPath),
                    OpenListClient.NormalizePath(job.TargetVideoPath),
                    StringComparison.Ordinal);

            job.RefreshRequest(
                endpoint,
                sourceVideoPath,
                preserveCompletedVideo ? job.TargetVideoPath : targetVideoPath,
                videoSizeBytes,
                sourceDanmakuPath,
                targetDanmakuPath,
                danmakuSizeBytes,
                settings.DeleteLocalFilesAfterUpload,
                now,
                preserveCompletedVideo: preserveCompletedVideo);
        }

        result.MarkUploadQueued("openlist", now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "Upload",
            "OpenList upload job queued.",
            $"video={targetVideoPath}; danmaku={targetDanmakuPath ?? "none"}",
            liveRoomId: recordTask.LiveRoomId,
            recordSessionId: recordTask.RecordSessionId,
            recordTaskId: recordTask.Id,
            cancellationToken: cancellationToken);

        return QueuedResult(recordTaskId, result, job, "已加入 OpenList 上传队列。");
    }

    private async Task<string?> GetUploadValidationErrorAsync(
        RecordTask recordTask,
        string localVideoPath,
        CancellationToken cancellationToken)
    {
        if (recordTask.Status is not (RecordTaskStatus.Completed or RecordTaskStatus.Stopped))
        {
            return "只有已完成或已停止且媒体有效的录制任务可以上传。";
        }

        if (recordTask.OutputFormat == RecordOutputFormat.Mp4 &&
            !localVideoPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return "MP4 收尾未完成，仅保留了中间文件，已阻止自动上传。";
        }

        if (!File.Exists(localVideoPath) || new FileInfo(localVideoPath).Length <= 0)
        {
            return "本地视频文件不存在或为空，不能上传。";
        }

        var metadata = await _videoMetadataService.ExtractMetadataAsync(localVideoPath, cancellationToken);
        if (metadata is null)
        {
            return "ffprobe 无法读取媒体信息，已阻止上传并保留本地文件。";
        }

        if (string.IsNullOrWhiteSpace(metadata.VideoCodec))
        {
            return "文件不包含视频流，已阻止上传并保留本地文件。";
        }

        if (!metadata.DurationSeconds.HasValue || metadata.DurationSeconds.Value < 5)
        {
            return $"实际媒体时长不足 5 秒（{metadata.DurationSeconds.GetValueOrDefault():0.###} 秒），已阻止上传并保留本地文件。";
        }

        return null;
    }

    private async Task ProcessJobStepAsync(
        RecordUploadJob job,
        RecordResult result,
        OpenListConnectionRequest connection,
        string outputRoot,
        CancellationToken cancellationToken)
    {
        if (job.CurrentArtifact == RecordUploadArtifactStage.Completed)
        {
            await CompleteJobAsync(job, result, connection, outputRoot, cancellationToken);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var targetPath = job.GetCurrentTargetPath();
        var transferTargetPath = job.GetCurrentTransferTargetPath();
        var expectedSize = job.GetCurrentSizeBytes();
        var localPath = GetCurrentLocalPath(job, result);

        if (job.VerificationStartedAt.HasValue)
        {
            var verification = await VerifyTargetAsync(connection, transferTargetPath, localPath, expectedSize, allowSizeOnlyMatch: true, cancellationToken);
            if (verification == TargetVerification.Match)
            {
                if (!string.Equals(transferTargetPath, targetPath, StringComparison.Ordinal))
                {
                    await PromoteStagedTransferAsync(job, connection, transferTargetPath, targetPath, now, cancellationToken);
                    return;
                }

                await CompleteCurrentArtifactAsync(job, result, connection, outputRoot, cancellationToken);
                return;
            }

            if (verification == TargetVerification.Conflict)
            {
                throw new OpenListUploadConflictException($"目标文件 '{transferTargetPath}' 已存在但内容不一致。");
            }

            if (!string.Equals(transferTargetPath, targetPath, StringComparison.Ordinal) &&
                await TryRecoverInterruptedPromotionAsync(job, connection, transferTargetPath, targetPath, localPath, expectedSize, now, cancellationToken))
            {
                return;
            }

            if (now - job.VerificationStartedAt.Value < VerificationTimeout)
            {
                return;
            }

            await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);
            await ScheduleRetryOrFailAsync(job, result, $"OpenList 任务结束后两分钟内仍未发现目标文件 '{transferTargetPath}'。", true, cancellationToken, connection);
            return;
        }

        if (!string.IsNullOrWhiteSpace(job.ExternalTaskId))
        {
            // Query real OpenList task state FIRST so tasks that already finished during app downtime (> 60m)
            // are verified and accepted instead of being cancelled and duplicated.
            var task = await _openListClient.TryGetCopyTaskAsync(connection, job.ExternalTaskId, cancellationToken);
            if (task is null)
            {
                var missingTaskVerification = await VerifyTargetAsync(connection, transferTargetPath, localPath, expectedSize, allowSizeOnlyMatch: true, cancellationToken);
                if (missingTaskVerification == TargetVerification.Match)
                {
                    if (!string.Equals(transferTargetPath, targetPath, StringComparison.Ordinal))
                    {
                        await PromoteStagedTransferAsync(job, connection, transferTargetPath, targetPath, now, cancellationToken);
                    }
                    else
                    {
                        await CompleteCurrentArtifactAsync(job, result, connection, outputRoot, cancellationToken);
                    }
                }
                else if (missingTaskVerification == TargetVerification.Conflict)
                {
                    throw new OpenListUploadConflictException($"目标文件 '{targetPath}' 已存在但内容不一致。");
                }
                else
                {
                    await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);
                    await ScheduleRetryOrFailAsync(job, result, $"OpenList 复制任务不存在：{job.ExternalTaskId}", true, cancellationToken, connection);
                }

                return;
            }

            job.SetProgress(job.CalculateOverallProgress(task.Progress), now);
            if (task.State == 2)
            {
                job.StartVerification(now);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await ProcessJobStepAsync(job, result, connection, outputRoot, cancellationToken);
                return;
            }

            if (task.State is 4 or 7)
            {
                var error = string.IsNullOrWhiteSpace(task.Error)
                    ? $"OpenList 复制任务以状态 {task.State} 结束。"
                    : task.Error;
                await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);
                await ScheduleRetryOrFailAsync(job, result, error, true, cancellationToken, connection);
                return;
            }

            var lastProgressAt = job.LastProgressAt ?? job.ExternalTaskStartedAt;
            if (lastProgressAt.HasValue && now - lastProgressAt.Value > ExternalTaskStallTimeout)
            {
                var cancelled = await _openListClient.TryCancelCopyTaskAsync(connection, job.ExternalTaskId, cancellationToken);
                await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);
                if (cancelled)
                {
                    await ScheduleRetryOrFailAsync(job, result, $"OpenList 复制任务连续 60 分钟没有进度，已取消并准备重试：{job.ExternalTaskId}", true, cancellationToken, connection);
                }
                else
                {
                    await MarkFailedAsync(job, result, $"OpenList 复制任务连续 60 分钟没有进度且无法取消，需要人工检查：{job.ExternalTaskId}", cancellationToken, connection);
                }

                return;
            }

            if (job.ExternalTaskStartedAt.HasValue && now - job.ExternalTaskStartedAt.Value > ExternalTaskTimeout)
            {
                _ = await _openListClient.TryCancelCopyTaskAsync(connection, job.ExternalTaskId, cancellationToken);
                await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);
                await ScheduleRetryOrFailAsync(job, result, $"OpenList 复制任务运行超过 24 小时，已停止跟踪并准备重试：{job.ExternalTaskId}", true, cancellationToken, connection);
                return;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        // OpenList returns code 500 when refreshing a directory that does not
        // exist yet. Create the complete streamer/date hierarchy before the
        // first target probe so a new recording path can be uploaded normally.
        await _openListClient.EnsureDirectoryAsync(connection, GetDirectoryName(targetPath), cancellationToken);

        var existingTarget = await VerifyTargetAsync(connection, targetPath, localPath, expectedSize, allowSizeOnlyMatch: false, cancellationToken);
        if (existingTarget == TargetVerification.Match)
        {
            await CompleteCurrentArtifactAsync(job, result, connection, outputRoot, cancellationToken);
            return;
        }

        if (existingTarget == TargetVerification.Conflict)
        {
            if (HasTaskConflictSuffix(targetPath, job.RecordTaskId))
            {
                throw new OpenListUploadConflictException($"目标文件 '{targetPath}' 已存在但内容不一致。");
            }

            var conflictTargetPath = AppendTaskConflictSuffix(targetPath, job.RecordTaskId);
            var stagingDirectory = OpenListClient.CombinePath(
                GetDirectoryName(targetPath),
                $".liverecorder-staging-{job.Id.ToString("N")[..8]}");
            var stagedTargetPath = OpenListClient.CombinePath(stagingDirectory, GetFileName(job.GetCurrentSourcePath()));
            await _openListClient.EnsureDirectoryAsync(connection, stagingDirectory, cancellationToken);
            job.ResolveCurrentTargetConflict(conflictTargetPath, stagedTargetPath, now);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        result.MarkUploadStarted("openlist", now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var sourcePath = job.GetCurrentSourcePath();
        var sourceObject = await _openListClient.TryGetObjectAsync(connection, sourcePath, cancellationToken);
        if (sourceObject is null || sourceObject.IsDirectory)
        {
            throw new InvalidOperationException($"OpenList 源文件不存在：{sourcePath}");
        }

        if (sourceObject.Size != expectedSize)
        {
            throw new InvalidOperationException($"OpenList 源文件大小不一致：期望 {expectedSize}，实际 {sourceObject.Size}，路径 {sourcePath}");
        }

        if (!string.Equals(GetDirectoryName(transferTargetPath), GetDirectoryName(targetPath), StringComparison.Ordinal))
        {
            await _openListClient.EnsureDirectoryAsync(connection, GetDirectoryName(transferTargetPath), cancellationToken);
        }
        var copyResult = await _openListClient.CopyFileAsync(connection, sourcePath, transferTargetPath, cancellationToken);
        if (copyResult.TaskIds.Count == 0)
        {
            job.StartVerification(DateTimeOffset.UtcNow);
        }
        else
        {
            job.TrackExternalTask(copyResult.TaskIds[0], "copy", job.ProgressPercent, DateTimeOffset.UtcNow);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task PromoteStagedTransferAsync(
        RecordUploadJob job,
        OpenListConnectionRequest connection,
        string stagedPath,
        string targetPath,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var stagingDirectory = GetDirectoryName(stagedPath);
        var targetFileName = GetFileName(targetPath);
        var renamedStagedPath = stagedPath;
        if (!string.Equals(GetFileName(stagedPath), targetFileName, StringComparison.Ordinal))
        {
            await _openListClient.RenameAsync(connection, stagedPath, targetFileName, cancellationToken);
            renamedStagedPath = OpenListClient.CombinePath(stagingDirectory, targetFileName);
            job.UpdateTransferTargetPath(renamedStagedPath, DateTimeOffset.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        await _openListClient.MoveAsync(connection, renamedStagedPath, GetDirectoryName(targetPath), cancellationToken);
        job.CompleteTransferPromotion(now);
        job.StartVerification(now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        await _openListClient.TryDeleteEmptyStagingDirectoryAsync(connection, stagingDirectory, cancellationToken);
    }

    private async Task<bool> TryRecoverInterruptedPromotionAsync(
        RecordUploadJob job,
        OpenListConnectionRequest connection,
        string stagedPath,
        string targetPath,
        string localPath,
        long expectedSize,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var finalVerification = await VerifyTargetAsync(
            connection,
            targetPath,
            localPath,
            expectedSize,
            allowSizeOnlyMatch: true,
            cancellationToken);
        if (finalVerification == TargetVerification.Match)
        {
            job.CompleteTransferPromotion(now);
            job.StartVerification(now);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await _openListClient.TryDeleteEmptyStagingDirectoryAsync(connection, GetDirectoryName(stagedPath), cancellationToken);
            return true;
        }

        var renamedStagedPath = OpenListClient.CombinePath(GetDirectoryName(stagedPath), GetFileName(targetPath));
        var renamedVerification = await VerifyTargetAsync(
            connection,
            renamedStagedPath,
            localPath,
            expectedSize,
            allowSizeOnlyMatch: true,
            cancellationToken);
        if (renamedVerification != TargetVerification.Match)
        {
            return false;
        }

        job.UpdateTransferTargetPath(renamedStagedPath, now);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await PromoteStagedTransferAsync(job, connection, renamedStagedPath, targetPath, now, cancellationToken);
        return true;
    }

    private async Task CompleteCurrentArtifactAsync(
        RecordUploadJob job,
        RecordResult result,
        OpenListConnectionRequest connection,
        string outputRoot,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        if (job.CurrentArtifact == RecordUploadArtifactStage.Video)
        {
            result.MarkRemoteVideoUploaded(job.TargetVideoPath, now);
        }
        else if (job.CurrentArtifact == RecordUploadArtifactStage.Danmaku && job.TargetDanmakuPath is not null)
        {
            result.MarkRemoteDanmakuUploaded(job.TargetDanmakuPath, now);
        }

        job.CompleteCurrentArtifact(now);
        await _dbContext.SaveChangesAsync(cancellationToken);
        if (job.CurrentArtifact == RecordUploadArtifactStage.Completed)
        {
            await CompleteJobAsync(job, result, connection, outputRoot, cancellationToken);
        }
    }

    private async Task CompleteJobAsync(
        RecordUploadJob job,
        RecordResult result,
        OpenListConnectionRequest connection,
        string outputRoot,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var deletedLocalFiles = false;
        string? cleanupWarning = null;
        if (job.DeleteLocalFilesAfterUpload)
        {
            try
            {
                deletedLocalFiles = DeleteLocalArtifacts(job, result, outputRoot);
            }
            catch (Exception ex)
            {
                cleanupWarning = ex.Message;
            }

            if (!deletedLocalFiles && cleanupWarning is null)
            {
                cleanupWarning = "本地文件删除后仍然存在。";
            }
        }

        // Allow up to 3 extra retries dedicated to post-upload local cleanup even if upload used all MaxAttempts.
        if (cleanupWarning is not null && job.AttemptCount < MaxAttempts + 3)
        {
            var nextAttemptAt = now.Add(CleanupRetryDelay);
            job.ScheduleRetry($"远端上传已完成，本地清理失败：{cleanupWarning}", nextAttemptAt, now, clearExternalTask: true);
            result.MarkUploadWaitingRetry("openlist", job.ErrorMessage, now);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        job.MarkSucceeded(now);
        result.MarkUploadSucceeded(
            "openlist",
            job.TargetVideoPath,
            job.TargetDanmakuPath,
            deletedLocalFiles,
            now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        await TryCleanupReplacedRemoteArtifactsAsync(job, connection, cancellationToken);

        await _systemLogService.WriteAsync(
            cleanupWarning is null ? SystemLogLevel.Info : SystemLogLevel.Warning,
            "Upload",
            "OpenList artifact upload completed.",
            $"video={job.TargetVideoPath}; danmaku={job.TargetDanmakuPath ?? "none"}; deletedLocalFiles={deletedLocalFiles}" +
            (cleanupWarning is null ? string.Empty : $"; cleanupWarning={cleanupWarning}"),
            liveRoomId: job.RecordTask?.LiveRoomId,
            recordSessionId: job.RecordTask?.RecordSessionId,
            recordTaskId: job.RecordTaskId,
            cancellationToken: cancellationToken);
    }

    private async Task<bool> RefreshJobForCurrentArtifactsAsync(
        RecordUploadJob job,
        RecordResult result,
        SystemSettingsDto settings,
        OpenListConnectionRequest connection,
        CancellationToken cancellationToken)
    {
        var localVideoPath = NormalizeAbsolutePath(result.FilePath);
        if (!File.Exists(localVideoPath)) return false;
        var outputRoot = Path.GetFullPath(settings.OutputRoot, AppContext.BaseDirectory);
        var videoRelativePath = GetSafeRelativePath(outputRoot, localVideoPath);
        var sourceVideoPath = OpenListClient.CombinePath(settings.OpenListUpload.SourcePath, videoRelativePath);
        var targetVideoPath = OpenListClient.CombinePath(settings.OpenListUpload.DestinationPath, videoRelativePath);
        var videoSizeBytes = new FileInfo(localVideoPath).Length;
        var localDanmakuPath = NormalizeNullableAbsolutePath(result.DanmakuFilePath);
        var hasDanmaku = !string.IsNullOrWhiteSpace(localDanmakuPath) && File.Exists(localDanmakuPath);
        var sourceDanmakuPath = hasDanmaku
            ? OpenListClient.CombinePath(settings.OpenListUpload.SourcePath, GetSafeRelativePath(outputRoot, localDanmakuPath!))
            : null;
        var targetDanmakuPath = hasDanmaku
            ? OpenListClient.CombinePath(settings.OpenListUpload.DestinationPath, GetSafeRelativePath(outputRoot, localDanmakuPath!))
            : null;
        var danmakuSizeBytes = hasDanmaku ? new FileInfo(localDanmakuPath!).Length : (long?)null;
        var endpoint = OpenListClient.NormalizeBaseUrl(settings.OpenListUpload.BaseUrl);
        if (!job.HasArtifactDrift(endpoint, sourceVideoPath, targetVideoPath, videoSizeBytes, sourceDanmakuPath, targetDanmakuPath, danmakuSizeBytes)) return false;

        if (!string.IsNullOrWhiteSpace(job.ExternalTaskId))
        {
            _ = await _openListClient.TryCancelCopyTaskAsync(connection, job.ExternalTaskId, cancellationToken);
        }

        await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        job.RefreshForArtifactDrift(
            endpoint, sourceVideoPath, targetVideoPath, videoSizeBytes,
            sourceDanmakuPath, targetDanmakuPath, danmakuSizeBytes,
            settings.DeleteLocalFilesAfterUpload,
            result.RemoteVideoPath, result.RemoteDanmakuPath, now);
        result.ResetRemoteArtifactsForReplacement(now);
        result.MarkUploadQueued("openlist", now);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task TryCleanupReplacedRemoteArtifactsAsync(
        RecordUploadJob job,
        OpenListConnectionRequest connection,
        CancellationToken cancellationToken)
    {
        if (!job.HasPendingRemoteCleanup) return;
        var settings = await _settingsService.GetAsync(cancellationToken);
        var destinationRoot = OpenListClient.NormalizePath(settings.OpenListUpload.DestinationPath).TrimEnd('/') + "/";
        try
        {
            foreach (var path in new[] { job.PendingCleanupVideoPath, job.PendingCleanupDanmakuPath }.Where(static path => !string.IsNullOrWhiteSpace(path)))
            {
                var normalized = OpenListClient.NormalizePath(path!);
                if (!normalized.StartsWith(destinationRoot, StringComparison.Ordinal) ||
                    string.Equals(normalized, job.TargetVideoPath, StringComparison.Ordinal) ||
                    string.Equals(normalized, job.TargetDanmakuPath, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Refusing unsafe OpenList cleanup path: '{normalized}'.");
                }
                await _openListClient.DeleteFileAsync(connection, normalized, cancellationToken);
            }
            job.MarkRemoteCleanupCompleted(DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            job.MarkRemoteCleanupFailed(ex.Message, DateTimeOffset.UtcNow.Add(CleanupRetryDelay), DateTimeOffset.UtcNow);
            await _systemLogService.WriteAsync(SystemLogLevel.Warning, "Upload", "OpenList replaced artifact cleanup will retry.", ex.Message,
                job.RecordTask?.LiveRoomId, job.RecordTask?.RecordSessionId, job.RecordTaskId, cancellationToken);
        }
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task TryCleanupStagedRemoteArtifactsAsync(
        OpenListConnectionRequest? connection,
        string? transferTargetPath,
        CancellationToken cancellationToken)
    {
        if (connection is null || string.IsNullOrWhiteSpace(transferTargetPath))
        {
            return;
        }

        var normalized = OpenListClient.NormalizePath(transferTargetPath);
        var stagingDir = GetDirectoryName(normalized);
        if (!GetFileName(stagingDir).StartsWith(".liverecorder-staging-", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _openListClient.DeleteFileAsync(connection, normalized, cancellationToken);
        }
        catch
        {
            // Best-effort cleanup of staged file.
        }

        await _openListClient.TryDeleteEmptyStagingDirectoryAsync(connection, stagingDir, cancellationToken);
    }

    private async Task ScheduleRetryOrFailAsync(
        RecordUploadJob job,
        RecordResult result,
        string error,
        bool clearExternalTask,
        CancellationToken cancellationToken,
        OpenListConnectionRequest? connection = null)
    {
        if (job.AttemptCount >= MaxAttempts)
        {
            await MarkFailedAsync(job, result, error, cancellationToken, connection);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var delayIndex = Math.Clamp(Math.Max(1, job.AttemptCount) - 1, 0, RetryDelays.Length - 1);
        var nextAttemptAt = now.Add(RetryDelays[delayIndex]);
        job.ScheduleRetry(error, nextAttemptAt, now, clearExternalTask);
        result.MarkUploadWaitingRetry("openlist", error, now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Warning,
            "Upload",
            "OpenList upload will retry.",
            $"attempt={job.AttemptCount}/{MaxAttempts}; nextAttemptAt={nextAttemptAt:O}; error={error}",
            liveRoomId: job.RecordTask?.LiveRoomId,
            recordSessionId: job.RecordTask?.RecordSessionId,
            recordTaskId: job.RecordTaskId,
            cancellationToken: cancellationToken);
    }

    private async Task MarkFailedAsync(
        RecordUploadJob job,
        RecordResult result,
        string error,
        CancellationToken cancellationToken,
        OpenListConnectionRequest? connection = null)
    {
        await TryCleanupStagedRemoteArtifactsAsync(connection, job.TransferTargetPath, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        job.MarkFailed(error, now);
        result.MarkUploadFailed("openlist", error, now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Error,
            "Upload",
            "OpenList upload failed permanently.",
            error,
            liveRoomId: job.RecordTask?.LiveRoomId,
            recordSessionId: job.RecordTask?.RecordSessionId,
            recordTaskId: job.RecordTaskId,
            cancellationToken: cancellationToken);
    }

    private async Task<TargetVerification> VerifyTargetAsync(
        OpenListConnectionRequest connection,
        string targetPath,
        string localPath,
        long expectedSize,
        bool allowSizeOnlyMatch,
        CancellationToken cancellationToken)
    {
        var remote = await _openListClient.TryGetObjectAsync(connection, targetPath, cancellationToken);
        if (remote is null)
        {
            return TargetVerification.Missing;
        }

        if (remote.IsDirectory || remote.Size != expectedSize)
        {
            return TargetVerification.Conflict;
        }

        var comparableHash = remote.Hashes
            .FirstOrDefault(pair => pair.Key.Equals("sha256", StringComparison.OrdinalIgnoreCase) ||
                                    pair.Key.Equals("sha1", StringComparison.OrdinalIgnoreCase) ||
                                    pair.Key.Equals("md5", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(comparableHash.Key) || string.IsNullOrWhiteSpace(comparableHash.Value))
        {
            return allowSizeOnlyMatch ? TargetVerification.Match : TargetVerification.Conflict;
        }

        var localHash = await ComputeFileHashAsync(localPath, comparableHash.Key, cancellationToken);
        return string.Equals(localHash, comparableHash.Value, StringComparison.OrdinalIgnoreCase)
            ? TargetVerification.Match
            : TargetVerification.Conflict;
    }

    private static async Task<string> ComputeFileHashAsync(
        string localPath,
        string hashName,
        CancellationToken cancellationToken)
    {
        using HashAlgorithm algorithm = hashName.ToLowerInvariant() switch
        {
            "md5" => MD5.Create(),
            "sha1" => SHA1.Create(),
            "sha256" => SHA256.Create(),
            _ => throw new InvalidOperationException($"不支持的哈希类型：{hashName}")
        };
        await using var stream = new FileStream(
            localPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await algorithm.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string GetCurrentLocalPath(RecordUploadJob job, RecordResult result) =>
        job.CurrentArtifact switch
        {
            RecordUploadArtifactStage.Video => NormalizeAbsolutePath(result.FilePath),
            RecordUploadArtifactStage.Danmaku => NormalizeNullableAbsolutePath(result.DanmakuFilePath)
                ?? throw new InvalidOperationException("本地弹幕文件路径不存在。"),
            _ => throw new InvalidOperationException("上传作业没有待处理产物。")
        };

    private static bool DeleteLocalArtifacts(RecordUploadJob job, RecordResult result, string outputRoot)
    {
        var absoluteOutputRoot = Path.GetFullPath(outputRoot, AppContext.BaseDirectory);
        var primaryVideoPath = NormalizeAbsolutePath(result.FilePath);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primaryVideoPath };

        var taskOutputPath = NormalizeNullableAbsolutePath(job.RecordTask?.OutputFilePath);
        if (!string.IsNullOrWhiteSpace(taskOutputPath) &&
            !string.Equals(taskOutputPath, primaryVideoPath, StringComparison.OrdinalIgnoreCase))
        {
            paths.Add(taskOutputPath);
        }

        var danmakuPath = NormalizeNullableAbsolutePath(result.DanmakuFilePath);
        if (!string.IsNullOrWhiteSpace(danmakuPath))
        {
            paths.Add(danmakuPath);
        }
        else if (!string.IsNullOrWhiteSpace(primaryVideoPath))
        {
            var guessedXml = Path.ChangeExtension(primaryVideoPath, ".xml");
            if (File.Exists(guessedXml))
            {
                paths.Add(guessedXml);
            }
        }

        var artifactPaths = paths.Where(static path => !string.IsNullOrWhiteSpace(path)).ToArray();

        foreach (var path in artifactPaths)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            RecordUploadService.TryDeleteThumbnailForVideo(absoluteOutputRoot, path);
            RecordUploadService.TryPruneEmptyParentDirectories(Path.GetDirectoryName(path), absoluteOutputRoot);
        }

        if (job.RecordTask is not null)
        {
            TryDeleteSessionRecoveryBackupQuietly(primaryVideoPath, job.RecordTask.RecordSessionId, absoluteOutputRoot);
        }

        return artifactPaths.Length > 0 && artifactPaths.All(static path => !File.Exists(path));
    }

    private static void TryDeleteSessionRecoveryBackupQuietly(string primaryVideoPath, Guid recordSessionId, string absoluteOutputRoot)
    {
        try
        {
            var dir = Path.GetDirectoryName(primaryVideoPath);
            if (string.IsNullOrWhiteSpace(dir)) return;
            var sessionRecoveryDir = Path.Combine(dir, ".liverecorder-recovery", recordSessionId.ToString("N"));
            if (Directory.Exists(sessionRecoveryDir))
            {
                Directory.Delete(sessionRecoveryDir, recursive: true);
                RecordUploadService.TryPruneEmptyParentDirectories(Path.GetDirectoryName(sessionRecoveryDir), absoluteOutputRoot);
            }
        }
        catch { }
    }

    private static void ValidateSettings(OpenListUploadSettingsDto settings)
    {
        _ = OpenListClient.NormalizeBaseUrl(settings.BaseUrl);
        if (string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrWhiteSpace(settings.Password))
        {
            throw new InvalidOperationException("OpenList 用户名或密码未配置。");
        }

        if (string.IsNullOrWhiteSpace(settings.SourcePath) || string.IsNullOrWhiteSpace(settings.DestinationPath))
        {
            throw new InvalidOperationException("请选择 OpenList 源挂载根目录和目标归档根目录。");
        }

        _ = OpenListClient.NormalizePath(settings.SourcePath);
        _ = OpenListClient.NormalizePath(settings.DestinationPath);
    }

    private static string GetSafeRelativePath(string outputRoot, string absolutePath)
    {
        var relativePath = Path.GetRelativePath(outputRoot, absolutePath);
        if (relativePath == ".." ||
            relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException($"录制文件不在输出根目录内：{absolutePath}");
        }

        return relativePath.Replace('\\', '/');
    }

    private static string NormalizeAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(path, AppContext.BaseDirectory);
    }

    private static string? NormalizeNullableAbsolutePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : NormalizeAbsolutePath(path);

    private static string GetDirectoryName(string path)
    {
        var normalized = OpenListClient.NormalizePath(path);
        var index = normalized.LastIndexOf('/');
        return index <= 0 ? "/" : normalized[..index];
    }

    private static string GetFileName(string path)
    {
        var normalized = OpenListClient.NormalizePath(path);
        var index = normalized.LastIndexOf('/');
        return index < 0 ? normalized : normalized[(index + 1)..];
    }

    private static string AppendTaskConflictSuffix(string path, Guid recordTaskId)
    {
        var directory = GetDirectoryName(path);
        var fileName = GetFileName(path);
        var extension = Path.GetExtension(fileName);
        var stem = extension.Length == 0 ? fileName : fileName[..^extension.Length];
        return OpenListClient.CombinePath(directory, $"{stem}_{recordTaskId.ToString("N")[..8]}{extension}");
    }

    private static bool HasTaskConflictSuffix(string path, Guid recordTaskId) =>
        Path.GetFileNameWithoutExtension(GetFileName(path))
            .EndsWith($"_{recordTaskId.ToString("N")[..8]}", StringComparison.OrdinalIgnoreCase);

    private static RecordArtifactUploadItemResultDto Failure(Guid recordTaskId, string message, string provider) => new()
    {
        RecordTaskId = recordTaskId,
        Success = false,
        Message = message,
        Provider = provider,
        UploadStatus = RecordArtifactUploadStatus.Failed
    };

    private static RecordArtifactUploadItemResultDto SuccessFromExisting(Guid recordTaskId, RecordResult result) => new()
    {
        RecordTaskId = recordTaskId,
        Success = true,
        Message = "该分片已上传。",
        Provider = result.LastUploadProvider,
        RemoteVideoPath = result.RemoteVideoPath,
        RemoteDanmakuPath = result.RemoteDanmakuPath,
        DeletedLocalFilesAfterUpload = result.DeletedLocalFilesAfterUpload,
        UploadStatus = result.UploadStatus,
        ProgressPercent = 100
    };

    private static RecordArtifactUploadItemResultDto QueuedResult(
        Guid recordTaskId,
        RecordResult result,
        RecordUploadJob job,
        string message) => new()
    {
        RecordTaskId = recordTaskId,
        Success = true,
        Message = message,
        Provider = "openlist",
        RemoteVideoPath = result.RemoteVideoPath,
        RemoteDanmakuPath = result.RemoteDanmakuPath,
        DeletedLocalFilesAfterUpload = result.DeletedLocalFilesAfterUpload,
        UploadStatus = job.Status,
        ProgressPercent = job.ProgressPercent,
        AttemptCount = job.AttemptCount,
        NextAttemptAt = job.NextAttemptAt
    };

    private enum TargetVerification
    {
        Missing,
        Match,
        Conflict
    }

    private sealed class OpenListUploadConflictException : Exception
    {
        public OpenListUploadConflictException(string message)
            : base(message)
        {
        }
    }
}

public sealed class OpenListUploadBackgroundService : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OpenListUploadHealthState _healthState;
    private readonly ILogger<OpenListUploadBackgroundService> _logger;

    public OpenListUploadBackgroundService(
        IServiceScopeFactory scopeFactory,
        OpenListUploadHealthState healthState,
        ILogger<OpenListUploadBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _healthState = healthState;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var queue = scope.ServiceProvider.GetRequiredService<OpenListUploadQueueService>();
                _ = await queue.ProcessNextAsync(stoppingToken);
                _healthState.MarkWorkerIteration(DateTimeOffset.UtcNow);

                await Task.Delay(IdleDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _healthState.MarkWorkerError(DateTimeOffset.UtcNow, ex.Message);
                _logger.LogError(ex, "OpenList upload background worker failed");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}

public sealed class OpenListAutomaticRecoveryBackgroundService : BackgroundService
{
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromMinutes(1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OpenListUploadHealthState _healthState;
    private readonly ILogger<OpenListAutomaticRecoveryBackgroundService> _logger;

    public OpenListAutomaticRecoveryBackgroundService(
        IServiceScopeFactory scopeFactory,
        OpenListUploadHealthState healthState,
        ILogger<OpenListAutomaticRecoveryBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _healthState = healthState;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var queue = scope.ServiceProvider.GetRequiredService<OpenListUploadQueueService>();
                var recovered = await queue.RecoverPendingAutomaticUploadsAsync(cancellationToken: stoppingToken);
                _healthState.MarkRecovery(DateTimeOffset.UtcNow, recovered);
                await Task.Delay(RecoveryInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _healthState.MarkRecoveryError(DateTimeOffset.UtcNow, ex.Message);
                _logger.LogError(ex, "OpenList automatic upload recovery failed");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}
