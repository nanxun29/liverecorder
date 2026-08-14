using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;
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

    public RecordTasksController(
        RecordService recordService,
        RecordUploadService recordUploadService,
        IRecordResultRepository recordResultRepository,
        IRecordMediaService recordMediaService,
        IDanmakuService danmakuService,
        LinkGenerator linkGenerator,
        OpenListUploadQueueService openListUploadQueue)
    {
        _recordService = recordService;
        _recordUploadService = recordUploadService;
        _recordResultRepository = recordResultRepository;
        _recordMediaService = recordMediaService;
        _danmakuService = danmakuService;
        _linkGenerator = linkGenerator;
        _openListUploadQueue = openListUploadQueue;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RecordTaskDto>>> List([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken) =>
        Ok(await _recordService.ListAsync(liveRoomId, cancellationToken));

    [HttpGet("upload-status")]
    public async Task<ActionResult<UploadTaskListResponse>> ListUploadStatus(
        [FromQuery] int? uploadStatus,
        [FromQuery] string? query,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        CancellationToken cancellationToken = default)
    {
        var filter = uploadStatus.HasValue && Enum.IsDefined(typeof(RecordArtifactUploadStatus), uploadStatus.Value)
            ? (RecordArtifactUploadStatus)uploadStatus.Value
            : (RecordArtifactUploadStatus?)null;

        var items = await _recordResultRepository.ListUploadStatusAsync(filter, query, skip, take, cancellationToken);
        var totalCount = await _recordResultRepository.CountUploadStatusAsync(filter, query, cancellationToken);
        var pendingUploadMetrics = await _recordResultRepository.GetPendingUploadMetricsAsync(cancellationToken);
        var notUploadedCount = pendingUploadMetrics.Count;
        var failedArtifactCount = await _recordResultRepository.CountFailedArtifactAsync(cancellationToken);
        var succeededCount = await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.Succeeded, null, cancellationToken);
        var failedCount = await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.Failed, null, cancellationToken);
        var queuedCount = await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.Queued, null, cancellationToken);
        var uploadingCount = await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.Uploading, null, cancellationToken);
        var waitingRetryCount = await _recordResultRepository.CountUploadStatusAsync(RecordArtifactUploadStatus.WaitingRetry, null, cancellationToken);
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
    public async Task<ActionResult<RecordTaskDto>> Start([FromBody] StartRecordTaskRequest request, CancellationToken cancellationToken) =>
        Ok(await _recordService.StartAsync(request, cancellationToken));

    [HttpPost("{id:guid}/stop")]
    public async Task<ActionResult<RecordTaskDto>> Stop(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordService.StopAsync(id, cancellationToken));

    [HttpPost("delete")]
    public async Task<ActionResult<DeleteCompletedRecordTasksResultDto>> Delete(
        [FromBody] DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _recordService.DeleteTasksAsync(request, cancellationToken));

    [HttpPost("delete-completed")]
    public async Task<ActionResult<DeleteCompletedRecordTasksResultDto>> DeleteCompleted(
        [FromBody] DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _recordService.DeleteTasksAsync(request, cancellationToken));

    [HttpPost("delete-missing-files")]
    public async Task<ActionResult<DeleteCompletedRecordTasksResultDto>> DeleteMissingFiles(
        [FromBody] DeleteMissingFileRecordTasksRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _recordService.DeleteMissingFileTasksAsync(request, cancellationToken));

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

    [HttpPost("{id:guid}/transcode")]
    public async Task<ActionResult<RecordTaskDetailDto>> StartManualTranscode(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordService.StartManualTranscodeAsync(id, cancellationToken));

    [HttpPost("{id:guid}/trigger-segment-completed")]
    public async Task<ActionResult<ManualSegmentCompletedTriggerResultDto>> TriggerSegmentCompleted(
        Guid id,
        CancellationToken cancellationToken) =>
        Ok(await _recordService.TriggerSegmentCompletedEventAsync(id, cancellationToken));

    [HttpPost("{id:guid}/upload")]
    public async Task<ActionResult<RecordArtifactUploadItemResultDto>> Upload(Guid id, CancellationToken cancellationToken)
    {
        var result = await _recordUploadService.UploadTaskAsync(id, cancellationToken);
        return result.UploadStatus is RecordArtifactUploadStatus.Queued or RecordArtifactUploadStatus.WaitingRetry
            ? Accepted(result)
            : Ok(result);
    }

    [HttpPost("{id:guid}/upload/retry")]
    public async Task<ActionResult<RecordArtifactUploadItemResultDto>> RetryUpload(Guid id, CancellationToken cancellationToken)
    {
        var result = await _recordUploadService.RetryTaskAsync(id, cancellationToken);
        return result.Success ? Accepted(result) : BadRequest(result);
    }

    [HttpPost("upload/retry")]
    public async Task<ActionResult<RecordArtifactUploadBatchResultDto>> RetryUploads(
        [FromBody] RetryRecordArtifactUploadsRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _recordUploadService.RetryMatchingAsync(request, cancellationToken);
        return result.FailedCount > 0 && result.SuccessCount == 0 ? BadRequest(result) : Accepted(result);
    }

    [HttpGet("{id:guid}/danmaku")]
    public async Task<ActionResult<DanmakuResponseDto>> GetDanmaku(Guid id, CancellationToken cancellationToken)
    {
        var result = await _danmakuService.GetTaskDanmakuAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
