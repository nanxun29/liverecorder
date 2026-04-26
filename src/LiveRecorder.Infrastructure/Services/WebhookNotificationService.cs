using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class WebhookNotificationService : IWebhookNotificationService
{
    private const string AppName = "LiveRecorder";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly ISystemLogService _systemLogService;
    private readonly ILogger<WebhookNotificationService> _logger;

    public WebhookNotificationService(
        IHttpClientFactory httpClientFactory,
        ISystemSettingsService systemSettingsService,
        ISystemLogService systemLogService,
        ILogger<WebhookNotificationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _systemSettingsService = systemSettingsService;
        _systemLogService = systemLogService;
        _logger = logger;
    }

    public async Task SendLiveStartedAsync(LiveRoom liveRoom, CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableWebhookNotification || !settings.NotifyWebhookOnLiveStarted)
        {
            return;
        }

        var payload = BuildPayload(
            "live_started",
            $"Live started: {liveRoom.AnchorName ?? liveRoom.RoomId}",
            liveRoom.SourceUrl,
            liveRoom,
            recordTask: null);

        await SendConfiguredWebhookAsync(
            settings,
            payload,
            "Webhook notification sent for live_started.",
            "Webhook notification failed for live_started.",
            liveRoom.Id,
            recordSessionId: null,
            recordTaskId: null,
            cancellationToken);
    }

    public async Task SendExceptionAsync(
        string source,
        string summary,
        string? detail = null,
        LiveRoom? liveRoom = null,
        RecordTask? recordTask = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableWebhookNotification || !settings.NotifyWebhookOnException)
        {
            return;
        }

        var payload = BuildPayload(
            "exception",
            summary,
            detail,
            liveRoom,
            recordTask,
            source);

        await SendConfiguredWebhookAsync(
            settings,
            payload,
            "Webhook notification sent for exception.",
            "Webhook notification failed for exception.",
            liveRoom?.Id,
            recordSessionId: recordTask?.RecordSessionId,
            recordTaskId: recordTask?.Id,
            cancellationToken);
    }

    public async Task<WebhookTestResultDto> SendTestAsync(
        SendTestWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = new SystemSettingsDto
        {
            EnableWebhookNotification = true,
            WebhookUrl = request.WebhookUrl.Trim(),
            WebhookHeaders = request.WebhookHeaders,
            WebhookTimeoutSeconds = request.WebhookTimeoutSeconds,
            NotifyWebhookOnLiveStarted = true,
            NotifyWebhookOnException = true
        };

        var payload = BuildPayload(
            "live_started",
            "Webhook test from LiveRecorder.",
            "This is a sample webhook payload generated from the settings test action.",
            new LiveRoom(
                Domain.Enums.LivePlatformType.Douyin,
                "https://live.douyin.com/676493068539",
                "676493068539",
                "https://live.douyin.com/676493068539",
                DateTimeOffset.UtcNow),
            recordTask: null);

        try
        {
            var result = await SendInternalAsync(settings, payload, cancellationToken);
            await _systemLogService.WriteAsync(
                result.Success ? Domain.Enums.SystemLogLevel.Info : Domain.Enums.SystemLogLevel.Warning,
                "Webhook",
                result.Success
                    ? "Webhook test completed successfully."
                    : "Webhook test failed.",
                result.Detail,
                cancellationToken: cancellationToken);

            return new WebhookTestResultDto
            {
                Success = result.Success,
                Message = result.Success
                    ? "Webhook test completed successfully."
                    : "Webhook test failed.",
                Detail = result.Detail
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Webhook test failed");
            await _systemLogService.WriteAsync(
                Domain.Enums.SystemLogLevel.Warning,
                "Webhook",
                "Webhook test failed.",
                ex.ToString(),
                cancellationToken: cancellationToken);

            return new WebhookTestResultDto
            {
                Success = false,
                Message = "Webhook test failed.",
                Detail = ex.Message
            };
        }
    }

    private async Task SendConfiguredWebhookAsync(
        SystemSettingsDto settings,
        object payload,
        string successMessage,
        string failureMessage,
        Guid? liveRoomId,
        Guid? recordSessionId,
        Guid? recordTaskId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await SendInternalAsync(settings, payload, cancellationToken);
            if (!result.Success)
            {
                await _systemLogService.WriteAsync(
                    Domain.Enums.SystemLogLevel.Warning,
                    "Webhook",
                    failureMessage,
                    result.Detail,
                    liveRoomId,
                    recordSessionId,
                    recordTaskId,
                    cancellationToken);
                return;
            }

            await _systemLogService.WriteAsync(
                Domain.Enums.SystemLogLevel.Info,
                "Webhook",
                successMessage,
                result.Detail,
                liveRoomId,
                recordSessionId,
                recordTaskId,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{FailureMessage}", failureMessage);
            await _systemLogService.WriteAsync(
                Domain.Enums.SystemLogLevel.Warning,
                "Webhook",
                failureMessage,
                ex.ToString(),
                liveRoomId,
                recordSessionId,
                recordTaskId,
                cancellationToken);
        }
    }

    private async Task<WebhookSendResult> SendInternalAsync(
        SystemSettingsDto settings,
        object payload,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.WebhookUrl))
        {
            throw new InvalidOperationException("Webhook URL is required.");
        }

        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.WebhookTimeoutSeconds, 1, 300));

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.WebhookUrl.Trim())
        {
            Content = JsonContent.Create(payload)
        };

        foreach (var header in ParseHeaders(settings.WebhookHeaders))
        {
            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value))
            {
                request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        using var response = await client.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        var detail = BuildResponseDetail(settings.WebhookUrl, response, responseBody);
        return new WebhookSendResult(response.IsSuccessStatusCode, detail);
    }

    private static object BuildPayload(
        string eventType,
        string summary,
        string? detail,
        LiveRoom? liveRoom,
        RecordTask? recordTask,
        string? source = null)
    {
        return new
        {
            appName = AppName,
            eventType,
            sentAtUtc = DateTimeOffset.UtcNow,
            summary,
            detail,
            source,
            liveRoom = liveRoom is null
                ? null
                : new
                {
                    id = liveRoom.Id,
                    platform = liveRoom.Platform.ToString(),
                    roomId = liveRoom.RoomId,
                    title = liveRoom.Title,
                    anchorName = liveRoom.AnchorName,
                    sourceUrl = liveRoom.SourceUrl
                },
            recordTask = recordTask is null
                ? null
                : new
                {
                    id = recordTask.Id,
                    recordSessionId = recordTask.RecordSessionId,
                    status = recordTask.Status.ToString(),
                    segmentIndex = recordTask.SegmentIndex,
                    outputFilePath = recordTask.OutputFilePath
                }
        };
    }

    private static IReadOnlyList<KeyValuePair<string, string>> ParseHeaders(string rawHeaders)
    {
        if (string.IsNullOrWhiteSpace(rawHeaders))
        {
            return [];
        }

        var results = new List<KeyValuePair<string, string>>();
        var lines = rawHeaders
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var line in lines)
        {
            var separatorIndex = line.IndexOf(':');
            if (separatorIndex <= 0)
            {
                throw new InvalidOperationException($"Invalid webhook header format: {line}");
            }

            var name = line[..separatorIndex].Trim();
            var value = line[(separatorIndex + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException($"Invalid webhook header format: {line}");
            }

            results.Add(new KeyValuePair<string, string>(name, value));
        }

        return results;
    }

    private static string BuildResponseDetail(string webhookUrl, HttpResponseMessage response, string responseBody)
    {
        var builder = new StringBuilder();
        builder.Append("url=").Append(webhookUrl.Trim());
        builder.Append("; status=").Append((int)response.StatusCode);
        builder.Append(' ').Append(response.ReasonPhrase);

        var normalizedBody = responseBody.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedBody))
        {
            var truncatedBody = normalizedBody.Length <= 1000 ? normalizedBody : normalizedBody[..1000];
            builder.Append("; body=").Append(truncatedBody);
        }

        return builder.ToString();
    }

    private sealed record WebhookSendResult(bool Success, string Detail);
}
