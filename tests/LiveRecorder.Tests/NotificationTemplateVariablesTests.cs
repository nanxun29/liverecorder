using System.Text.Json;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;
using Xunit;

namespace LiveRecorder.Tests;

public sealed class NotificationTemplateVariablesTests
{
    private static readonly DateTimeOffset FixedUtcTime = new(2026, 12, 29, 19, 5, 9, TimeSpan.Zero);

    private static LiveRoom CreateSampleRoom(string? avatarUrl = "https://cdn.example.com/avatar.jpg", string? coverUrl = "https://cdn.example.com/cover.jpg")
    {
        var room = new LiveRoom(
            LivePlatformType.Bilibili,
            "https://live.bilibili.com/21452505",
            "21452505",
            "https://live.bilibili.com/21452505",
            FixedUtcTime);
        room.UpdateMetadata(
            title: "跨年直播测试",
            anchorName: "测试主播",
            anchorId: "uid-42",
            avatarUrl: avatarUrl,
            coverUrl: coverUrl,
            updatedAt: FixedUtcTime);
        return room;
    }

    [Fact]
    public void EmailLiveStartedTokens_IncludeSplitBeijingTimeAndMediaUrls()
    {
        var room = CreateSampleRoom();

        var tokens = EmailNotificationService.BuildLiveStartedTokens(room, FixedUtcTime, "script ok");

        // 2026-12-29T19:05:09Z -> Beijing time 2026-12-30 03:05:09 (Wednesday)
        Assert.Equal("2026", tokens["year"]);
        Assert.Equal("12", tokens["month"]);
        Assert.Equal("30", tokens["day"]);
        Assert.Equal("03", tokens["hour"]);
        Assert.Equal("05", tokens["minute"]);
        Assert.Equal("09", tokens["second"]);
        Assert.Equal("2026-12-30", tokens["date"]);
        Assert.Equal("03:05:09", tokens["time"]);
        Assert.Equal("2026-12-30 03:05:09", tokens["dateTime"]);
        Assert.Equal("星期三", tokens["weekday"]);
        Assert.Equal(FixedUtcTime.ToUnixTimeSeconds().ToString(), tokens["unixTimestamp"]);
        Assert.Equal("https://cdn.example.com/avatar.jpg", tokens["avatarUrl"]);
        Assert.Equal("https://cdn.example.com/cover.jpg", tokens["coverUrl"]);
        Assert.StartsWith("2026-12-30T03:05:09", tokens["detectedAtUtc"], StringComparison.Ordinal);

        var subject = EmailNotificationService.RenderSubject(
            "[{{year}}/{{month}}/{{day}} {{hour}}:{{minute}} {{weekday}}] {{anchor}} 开播了",
            tokens);
        Assert.Equal("[2026/12/30 03:05 星期三] 测试主播 开播了", subject);

        var html = EmailNotificationService.RenderHtml(
            "<img src=\"{{avatarUrl}}\" /><img src=\"{{coverUrl}}\" /><span>{{date}} {{time}}</span>",
            tokens);
        Assert.Contains("https://cdn.example.com/avatar.jpg", html, StringComparison.Ordinal);
        Assert.Contains("https://cdn.example.com/cover.jpg", html, StringComparison.Ordinal);
        Assert.Contains("2026-12-30 03:05:09", html, StringComparison.Ordinal);
    }

    [Fact]
    public void EmailExceptionTokens_HandleNullRoomAndIncludeSplitTime()
    {
        var tokens = EmailNotificationService.BuildExceptionTokens(
            source: "Scheduler",
            summary: "Polling failed",
            detail: "Timeout",
            liveRoom: null,
            recordTask: null,
            utcNow: FixedUtcTime);

        Assert.Equal("2026", tokens["year"]);
        Assert.Equal("12", tokens["month"]);
        Assert.Equal("30", tokens["day"]);
        Assert.Equal("星期三", tokens["weekday"]);
        Assert.Equal(string.Empty, tokens["avatarUrl"]);
        Assert.Equal(string.Empty, tokens["coverUrl"]);
        Assert.StartsWith("2026-12-30T03:05:09", tokens["occurredAtUtc"], StringComparison.Ordinal);
    }

