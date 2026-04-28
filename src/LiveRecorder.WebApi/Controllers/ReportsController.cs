using System.Globalization;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/reports")]
public sealed class ReportsController : ControllerBase
{
    private readonly SessionAnalyticsService _sessionAnalyticsService;
    private readonly IEmailNotificationService _emailNotificationService;
    private readonly IWebhookNotificationService _webhookNotificationService;

    public ReportsController(
        SessionAnalyticsService sessionAnalyticsService,
        IEmailNotificationService emailNotificationService,
        IWebhookNotificationService webhookNotificationService)
    {
        _sessionAnalyticsService = sessionAnalyticsService;
        _emailNotificationService = emailNotificationService;
        _webhookNotificationService = webhookNotificationService;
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

    [HttpPost("daily/push")]
    public async Task<ActionResult<DailyReviewPushResultDto>> PushDaily(
        [FromQuery] string? date,
        [FromQuery] int utcOffsetMinutes = 0,
        CancellationToken cancellationToken = default)
    {
        var reviewDate = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        if (!string.IsNullOrWhiteSpace(date) &&
            DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            reviewDate = parsedDate;
        }

        var report = await _sessionAnalyticsService.GetDailyReviewAsync(reviewDate, utcOffsetMinutes, cancellationToken);
        var s = report.Summary;
        var summary = $"回顾日报 {reviewDate:yyyy-MM-dd}\n直播间: {s.ActiveLiveRoomCount}, 会话: {s.SessionCount}, 分片: {s.SegmentCount}, 录制时长: {s.TotalDurationSeconds / 3600.0:F1}h, 弹幕: {s.TotalDanmakuCount}";

        var result = new DailyReviewPushResultDto();
        try
        {
            await _webhookNotificationService.SendExceptionAsync(
                "DailyReview",
                summary,
                System.Text.Json.JsonSerializer.Serialize(report),
                cancellationToken: cancellationToken);
            result.WebhookSent = true;
        }
        catch { }

        result.Message = result.WebhookSent ? "日报已通过 Webhook 推送。" : "日报推送失败，请检查 Webhook 配置。";
        return Ok(result);
    }
}

public sealed class DailyReviewPushResultDto
{
    public bool WebhookSent { get; set; }
    public string Message { get; set; } = string.Empty;
}
