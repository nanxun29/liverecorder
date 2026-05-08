using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Application.Abstractions.Scripting;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using System.Text;
using System.Text.Json;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/settings")]
public sealed class SettingsController : ControllerBase
{
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly IEmailNotificationService _emailNotificationService;
    private readonly IEventScriptService _eventScriptService;
    private readonly IWebhookNotificationService _webhookNotificationService;
    private readonly RetentionCleanupService _retentionCleanupService;

    public SettingsController(
        ISystemSettingsService systemSettingsService,
        IEmailNotificationService emailNotificationService,
        IEventScriptService eventScriptService,
        IWebhookNotificationService webhookNotificationService,
        RetentionCleanupService retentionCleanupService)
    {
        _systemSettingsService = systemSettingsService;
        _emailNotificationService = emailNotificationService;
        _eventScriptService = eventScriptService;
        _webhookNotificationService = webhookNotificationService;
        _retentionCleanupService = retentionCleanupService;
    }

    [HttpGet]
    public async Task<ActionResult<SystemSettingsDto>> Get(CancellationToken cancellationToken) =>
        Ok(await _systemSettingsService.GetAsync(cancellationToken));

    [HttpPut]
    public async Task<ActionResult<SystemSettingsDto>> Update(
        [FromBody] UpdateSystemSettingsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _systemSettingsService.UpdateAsync(request, cancellationToken));

    [HttpGet("export")]
    public async Task<FileContentResult> Export(CancellationToken cancellationToken)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var payload = JsonSerializer.Serialize(settings, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        });
        var fileName = $"live-recorder-settings-{DateTimeOffset.Now:yyyyMMddHHmmss}.json";
        return File(
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(payload),
            "application/json; charset=utf-8",
            fileName);
    }

    [HttpPost("import")]
    public async Task<ActionResult<SystemSettingsDto>> Import(
        [FromBody] SystemSettingsDto request,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(request);
        var updateRequest = JsonSerializer.Deserialize<UpdateSystemSettingsRequest>(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Unable to deserialize imported settings.");
        return Ok(await _systemSettingsService.UpdateAsync(updateRequest, cancellationToken));
    }

    [HttpPost("test-email")]
    public async Task<IActionResult> SendTestEmail(
        [FromBody] SendTestEmailRequest request,
        CancellationToken cancellationToken)
    {
        await _emailNotificationService.SendTestAsync(request, cancellationToken);
        return NoContent();
    }

    [HttpPost("test-event-script")]
    public async Task<ActionResult<EventScriptTestResultDto>> TestEventScript(
        [FromBody] TestEventScriptRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _eventScriptService.TestAsync(request, cancellationToken));

    [HttpPost("test-webhook")]
    public async Task<ActionResult<WebhookTestResultDto>> TestWebhook(
        [FromBody] SendTestWebhookRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _webhookNotificationService.SendTestAsync(request, cancellationToken));

    [HttpPost("retention/run-now")]
    public async Task<ActionResult<CleanupOperationDto>> RunRetentionCleanupNow(CancellationToken cancellationToken)
    {
        var operation = await _retentionCleanupService.TryEnqueueAsync(ignoreEnabledSetting: true, cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Retention cleanup is disabled.");
        return Ok(operation);
    }
}
