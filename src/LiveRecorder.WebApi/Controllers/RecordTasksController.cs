using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/record-tasks")]
public sealed class RecordTasksController : ControllerBase
{
    private readonly RecordService _recordService;
    private readonly RecordUploadService _recordUploadService;
    private readonly LinkGenerator _linkGenerator;

    public RecordTasksController(
        RecordService recordService,
        RecordUploadService recordUploadService,
        LinkGenerator linkGenerator)
    {
        _recordService = recordService;
        _recordUploadService = recordUploadService;
        _linkGenerator = linkGenerator;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RecordTaskDto>>> List([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken) =>
        Ok(await _recordService.ListAsync(liveRoomId, cancellationToken));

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

    [HttpPost("{id:guid}/preview-ticket")]
    public async Task<ActionResult<RecordPreviewTicketDto>> CreatePreviewTicket(Guid id, CancellationToken cancellationToken)
    {
        var baseUrl = _linkGenerator.GetUriByAction(
                          HttpContext,
                          action: nameof(MediaController.GetRecordTaskMedia),
                          controller: "Media",
                          values: new { ticket = "placeholder" })
                      ?? $"{Request.Scheme}://{Request.Host}/media/record-tasks/placeholder";

        var mediaBaseUrl = baseUrl[..baseUrl.LastIndexOf('/')];
        return Ok(await _recordService.CreatePreviewTicketAsync(id, mediaBaseUrl, cancellationToken));
    }

    [HttpPost("{id:guid}/transcode")]
    public async Task<ActionResult<RecordTaskDetailDto>> StartManualTranscode(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordService.StartManualTranscodeAsync(id, cancellationToken));

    [HttpPost("{id:guid}/upload")]
    public async Task<ActionResult<RecordArtifactUploadItemResultDto>> Upload(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recordUploadService.UploadTaskAsync(id, cancellationToken));
}
