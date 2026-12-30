using System.Globalization;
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

    /// <summary>获取指定录制会话的带宽与码率时间线。</summary>
    [HttpGet("session/{id:guid}")]
    public async Task<ActionResult<BandwidthTimelineDto>> GetSessionTimeline(Guid id, CancellationToken cancellationToken)
    {
        var result = await _bandwidthService.GetSessionTimelineAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>获取指定日期的带宽统计汇总（未传 date 时默认按 utcOffsetMinutes 对应当天）。</summary>
    /// <param name="date">日期，格式 YYYY-MM-DD（可选，默认当天）。</param>
    /// <param name="utcOffsetMinutes">时区偏移分钟数，范围 -840 到 840，默认 480（北京时间）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [HttpGet("daily")]
    public async Task<ActionResult<BandwidthSummaryDto>> GetDaily(
        [FromQuery] string? date = null,
        [FromQuery] int utcOffsetMinutes = 480,
        CancellationToken cancellationToken = default)
    {
        var normalizedOffsetMinutes = Math.Clamp(utcOffsetMinutes, -840, 840);
        DateOnly targetDate;
        if (string.IsNullOrWhiteSpace(date))
        {
            targetDate = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(normalizedOffsetMinutes)).DateTime);
        }
        else if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out targetDate))
        {
            return BadRequest("The date query parameter must use YYYY-MM-DD format.");
        }

        var result = await _bandwidthService.GetDailySummaryAsync(targetDate, normalizedOffsetMinutes, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
