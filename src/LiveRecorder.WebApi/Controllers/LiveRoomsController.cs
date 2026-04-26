using System.Text;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/live-rooms")]
public sealed class LiveRoomsController : ControllerBase
{
    private readonly LiveRoomService _liveRoomService;

    public LiveRoomsController(LiveRoomService liveRoomService)
    {
        _liveRoomService = liveRoomService;
    }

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

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<LiveRoomDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await _liveRoomService.GetAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost]
    public async Task<ActionResult<LiveRoomDto>> Create([FromBody] CreateLiveRoomRequest request, CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.CreateAsync(request, cancellationToken));

    [HttpPost("import")]
    public async Task<ActionResult<ImportLiveRoomsResultDto>> Import(
        [FromBody] ImportLiveRoomsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.ImportAsync(request, cancellationToken));

    [HttpPost("{id:guid}/refresh")]
    public async Task<ActionResult<LiveRoomDto>> Refresh(Guid id, CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.RefreshStatusAsync(id, cancellationToken));

    [HttpPut("{id:guid}/enabled")]
    public async Task<ActionResult<LiveRoomDto>> SetEnabled(
        Guid id,
        [FromBody] SetLiveRoomEnabledRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.SetEnabledAsync(id, request.IsEnabled, cancellationToken));

    [HttpPost("batch/enabled")]
    public async Task<ActionResult<BatchLiveRoomsResultDto>> SetEnabledBatch(
        [FromBody] BatchSetLiveRoomsEnabledRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.SetEnabledBatchAsync(request, cancellationToken));

    [HttpPost("batch/delete")]
    public async Task<ActionResult<BatchLiveRoomsResultDto>> DeleteBatch(
        [FromBody] BatchDeleteLiveRoomsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.DeleteBatchAsync(request, cancellationToken));

    [HttpPut("{id:guid}/settings")]
    public async Task<ActionResult<LiveRoomDto>> UpdateSettings(
        Guid id,
        [FromBody] UpdateLiveRoomSettingsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.UpdateSettingsAsync(id, request, cancellationToken));

    [HttpPut("{id:guid}/metadata")]
    public async Task<ActionResult<LiveRoomDto>> UpdateMetadata(
        Guid id,
        [FromBody] UpdateLiveRoomMetadataRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _liveRoomService.UpdateMetadataAsync(id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await _liveRoomService.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
