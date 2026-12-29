using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/upload-queue")]
public sealed class UploadQueueController : ControllerBase
{
    private readonly OpenListUploadQueueService _queue;

    public UploadQueueController(OpenListUploadQueueService queue)
    {
        _queue = queue;
    }

    /// <summary>验证 OpenList 连接状态并立即恢复已暂停的上传队列。</summary>
    [HttpPost("openlist/resume")]
    public async Task<ActionResult<UploadQueueHealthDto>> ResumeOpenList(CancellationToken cancellationToken)
    {
        try
        {
            var health = await _queue.ResumeProviderAsync(cancellationToken);
            return Ok(Map(health));
        }
        catch (Exception ex)
        {
            return BadRequest(new
            {
                message = ex.Message,
                queueHealth = Map(_queue.GetHealthSnapshot())
            });
        }
    }

    private static UploadQueueHealthDto Map(OpenListQueueHealthSnapshot health) => new()
    {
        State = health.Status.ToString(),
        IsPaused = health.IsPaused,
        Reason = health.Reason,
        RetryAt = health.RetryAt,
        LastErrorAt = health.LastErrorAt
    };
}
