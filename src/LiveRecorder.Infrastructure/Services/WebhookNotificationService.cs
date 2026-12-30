using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class WebhookNotificationService : IWebhookNotificationService
{
    private const string AppName = "LiveRecorder";
    private const int MaxResponseBodyBytes = 4096;
    private static readonly Regex CombinedTemplateRegex = new(
        "\"\\{\\{\\s*(?<qname>[a-zA-Z0-9_.]+)\\s*\\}\\}\"|\\{\\{\\s*(?<iname>[a-zA-Z0-9_.]+)\\s*\\}\\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Lazy<HttpClient> FallbackHttpClient = new(static () =>
        new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            UseCookies = false
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        });

    private readonly ISystemSettingsService _systemSettingsService;
    private readonly ILogger<WebhookNotificationService> _logger;
    private readonly IHttpClientFactory? _httpClientFactory;

    public WebhookNotificationService(
        ISystemSettingsService systemSettingsService,
        ILogger<WebhookNotificationService> logger,
        IHttpClientFactory? httpClientFactory = null)
    {
        _systemSettingsService = systemSettingsService;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    public async Task SendLiveStartedAsync(
        LiveRoom liveRoom,
        CancellationToken cancellationToken = default,
        string? eventScriptOutput = null)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableWebhookNotification || !settings.NotifyWebhookOnLiveStarted)
        {
            return;
        }

        var payload = BuildDefaultPayload(
            "live_started",
            summary: $"Live started: {liveRoom.AnchorName ?? liveRoom.RoomId}",
            detail: liveRoom.Title,
            source: "LiveRoomStatus",
            liveRoom: liveRoom,
            recordTask: null,
            report: null,
            eventScriptOutput: eventScriptOutput);
        var variables = BuildTemplateVariables(payload, report: null);

        await SendInternalAsync(
            settings,
            payload,
            variables,
            cancellationToken,
            swallowErrors: true);
    }

    public async Task SendExceptionAsync(
        string source,
        string summary,
        string? detail = null,
        LiveRoom? liveRoom = null,
        RecordTask? recordTask = null,
        CancellationToken cancellationToken = default,
        string? eventScriptOutput = null)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableWebhookNotification || !settings.NotifyWebhookOnException)
        {
            return;
        }

        var payload = BuildDefaultPayload(
            "exception",
            summary,
            detail,
            source,
            liveRoom,
            recordTask,
            report: null,
            eventScriptOutput: eventScriptOutput);
        var variables = BuildTemplateVariables(payload, report: null);

        await SendInternalAsync(
            settings,
            payload,
            variables,
            cancellationToken,
            swallowErrors: true);
    }

    public async Task SendDailyReviewAsync(
        DailyReviewReportDto report,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);

        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableWebhookNotification)
        {
            throw new InvalidOperationException("Webhook 通知未启用，无法推送日报。");
        }

        var payload = BuildDefaultPayload(
            "daily_review",
            $"Daily review {report.Date}",
            $"rooms={report.Summary.ActiveLiveRoomCount}; sessions={report.Summary.SessionCount}; segments={report.Summary.SegmentCount}; danmaku={report.Summary.TotalDanmakuCount}",
            "DailyReview",
            liveRoom: null,
            recordTask: null,
            report: report,
            eventScriptOutput: null);
        var variables = BuildTemplateVariables(payload, report);

        await SendInternalAsync(
            settings,
            payload,
            variables,
            cancellationToken,
            swallowErrors: false);
    }

    public async Task<WebhookTestResultDto> SendTestAsync(
        SendTestWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = new SystemSettingsDto
        {
            EnableWebhookNotification = true,
            NotifyWebhookOnLiveStarted = true,
            NotifyWebhookOnException = true,
            WebhookUrl = request.WebhookUrl.Trim(),
            WebhookHeaders = request.WebhookHeaders,
            WebhookBodyTemplate = request.WebhookBodyTemplate,
            WebhookTimeoutSeconds = Math.Clamp(request.WebhookTimeoutSeconds > 0 ? request.WebhookTimeoutSeconds : 15, 1, 20)
        };

        var sampleLiveRoom = new LiveRoom(
            Domain.Enums.LivePlatformType.Douyin,
            "https://live.douyin.com/123456789",
            "123456789",
            "https://live.douyin.com/123456789",
            DateTimeOffset.UtcNow);
        sampleLiveRoom.UpdateMetadata(
            title: "Sample Live Title",
            anchorName: "Sample Anchor",
            anchorId: "anchor-123",
            avatarUrl: "https://example.com/sample-avatar.jpg",
            coverUrl: "https://example.com/sample-cover.jpg",
            updatedAt: DateTimeOffset.UtcNow);

        var payload = BuildDefaultPayload(
            "test",
            "Webhook test event",
            "This is a test payload generated from the current settings form values.",
            "SettingsTest",
            sampleLiveRoom,
            recordTask: null,
            report: null,
            eventScriptOutput: "line one from script\nline two from script");
        var variables = BuildTemplateVariables(payload, report: null);

        try
        {
            var detail = await SendInternalAsync(
                settings,
                payload,
                variables,
                cancellationToken,
                swallowErrors: false);
            return new WebhookTestResultDto
            {
                Success = true,
                Message = "Webhook test sent successfully.",
                Detail = detail
            };
        }
        catch (Exception ex)
        {
            return new WebhookTestResultDto
            {
                Success = false,
                Message = $"Webhook test failed: {ex.Message}",
                Detail = ex.InnerException?.Message
            };
        }
    }

    private async Task<string> SendInternalAsync(
        SystemSettingsDto settings,
        Dictionary<string, object?> payload,
        IReadOnlyDictionary<string, object?> variables,
        CancellationToken cancellationToken,
        bool swallowErrors)
    {
        if (string.IsNullOrWhiteSpace(settings.WebhookUrl))
        {
            if (swallowErrors)
            {
                return "Webhook URL is empty.";
            }

            throw new InvalidOperationException("Webhook URL is empty.");
        }

        try
        {
            var body = BuildRequestBody(settings.WebhookBodyTemplate, payload, variables);
            var httpClient = _httpClientFactory?.CreateClient("webhook") ?? FallbackHttpClient.Value;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.WebhookTimeoutSeconds, 1, 120)));

            using var request = new HttpRequestMessage(HttpMethod.Post, settings.WebhookUrl.Trim())
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };

            ApplyHeaders(request.Headers, settings.WebhookHeaders);

            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token);
            var responseBody = await ReadBoundedResponseBodyAsync(response.Content, MaxResponseBodyBytes, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Webhook returned {(int)response.StatusCode} {response.ReasonPhrase}. {Truncate(responseBody, 600)}");
            }

            return $"status={(int)response.StatusCode}; body={Truncate(responseBody, 600)}";
        }
        catch (Exception ex)
        {
            if (swallowErrors)
            {
                _logger.LogWarning(ex, "Webhook send failed");
                return ex.Message;
            }

            throw;
        }
    }

    private static async Task<string> ReadBoundedResponseBodyAsync(
        HttpContent content,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[maxBytes];
        var totalRead = 0;
        while (totalRead < maxBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead, maxBytes - totalRead), cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return Encoding.UTF8.GetString(buffer, 0, totalRead);
    }

    private static void ApplyHeaders(HttpRequestHeaders headers, string rawHeaders)
    {
        if (string.IsNullOrWhiteSpace(rawHeaders))
        {
            return;
        }

        var lines = rawHeaders.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            var separatorIndex = line.IndexOf(':');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var name = line[..separatorIndex].Trim();
            var value = line[(separatorIndex + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            headers.TryAddWithoutValidation(name, value);
        }
    }

    internal static string BuildRequestBody(
        string? template,
        IReadOnlyDictionary<string, object?> payload,
        IReadOnlyDictionary<string, object?> variables)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return JsonSerializer.Serialize(payload);
        }

        var rendered = CombinedTemplateRegex.Replace(
            template,
            match =>
            {
                if (match.Groups["qname"].Success)
                {
                    var name = match.Groups["qname"].Value;
                    variables.TryGetValue(name, out var value);
                    return JsonSerializer.Serialize(value);
                }

                var inlineName = match.Groups["iname"].Value;
                variables.TryGetValue(inlineName, out var inlineValue);
                return EscapeTemplateStringValue(inlineValue);
            });

        try
        {
            using var jsonDocument = JsonDocument.Parse(rendered);
            return jsonDocument.RootElement.GetRawText();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Webhook body template must produce valid JSON. {ex.Message}", ex);
        }
    }

    private static string EscapeTemplateStringValue(object? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        if (value is string text)
        {
            return JsonEncodedText.Encode(text).ToString();
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return JsonEncodedText.Encode(dateTimeOffset.ToString("O")).ToString();
        }

        return JsonEncodedText.Encode(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).ToString();
    }

    internal static Dictionary<string, object?> BuildDefaultPayload(
        string eventType,
        string summary,
        string? detail,
        string source,
        LiveRoom? liveRoom,
        RecordTask? recordTask,
        DailyReviewReportDto? report,
        string? eventScriptOutput,
        DateTimeOffset? utcNow = null)
    {
        var timestampUtc = utcNow ?? DateTimeOffset.UtcNow;
        var sentAt = NotificationTemplateTime.ToObjectDictionary(timestampUtc);
        var payload = new Dictionary<string, object?>
        {
            ["appName"] = AppName,
            ["eventType"] = eventType,
            ["sentAtUtc"] = timestampUtc.ToString("O"),
            ["sentAt"] = sentAt,
            ["summary"] = summary,
            ["detail"] = detail,
            ["source"] = source,
            ["eventScriptOutput"] = NormalizeNotificationText(eventScriptOutput),
            ["liveRoom"] = liveRoom is null ? null : new Dictionary<string, object?>
            {
                ["id"] = liveRoom.Id,
                ["platform"] = liveRoom.Platform.ToString(),
                ["roomId"] = liveRoom.RoomId,
                ["title"] = liveRoom.Title,
                ["anchorName"] = liveRoom.AnchorName,
                ["avatarUrl"] = liveRoom.AvatarUrl,
                ["coverUrl"] = liveRoom.CoverUrl,
                ["sourceUrl"] = liveRoom.SourceUrl
            },
            ["recordTask"] = recordTask is null ? null : new Dictionary<string, object?>
            {
                ["id"] = recordTask.Id,
                ["recordSessionId"] = recordTask.RecordSessionId,
                ["status"] = recordTask.Status.ToString(),
                ["segmentIndex"] = recordTask.SegmentIndex,
                ["outputFilePath"] = recordTask.OutputFilePath
            }
        };

        if (report is not null)
        {
            payload["report"] = new Dictionary<string, object?>
            {
                ["date"] = report.Date,
                ["summary"] = new Dictionary<string, object?>
                {
                    ["activeLiveRoomCount"] = report.Summary.ActiveLiveRoomCount,
                    ["sessionCount"] = report.Summary.SessionCount,
                    ["segmentCount"] = report.Summary.SegmentCount,
                    ["totalDurationSeconds"] = report.Summary.TotalDurationSeconds,
                    ["warningCount"] = report.Summary.WarningCount,
                    ["errorCount"] = report.Summary.ErrorCount,
                    ["totalDanmakuCount"] = report.Summary.TotalDanmakuCount
                }
            };
        }

        return payload;
    }

    internal static IReadOnlyDictionary<string, object?> BuildTemplateVariables(
        IReadOnlyDictionary<string, object?> payload,
        DailyReviewReportDto? report)
    {
        var variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["appName"] = payload["appName"],
            ["eventType"] = payload["eventType"],
            ["sentAtUtc"] = payload["sentAtUtc"],
            ["summary"] = payload["summary"],
            ["detail"] = payload["detail"],
            ["source"] = payload["source"]
        };

        if (payload.TryGetValue("sentAt", out var sentAtPayload) &&
            sentAtPayload is IReadOnlyDictionary<string, object?> sentAt)
        {
            foreach (var pair in sentAt)
            {
                variables[$"sentAt.{pair.Key}"] = pair.Value;
                if (!string.Equals(pair.Key, "iso", StringComparison.OrdinalIgnoreCase))
                {
                    variables[pair.Key] = pair.Value;
                }
            }
        }

        if (payload.TryGetValue("eventScriptOutput", out var eventScriptOutput))
        {
            variables["eventScriptOutput"] = eventScriptOutput;
        }

        if (payload.TryGetValue("liveRoom", out var liveRoomPayload) &&
            liveRoomPayload is IReadOnlyDictionary<string, object?> liveRoom)
        {
            foreach (var pair in liveRoom)
            {
                variables[$"liveRoom.{pair.Key}"] = pair.Value;
            }
        }

        if (payload.TryGetValue("recordTask", out var recordTaskPayload) &&
            recordTaskPayload is IReadOnlyDictionary<string, object?> recordTask)
        {
            foreach (var pair in recordTask)
            {
                variables[$"recordTask.{pair.Key}"] = pair.Value;
            }
        }

        if (report is not null)
        {
            variables["report.date"] = report.Date;
            variables["report.summary.activeLiveRoomCount"] = report.Summary.ActiveLiveRoomCount;
            variables["report.summary.sessionCount"] = report.Summary.SessionCount;
            variables["report.summary.segmentCount"] = report.Summary.SegmentCount;
            variables["report.summary.totalDurationSeconds"] = report.Summary.TotalDurationSeconds;
            variables["report.summary.warningCount"] = report.Summary.WarningCount;
            variables["report.summary.errorCount"] = report.Summary.ErrorCount;
            variables["report.summary.totalDanmakuCount"] = report.Summary.TotalDanmakuCount;
        }

        return variables;
    }

    private static string NormalizeNotificationText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        const int maxLength = 8000;
        const string suffix = "... [truncated]";
        var trimmed = value.Trim();
        if (trimmed.Length <= maxLength)
        {
            return trimmed;
        }

        return string.Concat(trimmed[..(maxLength - suffix.Length)], suffix);
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : $"{trimmed[..maxLength]}...";
    }
}
