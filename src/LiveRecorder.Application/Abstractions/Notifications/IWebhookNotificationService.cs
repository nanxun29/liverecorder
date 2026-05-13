using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Abstractions.Notifications;

public interface IWebhookNotificationService
{
    Task SendLiveStartedAsync(
        LiveRoom liveRoom,
        CancellationToken cancellationToken = default,
        string? eventScriptOutput = null);

    Task SendExceptionAsync(
        string source,
        string summary,
        string? detail = null,
        LiveRoom? liveRoom = null,
        RecordTask? recordTask = null,
        CancellationToken cancellationToken = default,
        string? eventScriptOutput = null);

    Task<WebhookTestResultDto> SendTestAsync(
        SendTestWebhookRequest request,
        CancellationToken cancellationToken = default);

    Task SendDailyReviewAsync(
        DailyReviewReportDto report,
        CancellationToken cancellationToken = default);
}
