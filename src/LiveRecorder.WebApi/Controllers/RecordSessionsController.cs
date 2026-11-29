using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using LiveRecorder.Infrastructure.Services.Operations.Handlers;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/record-sessions")]
public sealed class RecordSessionsController : ControllerBase
{
    private static readonly TimeSpan StreamInterval = TimeSpan.FromSeconds(5);
    private readonly RecordSessionService _recordSessionService;
    private readonly RecordUploadService _recordUploadService;
    private readonly CleanupOperationCoordinator _cleanupOperationCoordinator;
    private readonly IDanmakuService _danmakuService;
    private readonly OperationJobCoordinator _operationJobCoordinator;

    public RecordSessionsController(
        RecordSessionService recordSessionService,
        RecordUploadService recordUploadService,
        CleanupOperationCoordinator cleanupOperationCoordinator,
        IDanmakuService danmakuService,
        OperationJobCoordinator operationJobCoordinator)
    {
        _recordSessionService = recordSessionService;
        _recordUploadService = recordUploadService;
        _cleanupOperationCoordinator = cleanupOperationCoordinator;
        _danmakuService = danmakuService;
        _operationJobCoordinator = operationJobCoordinator;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RecordSessionDto>>> List([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken) =>
        Ok(await _recordSessionService.ListAsync(liveRoomId, cancellationToken));

    [HttpGet("page")]
    public async Task<ActionResult<RecordSessionListResponse>> ListPage(
        [FromQuery] Guid? liveRoomId,
        [FromQuery] string? state,
        [FromQuery] string? search,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20,
        CancellationToken cancellationToken = default) =>
        Ok(await _recordSessionService.ListPageAsync(liveRoomId, state, search, skip, take, cancellationToken));

    [HttpGet("stream")]
    public async Task Stream([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";
        Response.Headers.Append("X-Accel-Buffering", "no");
        Response.ContentType = "text/event-stream";

        try
        {
            await Response.WriteAsync($": connected {DateTimeOffset.UtcNow:O}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(StreamInterval, cancellationToken);
                var payload = JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow });
                await Response.WriteAsync($"event: refresh{Environment.NewLine}", cancellationToken);
                await Response.WriteAsync($"data: {payload}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RecordSessionDetailDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await _recordSessionService.GetDetailAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id:guid}/stop")]
    public async Task<ActionResult<RecordSessionDto>> Stop(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordSessionService.StopAsync(id, cancellationToken));

    [HttpPost("delete")]
    public async Task<ActionResult<CleanupOperationDto>> Delete(
        [FromBody] DeleteRecordSessionsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _cleanupOperationCoordinator.EnqueueSelectedAsync(request, cancellationToken));

    [HttpPost("delete-conditional")]
    public async Task<ActionResult<CleanupOperationDto>> DeleteConditional(
        [FromBody] DeleteConditionalSessionsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _cleanupOperationCoordinator.EnqueueConditionalAsync(request, cancellationToken));

    [HttpPost("delete-empty")]
    public async Task<ActionResult<CleanupOperationDto>> DeleteEmpty(
        [FromBody] DeleteEmptyRecordSessionsRequest request,
        CancellationToken cancellationToken = default) =>
        Ok(await _cleanupOperationCoordinator.EnqueueEmptyAsync(request, cancellationToken));

    /// <summary>
    /// Uploads all artifacts of the session as a background operation (OpenList targets only enqueue,
    /// other providers transfer here, which used to block the request).
    /// </summary>
    [HttpPost("{id:guid}/upload")]
    public async Task<ActionResult<OperationJobDto>> Upload(Guid id, CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.UploadSession,
            new RecordSessionOperationPayload { SessionId = id },
            concurrencyKey: $"{OperationJobKinds.UploadSession}:{id}",
            requestedByUserId: HttpContext.Items["CurrentUser"] is AuthenticatedUser user ? user.UserId : null,
            cancellationToken));

    [HttpGet("{id:guid}/danmaku")]
    public async Task<ActionResult<SessionDanmakuResponseDto>> GetDanmaku(Guid id, CancellationToken cancellationToken)
    {
        var result = await _danmakuService.GetSessionDanmakuAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("{id:guid}/playlist")]
    public async Task<ActionResult<SessionPlaylistDto>> GetPlaylist(
        Guid id,
        [FromServices] IRecordMediaService recordMediaService,
        [FromServices] IRecordSessionRepository sessionRepository,
        [FromServices] LinkGenerator linkGenerator,
        CancellationToken cancellationToken)
    {
        var session = await sessionRepository.GetByIdAsync(id, cancellationToken);
        if (session is null)
        {
            return NotFound();
        }

        var segments = new List<SessionPlaylistSegmentDto>();
        foreach (var task in session.RecordTasks
                     .Where(item => item.Status is RecordTaskStatus.Completed or RecordTaskStatus.Stopped)
                     .OrderBy(item => item.SegmentIndex)
                     .ThenBy(item => item.CreatedAt))
        {
            try
            {
                var ticket = await recordMediaService.CreatePreviewTicketAsync(task.Id, cancellationToken);
                var ticketUrl = linkGenerator.GetUriByAction(
                                    HttpContext,
                                    action: nameof(MediaController.GetRecordTaskMedia),
                                    controller: "Media",
                                    values: new { ticket = ticket.Ticket })
                                ?? $"{Request.Scheme}://{Request.Host}/media/record-tasks/{ticket.Ticket}";

                segments.Add(new SessionPlaylistSegmentDto
                {
                    RecordTaskId = task.Id,
                    SegmentIndex = task.SegmentIndex,
                    PreviewTicketUrl = ticketUrl,
                    DurationSeconds = task.DurationSeconds
                });
            }
            catch
            {
                // Skip segments that can't be previewed
            }
        }

        if (segments.Count == 0)
        {
            return NotFound();
        }

        return Ok(new SessionPlaylistDto
        {
            RecordSessionId = session.Id,
            LiveRoomTitle = session.LiveRoom?.Title ?? "-",
            Segments = segments
        });
    }
}
