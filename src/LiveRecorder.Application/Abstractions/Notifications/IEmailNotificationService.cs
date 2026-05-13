using LiveRecorder.Domain.Entities;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Models.Reports;

namespace LiveRecorder.Application.Abstractions.Notifications;

public interface IEmailNotificationService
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

    Task SendTestAsync(SendTestEmailRequest request, CancellationToken cancellationToken = default);

    Task SendDailyReviewAsync(DailyReviewReportDto report, CancellationToken cancellationToken = default);
}
