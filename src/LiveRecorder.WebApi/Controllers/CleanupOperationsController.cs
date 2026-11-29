using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/cleanup-operations")]
public sealed class CleanupOperationsController : ControllerBase
{
    private readonly CleanupOperationCoordinator _cleanupOperationCoordinator;

    public CleanupOperationsController(CleanupOperationCoordinator cleanupOperationCoordinator)
    {
        _cleanupOperationCoordinator = cleanupOperationCoordinator;
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CleanupOperationDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var operation = await _cleanupOperationCoordinator.GetAsync(id, cancellationToken);
        return operation is null ? NotFound() : Ok(operation);
    }

    /// <summary>Cancels a queued or running cleanup operation. Running operations stop at the next batch boundary.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<CleanupOperationDto>> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var operation = await _cleanupOperationCoordinator.RequestCancelAsync(id, cancellationToken);
        return operation is null ? NotFound() : Accepted(operation);
    }
}
