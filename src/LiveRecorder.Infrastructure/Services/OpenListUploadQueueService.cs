using System.Security.Cryptography;
using LiveRecorder.Application.Abstractions.Logging;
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
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ExternalTaskTimeout = TimeSpan.FromHours(24);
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
    private readonly ISystemLogService _systemLogService;

    public OpenListUploadQueueService(
        LiveRecorderDbContext dbContext,
        ISystemSettingsService settingsService,
        IOpenListClient openListClient,
        ISystemLogService systemLogService)
    {
        _dbContext = dbContext;
        _settingsService = settingsService;
        _openListClient = openListClient;
        _systemLogService = systemLogService;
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
            .Where(item => item.RecordSessionId == recordSessionId)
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

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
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
            var waitingJobs = await jobs
                .Where(static item => item.Status == RecordArtifactUploadStatus.WaitingRetry)
                .ToListAsync(cancellationToken);
            job = waitingJobs
                .Where(item => !item.NextAttemptAt.HasValue || item.NextAttemptAt <= now)
                .OrderBy(item => item.NextAttemptAt ?? DateTimeOffset.MinValue)
                .ThenBy(static item => item.RequestedAt)
                .FirstOrDefault();
        }

        if (job?.RecordTask?.Result is null)
        {
            return false;
        }

        var result = job.RecordTask.Result;
        if (job.Status != RecordArtifactUploadStatus.Uploading)
        {
            job.BeginAttempt(now);
            result.MarkUploadStarted("openlist", now);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        try
        {
            var settings = await _settingsService.GetAsync(cancellationToken);
            var connection = new OpenListConnectionRequest
            {
                BaseUrl = job.ProviderEndpoint,
                Username = settings.OpenListUpload.Username,
                Password = settings.OpenListUpload.Password
            };
            await ProcessJobStepAsync(job, result, connection, cancellationToken);
        }
        catch (OpenListUploadConflictException ex)
        {
            await MarkFailedAsync(job, result, ex.Message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await ScheduleRetryOrFailAsync(job, result, ex.Message, clearExternalTask: false, cancellationToken);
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
        else if (job.Status == RecordArtifactUploadStatus.Succeeded)
        {
            return SuccessFromExisting(recordTaskId, result);
        }
        else if (job.Status is RecordArtifactUploadStatus.Queued or RecordArtifactUploadStatus.Uploading or RecordArtifactUploadStatus.WaitingRetry)
        {
            return QueuedResult(recordTaskId, result, job, "该分片已在 OpenList 上传队列中。");
        }
        else
        {
            job.RefreshRequest(
                endpoint,
                sourceVideoPath,
                targetVideoPath,
                videoSizeBytes,
                sourceDanmakuPath,
                targetDanmakuPath,
                danmakuSizeBytes,
                settings.DeleteLocalFilesAfterUpload,
                now);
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

    private async Task ProcessJobStepAsync(
        RecordUploadJob job,
        RecordResult result,
        OpenListConnectionRequest connection,
        CancellationToken cancellationToken)
    {
        if (job.CurrentArtifact == RecordUploadArtifactStage.Completed)
        {
            await CompleteJobAsync(job, result, cancellationToken);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var targetPath = job.GetCurrentTargetPath();
        var expectedSize = job.GetCurrentSizeBytes();
        var localPath = GetCurrentLocalPath(job, result);

        if (job.VerificationStartedAt.HasValue)
        {
            var verification = await VerifyTargetAsync(connection, targetPath, localPath, expectedSize, cancellationToken);
            if (verification == TargetVerification.Match)
            {
                await CompleteCurrentArtifactAsync(job, result, cancellationToken);
                return;
            }

            if (verification == TargetVerification.Conflict)
            {
                throw new OpenListUploadConflictException($"目标文件 '{targetPath}' 已存在但内容不一致。");
            }

            if (now - job.VerificationStartedAt.Value < VerificationTimeout)
            {
                return;
            }

            await ScheduleRetryOrFailAsync(job, result, $"OpenList 任务结束后两分钟内仍未发现目标文件 '{targetPath}'。", true, cancellationToken);
            return;
        }

        if (!string.IsNullOrWhiteSpace(job.ExternalTaskId))
        {
            if (job.ExternalTaskStartedAt.HasValue && now - job.ExternalTaskStartedAt.Value > ExternalTaskTimeout)
            {
                await ScheduleRetryOrFailAsync(job, result, $"OpenList 复制任务运行超过 24 小时：{job.ExternalTaskId}", true, cancellationToken);
                return;
            }

            var task = await _openListClient.TryGetCopyTaskAsync(connection, job.ExternalTaskId, cancellationToken);
            if (task is null)
            {
                var missingTaskVerification = await VerifyTargetAsync(connection, targetPath, localPath, expectedSize, cancellationToken);
                if (missingTaskVerification == TargetVerification.Match)
                {
                    await CompleteCurrentArtifactAsync(job, result, cancellationToken);
                }
                else if (missingTaskVerification == TargetVerification.Conflict)
                {
                    throw new OpenListUploadConflictException($"目标文件 '{targetPath}' 已存在但内容不一致。");
                }
                else
                {
                    await ScheduleRetryOrFailAsync(job, result, $"OpenList 复制任务不存在：{job.ExternalTaskId}", true, cancellationToken);
                }

                return;
            }

            job.SetProgress(job.CalculateOverallProgress(task.Progress), now);
            if (task.State == 2)
            {
                job.StartVerification(now);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await ProcessJobStepAsync(job, result, connection, cancellationToken);
                return;
            }

            if (task.State is 4 or 7)
            {
                var error = string.IsNullOrWhiteSpace(task.Error)
                    ? $"OpenList 复制任务以状态 {task.State} 结束。"
                    : task.Error;
                await ScheduleRetryOrFailAsync(job, result, error, true, cancellationToken);
                return;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        // OpenList returns code 500 when refreshing a directory that does not
        // exist yet. Create the complete streamer/date hierarchy before the
        // first target probe so a new recording path can be uploaded normally.
        await _openListClient.EnsureDirectoryAsync(connection, GetDirectoryName(targetPath), cancellationToken);

        var existingTarget = await VerifyTargetAsync(connection, targetPath, localPath, expectedSize, cancellationToken);
        if (existingTarget == TargetVerification.Match)
        {
            await CompleteCurrentArtifactAsync(job, result, cancellationToken);
            return;
        }

        if (existingTarget == TargetVerification.Conflict)
        {
            throw new OpenListUploadConflictException($"目标文件 '{targetPath}' 已存在但内容不一致。");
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

        var copyResult = await _openListClient.CopyFileAsync(connection, sourcePath, targetPath, cancellationToken);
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

    private async Task CompleteCurrentArtifactAsync(
        RecordUploadJob job,
        RecordResult result,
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
            await CompleteJobAsync(job, result, cancellationToken);
        }
    }

    private async Task CompleteJobAsync(
        RecordUploadJob job,
        RecordResult result,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var deletedLocalFiles = false;
        string? cleanupWarning = null;
        if (job.DeleteLocalFilesAfterUpload)
        {
            try
            {
                deletedLocalFiles = DeleteLocalArtifacts(job, result);
            }
            catch (Exception ex)
            {
                cleanupWarning = ex.Message;
            }
        }

        job.MarkSucceeded(now);
        result.MarkUploadSucceeded(
            "openlist",
            job.TargetVideoPath,
            job.TargetDanmakuPath,
            deletedLocalFiles,
            now);
        await _dbContext.SaveChangesAsync(cancellationToken);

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

    private async Task ScheduleRetryOrFailAsync(
        RecordUploadJob job,
        RecordResult result,
        string error,
        bool clearExternalTask,
        CancellationToken cancellationToken)
    {
        if (job.AttemptCount >= MaxAttempts)
        {
            await MarkFailedAsync(job, result, error, cancellationToken);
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
        CancellationToken cancellationToken)
    {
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
            return TargetVerification.Match;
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

    private static bool DeleteLocalArtifacts(RecordUploadJob job, RecordResult result)
    {
        var paths = new List<string> { NormalizeAbsolutePath(result.FilePath) };
        if (!string.IsNullOrWhiteSpace(job.SourceDanmakuPath))
        {
            var danmakuPath = NormalizeNullableAbsolutePath(result.DanmakuFilePath);
            if (!string.IsNullOrWhiteSpace(danmakuPath))
            {
                paths.Add(danmakuPath);
            }
        }

        var artifactPaths = paths.Where(static path => !string.IsNullOrWhiteSpace(path)).ToArray();

        foreach (var path in artifactPaths)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        return artifactPaths.Length > 0 && artifactPaths.All(static path => !File.Exists(path));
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

    private static RecordArtifactUploadItemResultDto Failure(Guid recordTaskId, string message, string provider) => new()
    {
        RecordTaskId = recordTaskId,
        Success = false,
        Message = message,
        Provider = provider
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
    private readonly ILogger<OpenListUploadBackgroundService> _logger;

    public OpenListUploadBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<OpenListUploadBackgroundService> logger)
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
                var queue = scope.ServiceProvider.GetRequiredService<OpenListUploadQueueService>();
                var processed = await queue.ProcessNextAsync(stoppingToken);
                if (!processed)
                {
                    await Task.Delay(IdleDelay, stoppingToken);
                }
                else
                {
                    await Task.Delay(IdleDelay, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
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
