using System.Text;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/live-rooms")]
public sealed class LiveRoomsController : ControllerBase
{
    private readonly LiveRoomService _liveRoomService;
    private readonly OperationJobCoordinator _operationJobCoordinator;

    public LiveRoomsController(LiveRoomService liveRoomService, OperationJobCoordinator operationJobCoordinator)
    {
        _liveRoomService = liveRoomService;
        _operationJobCoordinator = operationJobCoordinator;
    }

    /// <summary>获取全部已监控直播间列表及当前开播/录制状态。</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<LiveRoomDto>>> List(CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.ListAsync(cancellationToken));

    [HttpGet("export")]
    public async Task<FileContentResult> Export(CancellationToken cancellationToken)
    {
        var content = await _liveRoomService.ExportAsync(cancellationToken);
        var fileName = $"live-rooms-{DateTimeOffset.Now:yyyyMMddHHmmss}.txt";
        return File(
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(content),
            "text/plain; charset=utf-8",
            fileName);
    }

    /// <summary>根据直播间 ID 获取单个直播间详情与生效录制配置。</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<LiveRoomDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await _liveRoomService.GetAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 添加直播间。常见链接或房间号本地快速解析后立即入库（200 OK）并在后台异步探活；
    /// 短链等需要联网重定向解析的链接自动转为后台任务（202 Accepted）。
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(LiveRoomDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(OperationJobDto), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Create([FromBody] CreateLiveRoomRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Url) ||
            (!request.DetectImmediately &&
             _liveRoomService.TryParseRoomLocally(request.Url, request.PlatformOverride, out _)))
        {
            return Ok(await _liveRoomService.CreateAsync(request, cancellationToken));
        }

        var job = await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.LiveRoomCreate,
            request,
            concurrencyKey: null,
            requestedByUserId: CurrentUserId(),
            cancellationToken);
        return Accepted(job);
    }

    /// <summary>批量导入直播间（后台异步执行，返回 202 OperationJobDto）。</summary>
    [HttpPost("import")]
    public async Task<ActionResult<OperationJobDto>> Import(
        [FromBody] ImportLiveRoomsRequest request,
        CancellationToken cancellationToken)
    {
        var job = await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.LiveRoomImport,
            request,
            concurrencyKey: "liveRooms.import",
            requestedByUserId: CurrentUserId(),
            cancellationToken);
        return Accepted(job);
    }

    /// <summary>立即联网检测并刷新指定直播间的开播状态与主播信息（后台异步执行，返回 202 OperationJobDto）。</summary>
    [HttpPost("{id:guid}/refresh")]
    public async Task<ActionResult<OperationJobDto>> Refresh(Guid id, CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.LiveRoomRefresh,
            new LiveRecorder.Infrastructure.Services.Operations.Handlers.LiveRoomIdOperationPayload { LiveRoomId = id },
            concurrencyKey: $"{OperationJobKinds.LiveRoomRefresh}:{id}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    /// <summary>启用或停用指定直播间的监控与自动录制。</summary>
    [HttpPut("{id:guid}/enabled")]
    public async Task<ActionResult<LiveRoomDto>> SetEnabled(
        Guid id,
        [FromBody] SetLiveRoomEnabledRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.SetEnabledAsync(id, request.IsEnabled, cancellationToken));

    /// <summary>批量启用或停用多个直播间。</summary>
    [HttpPost("batch/enabled")]
    public async Task<ActionResult<BatchLiveRoomsResultDto>> SetEnabledBatch(
        [FromBody] BatchSetLiveRoomsEnabledRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.SetEnabledBatchAsync(request, cancellationToken));

    /// <summary>批量删除多个直播间（仅 Admin 权限密钥可调用，后台异步执行，返回 202 OperationJobDto）。</summary>
    [HttpPost("batch/delete")]
    public async Task<ActionResult<OperationJobDto>> DeleteBatch(
        [FromBody] BatchDeleteLiveRoomsRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.LiveRoomDelete,
            request,
            concurrencyKey: OperationJobKinds.LiveRoomDelete,
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    /// <summary>更新指定直播间的独立录制参数覆盖项（画质、格式、分片时长、弹幕等）。</summary>
    [HttpPut("{id:guid}/settings")]
    public async Task<ActionResult<LiveRoomDto>> UpdateSettings(
        Guid id,
        [FromBody] UpdateLiveRoomSettingsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.UpdateSettingsAsync(id, request, cancellationToken));

    /// <summary>更新直播间的管理元数据（备注、别名、置顶、重点标记、巡检间隔覆盖）。</summary>
    [HttpPut("{id:guid}/metadata")]
    public async Task<ActionResult<LiveRoomDto>> UpdateMetadata(
        Guid id,
        [FromBody] UpdateLiveRoomMetadataRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.UpdateMetadataAsync(id, request, cancellationToken));

    /// <summary>删除指定直播间（后台异步执行，返回 202 OperationJobDto）。</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<OperationJobDto>> Delete(
        Guid id,
        [FromQuery] bool deleteFiles = false,
        CancellationToken cancellationToken = default) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.LiveRoomDelete,
            new BatchDeleteLiveRoomsRequest
            {
                LiveRoomIds = [id],
                DeleteFiles = deleteFiles
            },
            concurrencyKey: $"{OperationJobKinds.LiveRoomDelete}:{id}",
            requestedByUserId: CurrentUserId(),
            cancellationToken));

    private Guid? CurrentUserId() =>
        HttpContext.Items["CurrentUser"] is LiveRecorder.Application.Models.Auth.AuthenticatedUser user
            ? user.UserId
            : null;
}
