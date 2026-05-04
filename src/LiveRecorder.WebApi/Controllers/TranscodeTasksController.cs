using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/transcode-tasks")]
public sealed class TranscodeTasksController : ControllerBase
{
    private readonly TranscodeTaskService _transcodeTaskService;

    public TranscodeTasksController(TranscodeTaskService transcodeTaskService)
    {
        _transcodeTaskService = transcodeTaskService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TranscodeTaskItemDto>>> List(CancellationToken cancellationToken) =>
        Ok(await _transcodeTaskService.ListAsync(cancellationToken));
}
