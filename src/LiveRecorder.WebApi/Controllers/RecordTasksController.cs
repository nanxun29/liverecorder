using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using LiveRecorder.Infrastructure.Services.Operations.Handlers;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/record-tasks")]
public sealed class RecordTasksController : ControllerBase
{
    private readonly RecordService _recordService;
    private readonly RecordUploadService _recordUploadService;
    private readonly IRecordResultRepository _recordResultRepository;
    private readonly IRecordMediaService _recordMediaService;
    private readonly IDanmakuService _danmakuService;
    private readonly LinkGenerator _linkGenerator;
    private readonly OpenListUploadQueueService _openListUploadQueue;
    private readonly OperationJobCoordinator _operationJobCoordinator;

    public RecordTasksController(
        RecordService recordService,
        RecordUploadService recordUploadService,
        IRecordResultRepository recordResultRepository,
        IRecordMediaService recordMediaService,
        IDanmakuService danmakuService,
        LinkGenerator linkGenerator,
        OpenListUploadQueueService openListUploadQueue,
        OperationJobCoordinator operationJobCoordinator)
    {
        _recordService = recordService;
        _recordUploadService = recordUploadService;
        _recordResultRepository = recordResultRepository;
        _recordMediaService = recordMediaService;
        _danmakuService = danmakuService;
        _linkGenerator = linkGenerator;
        _openListUploadQueue = openListUploadQueue;
        _operationJobCoordinator = operationJobCoordinator;
    }

    private async Task<OperationJobDto> EnqueueTaskDeleteAsync(
        string kind,
        DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        await _operationJobCoordinator.EnqueueAsync(
            kind,
            request,
            concurrencyKey: kind,
            requestedByUserId: CurrentUserId(),
            cancellationToken);

    private Guid? CurrentUserId() =>
        HttpContext.Items["CurrentUser"] is LiveRecorder.Application.Models.Auth.AuthenticatedUser user
            ? user.UserId
            : null;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RecordTaskDto>>> List([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken) =>
        Ok(await _recordService.ListAsync(liveRoomId, cancellationToken));

    /// <summary>分页查询录制产物上传任务列表与各状态计数。</summary>
    /// <param name="uploadStatus">上传状态筛选（可选）：支持 all 或单个 RecordArtifactUploadStatus 名称/数字：NotUploaded(0)、Succeeded(1)、Failed(2)、Uploading(3)、Queued(4)、WaitingRetry(5)。</param>
    /// <param name="query">按直播间标题、主播、房间号或文件路径关键词搜索（可选）。</param>
    /// <param name="skip">跳过条数，默认 0。</param>
    /// <param name="take">返回条数，范围 1-200，默认 50。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [HttpGet("upload-status")]
    public async Task<ActionResult<UploadTaskListResponse>> ListUploadStatus(
        [FromQuery] string? uploadStatus,
        [FromQuery] string? query,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        CancellationToken cancellationToken = default)
    {
        var filter = ResolveUploadStatusFilter(uploadStatus);
        var normalizedSkip = Math.Max(0, skip);
        var normalizedTake = Math.Clamp(take, 1, 200);

        var items = await _recordResultRepository.ListUploadStatusAsync(filter, query, normalizedSkip, normalizedTake, cancellationToken);
        var totalCount = await _recordResultRepository.CountUploadStatusAsync(filter, query, cancellationToken);
        var pendingUploadMetrics = await _recordResultRepository.GetPendingUploadMetricsAsync(cancellationToken);
        var notUploadedCount = pendingUploadMetrics.Count;
        var failedArtifactCount = await _recordResultRepository.CountFailedArtifactAsync(cancellationToken);
        var statusCounts = await _recordResultRepository.CountByUploadStatusAsync(cancellationToken);
        var succeededCount = statusCounts.GetValueOrDefault(RecordArtifactUploadStatus.Succeeded);
        var failedCount = statusCounts.GetValueOrDefault(RecordArtifactUploadStatus.Failed);
        var queuedCount = statusCounts.GetValueOrDefault(RecordArtifactUploadStatus.Queued);
        var uploadingCount = statusCounts.GetValueOrDefault(RecordArtifactUploadStatus.Uploading);
        var waitingRetryCount = statusCounts.GetValueOrDefault(RecordArtifactUploadStatus.WaitingRetry);
        var hasQuery = !string.IsNullOrWhiteSpace(query);
        var matchingFailedCount = filter is null or RecordArtifactUploadStatus.Failed
            ? hasQuery
                ? await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.Failed, query, cancellationToken)
                : failedCount
            : 0;
        var matchingWaitingRetryCount = filter is null or RecordArtifactUploadStatus.WaitingRetry
            ? hasQuery
                ? await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.WaitingRetry, query, cancellationToken)
                : waitingRetryCount
            : 0;
        var health = _openListUploadQueue.GetHealthSnapshot();

        return Ok(new UploadTaskListResponse
        {
            Items = items.Select(MapUploadTaskItem).ToList(),
            TotalCount = totalCount,
            NotUploadedCount = notUploadedCount,
            FailedArtifactCount = failedArtifactCount,
            SucceededCount = succeededCount,
            FailedCount = failedCount,
            QueuedCount = queuedCount,
            UploadingCount = uploadingCount,
            WaitingRetryCount = waitingRetryCount,
            MatchingRetryableCount = matchingFailedCount + matchingWaitingRetryCount,
            QueueHealth = new UploadQueueHealthDto
            {
                State = health.Status.ToString(),
                IsPaused = health.IsPaused,
                Reason = health.Reason,
                RetryAt = health.RetryAt,
                LastErrorAt = health.LastErrorAt
            }
        });
    }

