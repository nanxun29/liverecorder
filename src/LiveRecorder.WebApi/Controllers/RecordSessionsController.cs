using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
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

    public RecordSessionsController(
        RecordSessionService recordSessionService,
        RecordUploadService recordUploadService)
    {
        _recordSessionService = recordSessionService;
        _recordUploadService = recordUploadService;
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
    public async Task<ActionResult<DeleteCompletedRecordTasksResultDto>> Delete(
        [FromBody] DeleteRecordSessionsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _recordSessionService.DeleteAsync(request, cancellationToken));

    [HttpPost("delete-missing-files")]
    public async Task<ActionResult<DeleteCompletedRecordTasksResultDto>> DeleteMissingFiles(
        [FromBody] DeleteMissingFileRecordSessionsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _recordSessionService.DeleteMissingFilesAsync(request, cancellationToken));

    [HttpPost("delete-empty")]
    public async Task<ActionResult<DeleteCompletedRecordTasksResultDto>> DeleteEmpty(
        [FromQuery] bool deleteFiles = false,
        CancellationToken cancellationToken = default) =>
        Ok(await _recordSessionService.DeleteEmptyAsync(deleteFiles, cancellationToken));

    [HttpPost("{id:guid}/upload")]
    public async Task<ActionResult<RecordArtifactUploadBatchResultDto>> Upload(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordUploadService.UploadSessionAsync(id, cancellationToken));
}
