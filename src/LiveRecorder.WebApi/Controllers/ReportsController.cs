using System.Globalization;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/reports")]
public sealed class ReportsController : ControllerBase
{
    private readonly SessionAnalyticsService _sessionAnalyticsService;
    private readonly OperationJobCoordinator _operationJobCoordinator;

    public ReportsController(
        SessionAnalyticsService sessionAnalyticsService,
        OperationJobCoordinator operationJobCoordinator)
    {
        _sessionAnalyticsService = sessionAnalyticsService;
        _operationJobCoordinator = operationJobCoordinator;
    }

    /// <summary>获取指定日期的每日录制回顾报告（未传 date 时默认按 utcOffsetMinutes 对应当天）。</summary>
    /// <param name="date">日期，格式 YYYY-MM-DD（可选，默认当天）。</param>
    /// <param name="utcOffsetMinutes">时区偏移分钟数，范围 -840 到 840，默认 480（北京时间）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [HttpGet("daily")]
    public async Task<ActionResult<DailyReviewReportDto>> GetDaily(
        [FromQuery] string? date = null,
        [FromQuery] int utcOffsetMinutes = 480,
        CancellationToken cancellationToken = default)
    {
        var normalizedOffsetMinutes = Math.Clamp(utcOffsetMinutes, -840, 840);
        DateOnly localDate;
        if (string.IsNullOrWhiteSpace(date))
        {
            localDate = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(normalizedOffsetMinutes)).DateTime);
        }
        else if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out localDate))
        {
            return BadRequest("The date query parameter must use YYYY-MM-DD format.");
        }

        return Ok(await _sessionAnalyticsService.GetDailyReviewAsync(localDate, normalizedOffsetMinutes, cancellationToken));
    }

    /// <summary>
    /// Pushes the daily review to the configured channels as a cancellable background operation.
    /// The webhook/SMTP sends used to run inside the request (up to minutes of waiting).
    /// </summary>
    [HttpPost("daily/push")]
    public async Task<ActionResult<OperationJobDto>> PushDaily(
        [FromBody] PushDailyReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var channels = DailyReviewPushService.ResolveChannels(request.Channels);
        if (channels.Count == 0)
        {
            return BadRequest("At least one push channel is required.");
        }

        var job = await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.DailyReportPush,
            request,
            concurrencyKey: OperationJobKinds.DailyReportPush,
            requestedByUserId: HttpContext.Items["CurrentUser"] is AuthenticatedUser user ? user.UserId : null,
            cancellationToken);
        return Accepted(job);
    }
}
