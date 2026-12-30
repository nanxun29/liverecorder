using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Abstractions.Scripting;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using Microsoft.AspNetCore.Mvc;
using System.Text;
using System.Text.Json;
using LiveRecorder.Domain.Enums;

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
    private readonly IOpenListClient _openListClient;
    private readonly OperationJobCoordinator _operationJobCoordinator;

    public SettingsController(
        ISystemSettingsService systemSettingsService,
        IEmailNotificationService emailNotificationService,
        IEventScriptService eventScriptService,
        IWebhookNotificationService webhookNotificationService,
        RetentionCleanupService retentionCleanupService,
        IOpenListClient openListClient,
        OperationJobCoordinator operationJobCoordinator)
    {
        _systemSettingsService = systemSettingsService;
        _emailNotificationService = emailNotificationService;
        _eventScriptService = eventScriptService;
        _webhookNotificationService = webhookNotificationService;
        _retentionCleanupService = retentionCleanupService;
        _openListClient = openListClient;
        _operationJobCoordinator = operationJobCoordinator;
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
        [FromBody] JsonElement request,
        CancellationToken cancellationToken)
    {
        var payload = request.GetRawText();
        var updateRequest = JsonSerializer.Deserialize<UpdateSystemSettingsRequest>(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Unable to deserialize imported settings.");
        ApplyLegacyPlatformSettings(request, updateRequest);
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
    public async Task<ActionResult<OperationJobDto>> TestEventScript(
        [FromBody] TestEventScriptRequest request,
        CancellationToken cancellationToken) =>
        Accepted(await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.SettingsTestEventScript,
            request,
            concurrencyKey: OperationJobKinds.SettingsTestEventScript,
            requestedByUserId: HttpContext.Items["CurrentUser"] is AuthenticatedUser user ? user.UserId : null,
            cancellationToken));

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

    [HttpPost("openlist/test")]
    public async Task<ActionResult<OpenListConnectionTestDto>> TestOpenList(
        [FromBody] OpenListConnectionRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _openListClient.TestConnectionAsync(request, cancellationToken));

    [HttpPost("openlist/directories")]
    public async Task<ActionResult<OpenListDirectoryListDto>> ListOpenListDirectories(
        [FromBody] OpenListDirectoryRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _openListClient.ListDirectoriesAsync(request, cancellationToken));

    private static void ApplyLegacyPlatformSettings(JsonElement root, UpdateSystemSettingsRequest request)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        MergeLegacyProxy(root, request, "douyinProxy", LivePlatformType.Douyin);
        MergeLegacyProxy(root, request, "bilibiliProxy", LivePlatformType.Bilibili);
        MergeLegacyProxy(root, request, "huyaProxy", LivePlatformType.Huya);
        MergeLegacyString(root, request, "douyinUserAgent", LivePlatformType.Douyin, static (settings, value) => settings.UserAgent = value);
        MergeLegacyString(root, request, "douyinReferer", LivePlatformType.Douyin, static (settings, value) => settings.Referer = value);
        MergeLegacyString(root, request, "douyinCookie", LivePlatformType.Douyin, static (settings, value) => settings.Cookie = value);
    }

    private static void MergeLegacyProxy(
        JsonElement root,
        UpdateSystemSettingsRequest request,
        string propertyName,
        LivePlatformType platformType)
    {
        if (!root.TryGetProperty(propertyName, out var proxyElement) || proxyElement.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var target = request.GetPlatformRequestSettings(platformType);
        if (proxyElement.TryGetProperty("enabled", out var enabledElement) &&
            enabledElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            target.Proxy.Enabled = enabledElement.GetBoolean();
        }

        if (proxyElement.TryGetProperty("proxyUrl", out var urlElement) &&
            urlElement.ValueKind == JsonValueKind.String)
        {
            target.Proxy.ProxyUrl = urlElement.GetString()?.Trim() ?? string.Empty;
        }
    }

    private static void MergeLegacyString(
        JsonElement root,
        UpdateSystemSettingsRequest request,
        string propertyName,
        LivePlatformType platformType,
        Action<PlatformRequestSettingsDto, string> applyValue)
    {
        if (!root.TryGetProperty(propertyName, out var valueElement) || valueElement.ValueKind != JsonValueKind.String)
        {
            return;
        }

        applyValue(request.GetPlatformRequestSettings(platformType), valueElement.GetString()?.Trim() ?? string.Empty);
    }
}
