using LiveRecorder.Domain.Entities;
using LiveRecorder.Application.Models.Settings;

namespace LiveRecorder.Application.Abstractions.Notifications;

public interface IEmailNotificationService
{
    Task SendLiveStartedAsync(LiveRoom liveRoom, CancellationToken cancellationToken = default);

    Task SendExceptionAsync(
        string source,
        string summary,
        string? detail = null,
        LiveRoom? liveRoom = null,
        RecordTask? recordTask = null,
        CancellationToken cancellationToken = default);

    Task SendTestAsync(SendTestEmailRequest request, CancellationToken cancellationToken = default);
}
