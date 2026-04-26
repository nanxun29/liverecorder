using System.Globalization;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/reports")]
public sealed class ReportsController : ControllerBase
{
    private readonly SessionAnalyticsService _sessionAnalyticsService;

    public ReportsController(SessionAnalyticsService sessionAnalyticsService)
    {
        _sessionAnalyticsService = sessionAnalyticsService;
    }

    [HttpGet("daily")]
    public async Task<ActionResult<DailyReviewReportDto>> GetDaily(
        [FromQuery] string? date,
        [FromQuery] int utcOffsetMinutes = 0,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(date) ||
            !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localDate))
        {
            return BadRequest("The date query parameter must use YYYY-MM-DD format.");
        }

        return Ok(await _sessionAnalyticsService.GetDailyReviewAsync(localDate, utcOffsetMinutes, cancellationToken));
    }
}
