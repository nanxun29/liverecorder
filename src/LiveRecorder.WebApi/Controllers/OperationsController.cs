using System.Text.Json;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

/// <summary>
/// Uniform handle for every long running operation: submit (from the feature endpoints), watch
/// progress, cancel. Nothing here blocks on the actual work — the background worker does it.
/// </summary>
[ApiController]
[Route("api/operations")]
public sealed class OperationsController : ControllerBase
{
    private static readonly TimeSpan SseHeartbeatInterval = TimeSpan.FromSeconds(15);
    private readonly OperationJobCoordinator _coordinator;
    private readonly OperationJobBroadcaster _broadcaster;

    public OperationsController(OperationJobCoordinator coordinator, OperationJobBroadcaster broadcaster)
    {
        _coordinator = coordinator;
        _broadcaster = broadcaster;
    }

    /// <summary>列出后台异步任务（支持仅筛选运行中任务）。</summary>
    [HttpGet]
    public async Task<ActionResult<OperationJobListResponse>> List(
        [FromQuery] bool active = false,
        [FromQuery] int take = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await _coordinator.ListAsync(active, take, cancellationToken));

    /// <summary>根据任务 ID 查询后台异步任务的状态、进度与执行结果（用于轮询 202 Accepted 接口）。</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OperationJobDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var job = await _coordinator.GetAsync(id, cancellationToken);
        return job is null ? NotFound() : Ok(job);
    }

    /// <summary>请求取消正在排队或执行中的后台异步任务。</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<OperationJobDto>> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var job = await _coordinator.RequestCancelAsync(id, cancellationToken);
        return job is null ? NotFound() : Accepted(job);
    }

    /// <summary>
    /// Server sent events stream of operation progress, so clients follow long operations without
    /// polling. Authenticate with <c>?access_token=</c> (the SSE exemption in
    /// <c>ApiTokenAuthenticationMiddleware</c>).
    /// </summary>
    [HttpGet("stream")]
    public async Task Stream(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";
        Response.Headers.Append("X-Accel-Buffering", "no");
        Response.ContentType = "text/event-stream";

        try
        {
            await Response.WriteAsync($": connected {DateTimeOffset.UtcNow:O}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);

            using var subscription = _broadcaster.Subscribe();

            // Resync: whatever is already queued or running, so a reconnect never loses state.
            var active = await _coordinator.ListAsync(activeOnly: true, take: 50, cancellationToken);
            foreach (var job in active.Items)
            {
                await WriteEventAsync(job, cancellationToken);
            }

            var reader = subscription.Channel.Reader;
            while (!cancellationToken.IsCancellationRequested)
            {
                while (reader.TryRead(out var immediateJob))
                {
                    await WriteEventAsync(immediateJob, cancellationToken);
                }

                using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                heartbeatCts.CancelAfter(SseHeartbeatInterval);
                try
                {
                    if (!await reader.WaitToReadAsync(heartbeatCts.Token))
                    {
                        break;
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    await Response.WriteAsync($": keep-alive {DateTimeOffset.UtcNow:O}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
                    await Response.Body.FlushAsync(cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Client disconnected — nothing to do.
        }
    }

    private async Task WriteEventAsync(OperationJobDto job, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(job, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await Response.WriteAsync($"event: operation{Environment.NewLine}", cancellationToken);
        await Response.WriteAsync($"data: {payload}{Environment.NewLine}{Environment.NewLine}", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    }
}
