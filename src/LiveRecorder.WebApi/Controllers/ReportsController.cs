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
