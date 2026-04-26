using LiveRecorder.Application.Models.Recovery;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/recovery")]
public sealed class RecoveryController : ControllerBase
{
    private readonly RecoveryService _recoveryService;

    public RecoveryController(RecoveryService recoveryService)
    {
        _recoveryService = recoveryService;
    }

    [HttpGet]
    public async Task<ActionResult<RecoveryOverviewDto>> Get(CancellationToken cancellationToken) =>
        Ok(await _recoveryService.GetOverviewAsync(cancellationToken));

    [HttpPost("live-rooms/{id:guid}/retry")]
    public async Task<ActionResult<RecoveryActionResultDto>> RetryLiveRoom(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recoveryService.RetryLiveRoomAsync(id, cancellationToken));

    [HttpPost("live-rooms/retry-all")]
    public async Task<ActionResult<RecoveryActionResultDto>> RetryAllLiveRooms(CancellationToken cancellationToken) =>
        Ok(await _recoveryService.RetryAllLiveRoomsAsync(cancellationToken));

    [HttpPost("finalizations/{taskId:guid}/resume")]
    public async Task<ActionResult<RecoveryActionResultDto>> ResumeFinalization(Guid taskId, CancellationToken cancellationToken) =>
        Ok(await _recoveryService.ResumeFinalizationAsync(taskId, cancellationToken));

    [HttpPost("finalizations/resume-all")]
    public async Task<ActionResult<RecoveryActionResultDto>> ResumeAllFinalizations(CancellationToken cancellationToken) =>
        Ok(await _recoveryService.ResumeAllFinalizationsAsync(cancellationToken));
}
