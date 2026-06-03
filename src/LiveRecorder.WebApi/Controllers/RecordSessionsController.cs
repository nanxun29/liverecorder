using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/record-sessions")]
public sealed class RecordSessionsController : ControllerBase
{
    private static readonly TimeSpan StreamInterval = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions StreamJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly RecordSessionService _recordSessionService;
    private readonly RecordUploadService _recordUploadService;
    private readonly CleanupOperationCoordinator _cleanupOperationCoordinator;
    private readonly IDanmakuService _danmakuService;

    public RecordSessionsController(
        RecordSessionService recordSessionService,
        RecordUploadService recordUploadService,
        CleanupOperationCoordinator cleanupOperationCoordinator,
        IDanmakuService danmakuService)
    {
        _recordSessionService = recordSessionService;
        _recordUploadService = recordUploadService;
        _cleanupOperationCoordinator = cleanupOperationCoordinator;
        _danmakuService = danmakuService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RecordSessionDto>>> List([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken) =>
        Ok(await _recordSessionService.ListAsync(liveRoomId, cancellationToken));

    [HttpGet("stream")]
    public async Task Stream([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";
        Response.Headers.Append("X-Accel-Buffering", "no");
        Response.ContentType = "text/event-stream";

        string? lastPayload = null;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var sessions = await _recordSessionService.ListAsync(liveRoomId, cancellationToken);
                var payload = JsonSerializer.Serialize(sessions, StreamJsonOptions);

                if (!string.Equals(payload, lastPayload, StringComparison.Ordinal))
                {
                    await Response.WriteAsync($"event: sessions{Environment.NewLine}", cancellationToken);
                    await Response.WriteAsync($"data: {payload}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
                    lastPayload = payload;
                }
                else
                {
                    await Response.WriteAsync($": keepalive {DateTimeOffset.UtcNow:O}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
                }

                await Response.Body.FlushAsync(cancellationToken);
                await Task.Delay(StreamInterval, cancellationToken);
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

    [HttpPost("{id:guid}/upload")]
    public async Task<ActionResult<RecordArtifactUploadBatchResultDto>> Upload(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordUploadService.UploadSessionAsync(id, cancellationToken));

    [HttpGet("{id:guid}/danmaku")]
    public async Task<ActionResult<SessionDanmakuResponseDto>> GetDanmaku(Guid id, CancellationToken cancellationToken)
    {
        var result = await _danmakuService.GetSessionDanmakuAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