    private static RecordArtifactUploadStatus? ResolveUploadStatusFilter(string? uploadStatus)
    {
        if (string.IsNullOrWhiteSpace(uploadStatus))
        {
            return null;
        }

        var normalized = uploadStatus.Trim();
        if (string.Equals(normalized, "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Enum.TryParse<RecordArtifactUploadStatus>(normalized, ignoreCase: true, out var parsed) &&
            Enum.IsDefined(typeof(RecordArtifactUploadStatus), parsed))
        {
            return parsed;
        }

        throw new ArgumentException(
            $"Unsupported upload status filter '{normalized}'. Supported values: all, NotUploaded(0), Succeeded(1), Failed(2), Uploading(3), Queued(4), WaitingRetry(5).",
            nameof(uploadStatus));
    }

    private static UploadTaskItemDto MapUploadTaskItem((RecordResult Result, RecordTask Task) pair)
    {
        var (result, task) = pair;
        var liveRoom = task.LiveRoom;
        var uploadJob = task.UploadJob;

        return new UploadTaskItemDto
        {
            RecordTaskId = task.Id,
            RecordSessionId = task.RecordSessionId,
            LiveRoomId = task.LiveRoomId,
            LiveRoomTitle = liveRoom?.Title ?? liveRoom?.AnchorName ?? liveRoom?.RoomId ?? "Unknown Room",
            Platform = (int)(liveRoom?.Platform ?? LivePlatformType.Unknown),
            RoomId = liveRoom?.RoomId ?? string.Empty,
            SegmentIndex = task.SegmentIndex,
            OutputFormat = task.OutputFormat.ToString(),
            FilePath = result.FilePath,
            FileSizeBytes = result.FileSizeBytes,
            DanmakuFilePath = result.DanmakuFilePath,
            UploadStatus = result.UploadStatus,
            LastUploadProvider = result.LastUploadProvider,
            RemoteVideoPath = result.RemoteVideoPath,
            RemoteDanmakuPath = result.RemoteDanmakuPath,
            LastUploadedAt = result.LastUploadedAt,
            UploadErrorMessage = result.UploadErrorMessage,
            DeletedLocalFilesAfterUpload = result.DeletedLocalFilesAfterUpload,
            CreatedAt = result.CreatedAt,
            UploadProgressPercent = uploadJob?.ProgressPercent,
            UploadAttemptCount = uploadJob?.AttemptCount ?? 0,
            NextUploadAttemptAt = uploadJob?.NextAttemptAt,
            CurrentUploadArtifact = uploadJob?.CurrentArtifact.ToString(),
            ExternalUploadTaskId = uploadJob?.ExternalTaskId
        };
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RecordTaskDetailDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await _recordService.GetDetailAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("start")]
    public async Task<ActionResult<OperationJobDto>> Start(
        [FromBody] StartRecordTaskRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskStart,
            request,
            concurrencyKey: $"{OperationJobKinds.RecordTaskStart}:{request.LiveRoomId}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("{id:guid}/stop")]
    public async Task<ActionResult<RecordTaskDto>> Stop(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordService.StopAsync(id, cancellationToken));

    [HttpPost("delete")]
    public async Task<ActionResult<OperationJobDto>> Delete(
        [FromBody] DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await EnqueueTaskDeleteAsync(OperationJobKinds.RecordTaskDelete, request, cancellationToken));

    [HttpPost("delete-completed")]
    public async Task<ActionResult<OperationJobDto>> DeleteCompleted(
        [FromBody] DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await EnqueueTaskDeleteAsync(OperationJobKinds.RecordTaskDelete, request, cancellationToken));

    [HttpPost("delete-missing-files")]
    public async Task<ActionResult<OperationJobDto>> DeleteMissingFiles(
        [FromBody] DeleteMissingFileRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskDeleteMissingFiles,
            request,
            concurrencyKey: OperationJobKinds.RecordTaskDeleteMissingFiles,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("{id:guid}/preview-ticket")]
    public async Task<ActionResult<RecordPreviewTicketDto>> CreatePreviewTicket(Guid id, CancellationToken cancellationToken)
    {
        var previewTicket = await _recordMediaService.CreatePreviewTicketAsync(id, cancellationToken);
        var mediaUrl = _linkGenerator.GetUriByAction(
                           HttpContext,
                           action: nameof(MediaController.GetRecordTaskMedia),
                           controller: "Media",
                           values: new { ticket = previewTicket.Ticket })
                       ?? $"{Request.Scheme}://{Request.Host}/media/record-tasks/{previewTicket.Ticket}";

        return Ok(new RecordPreviewTicketDto
        {
            Url = mediaUrl,
            ExpiresAt = previewTicket.ExpiresAt
        });
    }

    /// <summary>Starts a manual MP4 finalization as a cancellable background operation.</summary>
    [HttpPost("{id:guid}/transcode")]
    public async Task<ActionResult<OperationJobDto>> StartManualTranscode(Guid id, CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskTranscode,
            new RecordTaskOperationPayload { TaskId = id },
            concurrencyKey: $"{OperationJobKinds.RecordTaskTranscode}:{id}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("{id:guid}/trigger-segment-completed")]
    public async Task<ActionResult<OperationJobDto>> TriggerSegmentCompleted(
        Guid id,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecordTaskEventScript,
            new RecordTaskOperationPayload { TaskId = id },
            concurrencyKey: $"{OperationJobKinds.RecordTaskEventScript}:{id}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("{id:guid}/upload")]
    public async Task<ActionResult<OperationJobDto>> Upload(Guid id, CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.UploadTask,
            new RecordTaskOperationPayload { TaskId = id },
            concurrencyKey: $"{OperationJobKinds.UploadTask}:{id}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("upload/batch")]
    public async Task<ActionResult<OperationJobDto>> UploadBatch(
        [FromBody] BatchUploadRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.UploadBatchTasks,
            request,
            concurrencyKey: OperationJobKinds.UploadBatchTasks,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("{id:guid}/upload/retry")]
    public async Task<ActionResult<OperationJobDto>> RetryUpload(Guid id, CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.UploadTask,
            new RecordTaskOperationPayload { TaskId = id },
            concurrencyKey: null,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("upload/retry")]
    public async Task<ActionResult<OperationJobDto>> RetryUploads(
        [FromBody] RetryRecordArtifactUploadsRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.UploadRetryMatching,
            request,
            concurrencyKey: OperationJobKinds.UploadRetryMatching,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpGet("{id:guid}/danmaku")]
    public async Task<ActionResult<DanmakuResponseDto>> GetDanmaku(Guid id, CancellationToken cancellationToken)
    {
        var result = await _danmakuService.GetTaskDanmakuAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
