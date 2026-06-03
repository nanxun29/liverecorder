using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/bandwidth")]
public sealed class BandwidthController : ControllerBase
{
    private readonly BandwidthStatisticsService _bandwidthService;

    public BandwidthController(BandwidthStatisticsService bandwidthService)
    {
        _bandwidthService = bandwidthService;
    }

    [HttpGet("session/{id:guid}")]
    public async Task<ActionResult<BandwidthTimelineDto>> GetSessionTimeline(Guid id, CancellationToken cancellationToken)
    {
        var result = await _bandwidthService.GetSessionTimelineAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("daily")]
    public async Task<ActionResult<BandwidthSummaryDto>> GetDaily(
        [FromQuery] string? date = null,
        [FromQuery] int utcOffsetMinutes = 480,
        CancellationToken cancellationToken = default)
    {
        var targetDate = date is not null && DateOnly.TryParse(date, out var parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(utcOffsetMinutes)).DateTime);

        var result = await _bandwidthService.GetDailySummaryAsync(targetDate, utcOffsetMinutes, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
