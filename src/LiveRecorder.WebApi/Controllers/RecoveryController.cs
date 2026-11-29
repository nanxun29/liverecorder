using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.Recovery;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using LiveRecorder.Infrastructure.Services.Operations.Handlers;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/recovery")]
public sealed class RecoveryController : ControllerBase
{
    private readonly RecoveryService _recoveryService;
    private readonly OperationJobCoordinator _operationJobCoordinator;

    public RecoveryController(RecoveryService recoveryService, OperationJobCoordinator operationJobCoordinator)
    {
        _recoveryService = recoveryService;
        _operationJobCoordinator = operationJobCoordinator;
    }

    [HttpGet]
    public async Task<ActionResult<RecoveryOverviewDto>> Get(CancellationToken cancellationToken) =>
        Ok(await _recoveryService.GetOverviewAsync(cancellationToken));

    [HttpPost("live-rooms/{id:guid}/retry")]
    public async Task<ActionResult<RecoveryActionResultDto>> RetryLiveRoom(Guid id, CancellationToken cancellationToken) =>
        Ok(await _recoveryService.RetryLiveRoomAsync(id, cancellationToken));

    /// <summary>Retries every recoverable live room as a cancellable background operation.</summary>
    [HttpPost("live-rooms/retry-all")]
    public async Task<ActionResult<OperationJobDto>> RetryAllLiveRooms(CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecoveryRetryLiveRooms,
            new { },
            concurrencyKey: OperationJobKinds.RecoveryRetryLiveRooms,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    [HttpPost("finalizations/{taskId:guid}/resume")]
    public async Task<ActionResult<OperationJobDto>> ResumeFinalization(Guid taskId, CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecoveryResumeFinalization,
            new RecordTaskOperationPayload { TaskId = taskId },
            concurrencyKey: $"{OperationJobKinds.RecoveryResumeFinalization}:{taskId}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    /// <summary>Resumes every recoverable finalization as a cancellable background operation.</summary>
    [HttpPost("finalizations/resume-all")]
    public async Task<ActionResult<OperationJobDto>> ResumeAllFinalizations(CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecoveryResumeFinalizations,
            new { },
            concurrencyKey: OperationJobKinds.RecoveryResumeFinalizations,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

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

    /// <summary>Repairs a failed artifact as a cancellable background operation (ffmpeg remux).</summary>
    [HttpPost("recording-failures/{taskId:guid}/repair")]
    public async Task<ActionResult<OperationJobDto>> RepairRecordingFailure(
        Guid taskId,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.RecoveryRepairArtifact,
            new RecordTaskOperationPayload { TaskId = taskId },
            concurrencyKey: $"{OperationJobKinds.RecoveryRepairArtifact}:{taskId}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    private Guid? CurrentUserId() =>
        HttpContext.Items["CurrentUser"] is AuthenticatedUser user ? user.UserId : null;
}
