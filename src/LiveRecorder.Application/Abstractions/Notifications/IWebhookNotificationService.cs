using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Abstractions.Notifications;

public interface IWebhookNotificationService
{
    Task SendLiveStartedAsync(LiveRoom liveRoom, CancellationToken cancellationToken = default);

    Task SendExceptionAsync(
        string source,
        string summary,
        string? detail = null,
        LiveRoom? liveRoom = null,
        RecordTask? recordTask = null,
        CancellationToken cancellationToken = default);

    Task<WebhookTestResultDto> SendTestAsync(
        SendTestWebhookRequest request,
        CancellationToken cancellationToken = default);
}
