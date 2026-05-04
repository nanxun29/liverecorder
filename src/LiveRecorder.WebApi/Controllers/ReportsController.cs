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
        [FromBody] PushDailyReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var reviewDate = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        if (!string.IsNullOrWhiteSpace(request.Date) &&
            DateOnly.TryParseExact(request.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            reviewDate = parsedDate;
        }

        var channels = request.Channels
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => item.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (channels.Length == 0)
        {
            return BadRequest("At least one push channel is required.");
        }

        var report = await _sessionAnalyticsService.GetDailyReviewAsync(reviewDate, request.UtcOffsetMinutes, cancellationToken);
        var results = new List<DailyReviewPushChannelResultDto>(channels.Length);

        foreach (var channel in channels)
        {
            switch (channel)
            {
                case "webhook":
                    results.Add(await PushViaWebhookAsync(report, cancellationToken));
                    break;
                case "email":
                    results.Add(await PushViaEmailAsync(report, cancellationToken));
                    break;
                default:
                    results.Add(new DailyReviewPushChannelResultDto
                    {
                        Channel = channel,
                        Success = false,
                        Message = "Unsupported push channel."
                    });
                    break;
            }
        }

        return Ok(new DailyReviewPushResultDto
        {
            Date = report.Date,
            Results = results
        });
    }

    private async Task<DailyReviewPushChannelResultDto> PushViaWebhookAsync(
        DailyReviewReportDto report,
        CancellationToken cancellationToken)
    {
        try
        {
            await _webhookNotificationService.SendDailyReviewAsync(report, cancellationToken);
            return new DailyReviewPushChannelResultDto
            {
                Channel = "webhook",
                Success = true,
                Message = "Webhook daily review sent successfully."
            };
        }
        catch (Exception ex)
        {
            return new DailyReviewPushChannelResultDto
            {
                Channel = "webhook",
                Success = false,
                Message = $"Webhook daily review failed: {ex.Message}",
                Detail = ex.InnerException?.Message
            };
        }
    }

    private async Task<DailyReviewPushChannelResultDto> PushViaEmailAsync(
        DailyReviewReportDto report,
        CancellationToken cancellationToken)
    {
        try
        {
            await _emailNotificationService.SendDailyReviewAsync(report, cancellationToken);
            return new DailyReviewPushChannelResultDto
            {
                Channel = "email",
                Success = true,
                Message = "Email daily review sent successfully."
            };
        }
        catch (Exception ex)
        {
            return new DailyReviewPushChannelResultDto
            {
                Channel = "email",
                Success = false,
                Message = $"Email daily review failed: {ex.Message}",
                Detail = ex.InnerException?.Message
            };
        }
    }
}
