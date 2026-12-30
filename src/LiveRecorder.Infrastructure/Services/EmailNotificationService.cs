using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class EmailNotificationService : IEmailNotificationService
{
    private const string AppName = "LiveRecorder";
    private static readonly Regex TemplateTokenRegex = new("""\{\{\s*(?<name>[a-zA-Z0-9_]+)\s*\}\}""", RegexOptions.Compiled);

    private readonly ISystemSettingsService _systemSettingsService;
    private readonly ILogger<EmailNotificationService> _logger;

    public EmailNotificationService(
        ISystemSettingsService systemSettingsService,
        ILogger<EmailNotificationService> logger)
    {
        _systemSettingsService = systemSettingsService;
        _logger = logger;
    }

    public async Task SendLiveStartedAsync(
        LiveRoom liveRoom,
        CancellationToken cancellationToken = default,
        string? eventScriptOutput = null)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableEmailNotification || !settings.NotifyOnLiveStarted)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var tokens = BuildLiveStartedTokens(liveRoom, nowUtc, eventScriptOutput);

        var subject = RenderSubject(settings.EmailLiveStartedSubjectTemplate, tokens);
        var body = RenderHtml(settings.EmailLiveStartedBodyTemplateHtml, tokens);

        await SendAsync(settings, subject, body, cancellationToken);
    }

    internal static Dictionary<string, string> BuildLiveStartedTokens(
        LiveRoom liveRoom,
        DateTimeOffset utcNow,
        string? eventScriptOutput = null)
    {
        var raw = new Dictionary<string, string?>
        {
            ["platform"] = liveRoom.Platform.ToString(),
            ["roomId"] = liveRoom.RoomId,
            ["title"] = liveRoom.Title,
            ["anchor"] = liveRoom.AnchorName,
            ["avatarUrl"] = liveRoom.AvatarUrl,
            ["coverUrl"] = liveRoom.CoverUrl,
            ["sourceUrl"] = liveRoom.SourceUrl,
            ["detectedAtUtc"] = ChinaTime.ToBeijingTime(utcNow).ToString("O"),
            ["eventScriptOutput"] = NormalizeNotificationText(eventScriptOutput)
        };
        NotificationTemplateTime.AppendToStringMap(raw, utcNow);
        return CreateTokenMap(raw);
    }

    internal static Dictionary<string, string> BuildExceptionTokens(
        string source,
        string summary,
        string? detail,
        LiveRoom? liveRoom,
        RecordTask? recordTask,
        DateTimeOffset utcNow,
        string? eventScriptOutput = null)
    {
        var raw = new Dictionary<string, string?>
        {
            ["source"] = source,
            ["summary"] = summary,
            ["detail"] = detail,
            ["liveRoomId"] = liveRoom?.Id.ToString(),
            ["platform"] = liveRoom?.Platform.ToString(),
            ["roomId"] = liveRoom?.RoomId,
            ["title"] = liveRoom?.Title,
            ["anchor"] = liveRoom?.AnchorName,
            ["avatarUrl"] = liveRoom?.AvatarUrl,
            ["coverUrl"] = liveRoom?.CoverUrl,
            ["sourceUrl"] = liveRoom?.SourceUrl,
            ["recordTaskId"] = recordTask?.Id.ToString(),
            ["taskStatus"] = recordTask?.Status.ToString(),
            ["occurredAtUtc"] = ChinaTime.ToBeijingTime(utcNow).ToString("O"),
            ["eventScriptOutput"] = NormalizeNotificationText(eventScriptOutput)
        };
        NotificationTemplateTime.AppendToStringMap(raw, utcNow);
        return CreateTokenMap(raw);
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
        if (!settings.EnableEmailNotification || !settings.NotifyOnException)
        {
            return;
        }

        var tokens = BuildExceptionTokens(
            source,
            summary,
            detail,
            liveRoom,
            recordTask,
            DateTimeOffset.UtcNow,
            eventScriptOutput);

        var subject = RenderSubject(settings.EmailExceptionSubjectTemplate, tokens);
        var body = RenderHtml(settings.EmailExceptionBodyTemplateHtml, tokens);

        await SendAsync(settings, subject, body, cancellationToken);
    }

    public async Task SendTestAsync(SendTestEmailRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = new SystemSettingsDto
        {
            EnableEmailNotification = true,
            NotifyOnLiveStarted = true,
            NotifyOnException = true,
            EmailSmtpHost = request.EmailSmtpHost.Trim(),
            EmailSmtpPort = request.EmailSmtpPort,
            EmailUseSsl = request.EmailUseSsl,
            EmailUsername = request.EmailUsername.Trim(),
            EmailPassword = request.EmailPassword,
            EmailFromAddress = request.EmailFromAddress.Trim(),
            EmailFromDisplayName = request.EmailFromDisplayName.Trim(),
            EmailToAddresses = request.EmailToAddresses.Trim(),
            EmailLiveStartedSubjectTemplate = request.EmailLiveStartedSubjectTemplate,
            EmailLiveStartedBodyTemplateHtml = request.EmailLiveStartedBodyTemplateHtml,
            EmailExceptionSubjectTemplate = request.EmailExceptionSubjectTemplate,
            EmailExceptionBodyTemplateHtml = request.EmailExceptionBodyTemplateHtml
        };

        var nowUtc = DateTimeOffset.UtcNow;
        var sampleLiveRaw = new Dictionary<string, string?>
        {
            ["platform"] = "Douyin",
            ["roomId"] = "123456789",
            ["title"] = "Sample Live Title",
            ["anchor"] = "Sample Anchor",
            ["avatarUrl"] = "https://example.com/sample-avatar.jpg",
            ["coverUrl"] = "https://example.com/sample-cover.jpg",
            ["sourceUrl"] = "https://live.douyin.com/123456789",
            ["detectedAtUtc"] = ChinaTime.ToBeijingTime(nowUtc).ToString("O"),
            ["eventScriptOutput"] = "line one from script\nline two from script"
        };
        NotificationTemplateTime.AppendToStringMap(sampleLiveRaw, nowUtc);
        var sampleLiveTokens = CreateTokenMap(sampleLiveRaw);

        var sampleExceptionRaw = new Dictionary<string, string?>
        {
            ["source"] = "Scheduler",
            ["summary"] = "Background polling failed for a live room.",
            ["detail"] = "Sample stack trace or diagnostic detail goes here.",
            ["liveRoomId"] = Guid.NewGuid().ToString(),
            ["platform"] = "Douyin",
            ["roomId"] = "123456789",
            ["title"] = "Sample Live Title",
            ["anchor"] = "Sample Anchor",
            ["avatarUrl"] = "https://example.com/sample-avatar.jpg",
            ["coverUrl"] = "https://example.com/sample-cover.jpg",
            ["sourceUrl"] = "https://live.douyin.com/123456789",
            ["recordTaskId"] = Guid.NewGuid().ToString(),
            ["taskStatus"] = "Running",
            ["occurredAtUtc"] = ChinaTime.ToBeijingTime(nowUtc).ToString("O"),
            ["eventScriptOutput"] = "line one from script\nline two from script"
        };
        NotificationTemplateTime.AppendToStringMap(sampleExceptionRaw, nowUtc);
        var sampleExceptionTokens = CreateTokenMap(sampleExceptionRaw);

        var body = $$"""
<!DOCTYPE html>
<html lang="en">
  <body style="margin: 0; padding: 24px; background: #f5f7fb; font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937;">
    <div style="max-width: 880px; margin: 0 auto;">
      <h1 style="margin: 0 0 20px; color: #2f4c66;">LiveRecorder SMTP template test</h1>
      <div style="margin-bottom: 18px; padding: 18px 20px; border-radius: 12px; background: #ffffff; border: 1px solid #d9e1ea;">
        <h2 style="margin: 0 0 14px; color: #3e5f7c;">开播提醒示例</h2>
        <div style="margin-bottom: 10px; font-size: 13px; color: #6b7280;"><strong>Subject:</strong> {{WebUtility.HtmlEncode(RenderSubject(settings.EmailLiveStartedSubjectTemplate, sampleLiveTokens))}}</div>
        {{RenderHtml(settings.EmailLiveStartedBodyTemplateHtml, sampleLiveTokens)}}
      </div>
      <div style="padding: 18px 20px; border-radius: 12px; background: #ffffff; border: 1px solid #d9e1ea;">
        <h2 style="margin: 0 0 14px; color: #8b5e3c;">异常提醒示例</h2>
        <div style="margin-bottom: 10px; font-size: 13px; color: #6b7280;"><strong>Subject:</strong> {{WebUtility.HtmlEncode(RenderSubject(settings.EmailExceptionSubjectTemplate, sampleExceptionTokens))}}</div>
        {{RenderHtml(settings.EmailExceptionBodyTemplateHtml, sampleExceptionTokens)}}
      </div>
    </div>
  </body>
</html>
""";

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await SendAsync(settings, "[LiveRecorder] SMTP template test", body, timeoutCts.Token, swallowErrors: false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("SMTP 测试连接超时（15 秒），请检查服务器地址、端口与 TLS 配置。");
        }
    }

    public async Task SendDailyReviewAsync(DailyReviewReportDto report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);

        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableEmailNotification)
        {
            throw new InvalidOperationException("邮件通知未启用，无法推送日报。");
        }

        var subject = $"[LiveRecorder] Daily review: {report.Date}";
        var summary = report.Summary;
        var roomsMarkup = report.Rooms.Count == 0
            ? "<li>No live rooms recorded for this day.</li>"
            : string.Join(
                string.Empty,
                report.Rooms
                    .OrderByDescending(static item => item.TotalDurationSeconds)
                    .Take(8)
                    .Select(item =>
                        $"<li><strong>{WebUtility.HtmlEncode(item.AnchorName ?? item.LiveRoomTitleFallback())}</strong> ({WebUtility.HtmlEncode(item.PlatformName)} / {WebUtility.HtmlEncode(item.RoomId)}) - sessions {item.SessionCount}, segments {item.SegmentCount}, duration {summaryDuration(item.TotalDurationSeconds)}, danmaku {item.DanmakuCount}</li>"));

        var body = $$"""
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #3e5f7c;">Daily review</h2>
  <p>Date: <strong>{{WebUtility.HtmlEncode(report.Date)}}</strong></p>
  <ul>
    <li><strong>Active live rooms:</strong> {{summary.ActiveLiveRoomCount}}</li>
    <li><strong>Sessions:</strong> {{summary.SessionCount}}</li>
    <li><strong>Segments:</strong> {{summary.SegmentCount}}</li>
    <li><strong>Total duration:</strong> {{summaryDuration(summary.TotalDurationSeconds)}}</li>
    <li><strong>Warnings / Errors:</strong> {{summary.WarningCount}} / {{summary.ErrorCount}}</li>
    <li><strong>Total danmaku:</strong> {{summary.TotalDanmakuCount}}</li>
  </ul>
  <h3 style="margin: 20px 0 10px; color: #3e5f7c;">Top live rooms</h3>
  <ul>
    {{roomsMarkup}}
  </ul>
</div>
""";

        await SendAsync(settings, subject, body, cancellationToken, swallowErrors: false);
    }

    private async Task SendAsync(
        SystemSettingsDto settings,
        string subject,
        string body,
        CancellationToken cancellationToken,
        bool swallowErrors = true)
    {
        var recipients = ParseRecipients(settings.EmailToAddresses);
        if (string.IsNullOrWhiteSpace(settings.EmailSmtpHost) ||
            string.IsNullOrWhiteSpace(settings.EmailFromAddress) ||
            recipients.Count == 0)
        {
            if (swallowErrors)
            {
                return;
            }

            throw new InvalidOperationException("SMTP host, sender address or recipient list is missing.");
        }

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(settings.EmailFromAddress, settings.EmailFromDisplayName),
                Subject = subject,
                Body = body,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8,
                IsBodyHtml = true
            };

            foreach (var recipient in recipients)
            {
                message.To.Add(recipient);
            }

            using var client = new SmtpClient(settings.EmailSmtpHost, settings.EmailSmtpPort)
            {
                EnableSsl = settings.EmailUseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 30_000
            };

            if (!string.IsNullOrWhiteSpace(settings.EmailUsername))
            {
                client.Credentials = new NetworkCredential(settings.EmailUsername, settings.EmailPassword);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));
            using var registration = timeoutCts.Token.Register(client.SendAsyncCancel);
            await client.SendMailAsync(message, timeoutCts.Token);
        }
        catch (Exception ex)
        {
            if (!swallowErrors)
            {
                throw new InvalidOperationException($"SMTP email send failed: {ex.Message}", ex);
            }

            _logger.LogWarning(ex, "Email notification send failed");
        }
    }

    private static List<string> ParseRecipients(string rawAddresses) =>
        rawAddresses
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static Dictionary<string, string> CreateTokenMap(IReadOnlyDictionary<string, string?> rawTokens)
    {
        var tokens = rawTokens.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value?.Trim() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);
        tokens["appName"] = AppName;
        return tokens;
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

    internal static string RenderSubject(string template, IReadOnlyDictionary<string, string> tokens)
    {
        var rendered = RenderTemplate(template, tokens, htmlEncodeValues: false);
        rendered = rendered.Replace("\r", " ").Replace("\n", " ").Trim();
        return string.IsNullOrWhiteSpace(rendered) ? $"[{AppName}] Notification" : rendered;
    }

    internal static string RenderHtml(string template, IReadOnlyDictionary<string, string> tokens)
    {
        var rendered = RenderTemplate(template, tokens, htmlEncodeValues: true).Trim();
        return string.IsNullOrWhiteSpace(rendered) ? "<div></div>" : rendered;
    }

    private static string RenderTemplate(string template, IReadOnlyDictionary<string, string> tokens, bool htmlEncodeValues)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return string.Empty;
        }

        return TemplateTokenRegex.Replace(
            template,
            match =>
            {
                var tokenName = match.Groups["name"].Value;
                if (!tokens.TryGetValue(tokenName, out var value))
                {
                    return string.Empty;
                }

                return htmlEncodeValues ? WebUtility.HtmlEncode(value) : value;
            });
    }

    private static string summaryDuration(double seconds)
    {
        var normalized = Math.Max(0, seconds);
        var timeSpan = TimeSpan.FromSeconds(normalized);
        return timeSpan.TotalHours >= 1
            ? $"{timeSpan.TotalHours:F1} h"
            : $"{timeSpan.TotalMinutes:F0} min";
    }
}

file static class DailyReviewRoomEmailExtensions
{
    public static string LiveRoomTitleFallback(this DailyReviewRoomDto room) =>
        room.LiveRoomTitleSafe();

    public static string LiveRoomTitleSafe(this DailyReviewRoomDto room) =>
        string.IsNullOrWhiteSpace(room.Title)
            ? room.RoomId
            : room.Title!;
}