    [Fact]
    public void WebhookDefaultPayload_ContainsStructuredSentAtAndLiveRoomMediaUrls()
    {
        var room = CreateSampleRoom();
        var payload = WebhookNotificationService.BuildDefaultPayload(
            eventType: "live_started",
            summary: "Live started",
            detail: null,
            source: "LiveStatusMonitor",
            liveRoom: room,
            recordTask: null,
            report: null,
            eventScriptOutput: null,
            utcNow: FixedUtcTime);
        var variables = WebhookNotificationService.BuildTemplateVariables(payload, report: null);

        var defaultJson = WebhookNotificationService.BuildRequestBody(null, payload, variables);
        using var doc = JsonDocument.Parse(defaultJson);
        var root = doc.RootElement;

        Assert.Equal(FixedUtcTime.ToString("O"), root.GetProperty("sentAtUtc").GetString());
        var sentAt = root.GetProperty("sentAt");
        Assert.Equal("2026", sentAt.GetProperty("year").GetString());
        Assert.Equal("12", sentAt.GetProperty("month").GetString());
        Assert.Equal("30", sentAt.GetProperty("day").GetString());
        Assert.Equal("03", sentAt.GetProperty("hour").GetString());
        Assert.Equal("05", sentAt.GetProperty("minute").GetString());
        Assert.Equal("09", sentAt.GetProperty("second").GetString());
        Assert.Equal("2026-12-30", sentAt.GetProperty("date").GetString());
        Assert.Equal("03:05:09", sentAt.GetProperty("time").GetString());
        Assert.Equal("2026-12-30 03:05:09", sentAt.GetProperty("dateTime").GetString());
        Assert.Equal("星期三", sentAt.GetProperty("weekday").GetString());
        Assert.Equal(FixedUtcTime.ToUnixTimeSeconds(), sentAt.GetProperty("unixTimestamp").GetInt64());

        var liveRoomJson = root.GetProperty("liveRoom");
        Assert.Equal("https://cdn.example.com/avatar.jpg", liveRoomJson.GetProperty("avatarUrl").GetString());
        Assert.Equal("https://cdn.example.com/cover.jpg", liveRoomJson.GetProperty("coverUrl").GetString());
    }

    [Fact]
    public void WebhookCustomTemplate_RendersFlatAndNestedTimeTokensAndMediaUrls()
    {
        var room = CreateSampleRoom(avatarUrl: null, coverUrl: "https://cdn.example.com/cover-only.png");
        var payload = WebhookNotificationService.BuildDefaultPayload(
            eventType: "live_started",
            summary: "Live started",
            detail: null,
            source: "LiveStatusMonitor",
            liveRoom: room,
            recordTask: null,
            report: null,
            eventScriptOutput: null,
            utcNow: FixedUtcTime);
        var variables = WebhookNotificationService.BuildTemplateVariables(payload, report: null);

        const string template = """
        {
          "formatted": "{{year}}年{{month}}月{{day}}日 {{hour}}:{{minute}}:{{second}} ({{sentAt.weekday}})",
          "dateTime": "{{dateTime}}",
          "ts": "{{unixTimestamp}}",
          "avatar": "{{liveRoom.avatarUrl}}",
          "cover": "{{liveRoom.coverUrl}}",
          "markdown": "![封面]({{liveRoom.coverUrl}})"
        }
        """;

        var rendered = WebhookNotificationService.BuildRequestBody(template, payload, variables);
        using var doc = JsonDocument.Parse(rendered);
        var root = doc.RootElement;

        Assert.Equal("2026年12月30日 03:05:09 (星期三)", root.GetProperty("formatted").GetString());
        Assert.Equal("2026-12-30 03:05:09", root.GetProperty("dateTime").GetString());
        Assert.Equal(FixedUtcTime.ToUnixTimeSeconds(), root.GetProperty("ts").GetInt64());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("avatar").ValueKind);
        Assert.Equal("https://cdn.example.com/cover-only.png", root.GetProperty("cover").GetString());
        Assert.Equal("![封面](https://cdn.example.com/cover-only.png)", root.GetProperty("markdown").GetString());
    }
}
