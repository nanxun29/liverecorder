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

    [HttpGet("recording-failures")]
    public async Task<ActionResult<RecordingFailureListResponse>> ListRecordingFailures(
        [FromQuery] string? failureKind,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20,
        CancellationToken cancellationToken = default) =>
        Ok(await _recoveryService.ListRecordingFailuresAsync(failureKind, skip, take, cancellationToken));

    [HttpPost("recording-failures/{taskId:guid}/accept")]
    public async Task<ActionResult<RecoveryActionResultDto>> AcceptRecordingFailure(
        Guid taskId,
        [FromBody] AcceptRecordingArtifactRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _recoveryService.AcceptRecordingArtifactAsync(taskId, request.ConfirmShortArtifact, cancellationToken));

    [HttpPost("recording-failures/{taskId:guid}/repair")]
    public async Task<ActionResult<RecoveryActionResultDto>> RepairRecordingFailure(
        Guid taskId,
        CancellationToken cancellationToken) =>
        Ok(await _recoveryService.RepairRecordingArtifactAsync(taskId, cancellationToken));
}
