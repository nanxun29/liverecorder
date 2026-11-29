using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Models.Reports;

namespace LiveRecorder.Application.Services;

/// <summary>
/// Builds the daily review report and pushes it to the configured channels. Extracted from the
/// controller so the same logic can run as a cancellable background operation.
/// </summary>
public sealed class DailyReviewPushService
{
    private readonly SessionAnalyticsService _sessionAnalyticsService;
    private readonly IEmailNotificationService _emailNotificationService;
    private readonly IWebhookNotificationService _webhookNotificationService;

    public DailyReviewPushService(
        SessionAnalyticsService sessionAnalyticsService,
        IEmailNotificationService emailNotificationService,
        IWebhookNotificationService webhookNotificationService)
    {
        _sessionAnalyticsService = sessionAnalyticsService;
        _emailNotificationService = emailNotificationService;
        _webhookNotificationService = webhookNotificationService;
    }

    public static DateOnly ResolveReviewDate(string? date) =>
        !string.IsNullOrWhiteSpace(date) &&
        DateOnly.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsedDate)
            ? parsedDate
            : DateOnly.FromDateTime(DateTime.Today.AddDays(-1));

    public static IReadOnlyList<string> ResolveChannels(IReadOnlyList<string>? channels) =>
        (channels ?? [])
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => item.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public async Task<DailyReviewPushResultDto> PushAsync(
        PushDailyReviewRequest request,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var reviewDate = ResolveReviewDate(request.Date);
        var channels = ResolveChannels(request.Channels);
        if (channels.Count == 0)
        {
            throw new InvalidOperationException("至少需要选择一个推送渠道。");
        }

        var report = await _sessionAnalyticsService.GetDailyReviewAsync(reviewDate, request.UtcOffsetMinutes, cancellationToken);
        var results = new List<DailyReviewPushChannelResultDto>(channels.Count);

        var processed = 0;
        foreach (var channel in channels)
        {
            cancellationToken.ThrowIfCancellationRequested();

            results.Add(channel switch
            {
                "webhook" => await PushViaWebhookAsync(report, cancellationToken),
                "email" => await PushViaEmailAsync(report, cancellationToken),
                _ => new DailyReviewPushChannelResultDto
                {
                    Channel = channel,
                    Success = false,
                    Message = "Unsupported push channel."
                }
            });

            processed++;
            progress?.Report(processed);
        }

        return new DailyReviewPushResultDto
        {
            Date = report.Date,
            Results = results
        };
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
