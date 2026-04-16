using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/record-sessions")]
public sealed class RecordSessionsController : ControllerBase
{
    private readonly RecordSessionService _recordSessionService;

    public RecordSessionsController(RecordSessionService recordSessionService)
    {
        _recordSessionService = recordSessionService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RecordSessionDto>>> List([FromQuery] Guid? liveRoomId, CancellationToken cancellationToken) =>
        Ok(await _recordSessionService.ListAsync(liveRoomId, cancellationToken));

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
}
