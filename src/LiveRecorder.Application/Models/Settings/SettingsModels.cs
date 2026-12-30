using System.Text.Json.Serialization;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.Settings;

public static class EventScriptSourceModes
{
    public const string Path = "path";

    public const string Inline = "inline";
}

public sealed class PlatformProxySettingsDto
{
    public bool Enabled { get; set; }

    public string ProxyUrl { get; set; } = string.Empty;
}

public sealed class PlatformRequestSettingsDto
{
    public PlatformProxySettingsDto Proxy { get; set; } = new();

    public string UserAgent { get; set; } = string.Empty;

    public string Referer { get; set; } = string.Empty;

    public string Cookie { get; set; } = string.Empty;

    public static PlatformRequestSettingsDto CreateDefault(LivePlatformType platformType)
    {
        var definition = LivePlatformCatalog.Get(platformType);
        return new PlatformRequestSettingsDto
        {
            Proxy = new PlatformProxySettingsDto(),
            UserAgent = definition.DefaultUserAgent,
            Referer = definition.DefaultReferer,
            Cookie = string.Empty
        };
    }

    public PlatformRequestSettingsDto Clone() => new()
    {
        Proxy = new PlatformProxySettingsDto
        {
            Enabled = Proxy.Enabled,
            ProxyUrl = Proxy.ProxyUrl
        },
        UserAgent = UserAgent,
        Referer = Referer,
        Cookie = Cookie
    };
}

public sealed class WebDavUploadSettingsDto
{
    public string Endpoint { get; set; } = string.Empty;

    public string BasePath { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}

public sealed class S3UploadSettingsDto
{
    public string Endpoint { get; set; } = string.Empty;

    public string Bucket { get; set; } = string.Empty;

    public string Region { get; set; } = string.Empty;

    public string AccessKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    public string Prefix { get; set; } = string.Empty;

    public bool ForcePathStyle { get; set; }
}

public sealed class OpenListUploadSettingsDto
{
    public string BaseUrl { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string BasePath { get; set; } = string.Empty;

    public string SourcePath { get; set; } = string.Empty;

    public string DestinationPath { get; set; } = string.Empty;
}

public class OpenListConnectionRequest
{
    public string BaseUrl { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string? SourcePath { get; set; }

    public string? DestinationPath { get; set; }
}

public sealed class OpenListDirectoryRequest : OpenListConnectionRequest
{
    public string Path { get; set; } = "/";
}

public sealed class OpenListDirectoryItemDto
{
    public required string Name { get; init; }

    public required string Path { get; init; }
}

public sealed class OpenListDirectoryListDto
{
    public required string Path { get; init; }

    public bool CanWrite { get; init; }

    public required IReadOnlyList<OpenListDirectoryItemDto> Directories { get; init; }
}

public sealed class OpenListConnectionTestDto
{
    public bool Success { get; init; }

    public string? Version { get; init; }

    public required string Message { get; init; }

    public OpenListPathCheckDto? SourcePath { get; init; }

    public OpenListPathCheckDto? DestinationPath { get; init; }
}

public sealed class OpenListPathCheckDto
{
    public required string Path { get; init; }

    public bool Success { get; init; }

    public bool CanWrite { get; init; }

    public required string Message { get; init; }
}

public sealed class SystemSettingsDto
{
    public string FfmpegPath { get; set; } = "ffmpeg";

    public string OutputRoot { get; set; } = "records";

    public string OutputDirectoryTemplate { get; set; } = "{platform}/{yyyy}/{MM}/{dd}/{anchor}";

    public string OutputFileNameTemplate { get; set; } = "{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}";

    public string DefaultQuality { get; set; } = "origin";

    public RecordOutputFormat DefaultOutputFormat { get; set; } = RecordOutputFormat.Mp4;

    public RecordSaveMode SaveMode { get; set; } = RecordSaveMode.SingleFile;

    public RecordingTemplateType RecordingTemplate { get; set; } = RecordingTemplateType.StreamCopy;

    public int SegmentDurationMinutes { get; set; } = 30;

    public int MaxConcurrentFfmpegTranscodeTasks { get; set; } = 1;

    public int Mp4FinalizeTimeoutMinutes { get; set; } = 60;

    public bool EnableStorageGuard { get; set; } = true;

    public int PauseRecordingWhenFreeSpaceBelowMegabytes { get; set; } = 1024;

    public int ResumeRecordingWhenFreeSpaceAboveMegabytes { get; set; } = 4096;

    /// <summary>Disk free percentage above which storage is considered healthy (Green tier). Default 30%.</summary>
    public double StorageGreenThresholdPercent { get; set; } = 30;

    /// <summary>Disk free percentage below which storage is critical (Red tier). Default 10%.</summary>
    public double StorageRedThresholdPercent { get; set; } = 10;

    public bool EnableAutoReconnect { get; set; } = true;

    public int ReconnectDelayMaxSeconds { get; set; } = 5;

    public int ReadWriteTimeoutMilliseconds { get; set; } = 15000000;

    public bool EnableDanmakuRecording { get; set; } = true;

    public bool DanmakuIncludeNonChatEvents { get; set; } = true;

    public int DanmakuMinPollIntervalMilliseconds { get; set; } = 1000;

    public int DanmakuRetryDelayMaxSeconds { get; set; } = 15;

    public bool EnableBackgroundPolling { get; set; } = true;

    public bool AutoStartRecordingOnLive { get; set; } = true;

    public int PollingIntervalSeconds { get; set; } = 60;

    public bool UseAliasForStorage { get; set; }

    public bool EnableFileUpload { get; set; }

    public bool EnableAutoUpload { get; set; }

    public bool DeleteLocalFilesAfterUpload { get; set; }

    public UploadTargetType UploadTarget { get; set; } = UploadTargetType.None;

    public IDictionary<string, PlatformRequestSettingsDto> PlatformRequestSettings { get; set; } =
        CreatePlatformRequestSettingsMap();

    public WebDavUploadSettingsDto WebDavUpload { get; set; } = new();

    public S3UploadSettingsDto S3Upload { get; set; } = new();

    public OpenListUploadSettingsDto OpenListUpload { get; set; } = new();

    public bool EnableEventScripts { get; set; } = false;

    public bool EnableLiveStartedScript { get; set; } = false;

    public string LiveStartedScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string LiveStartedScriptPath { get; set; } = string.Empty;

    public string LiveStartedScriptContent { get; set; } = string.Empty;

    public bool EnableLiveEndedScript { get; set; } = false;

    public string LiveEndedScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string LiveEndedScriptPath { get; set; } = string.Empty;

    public string LiveEndedScriptContent { get; set; } = string.Empty;

    public bool EnableSegmentCompletedScript { get; set; } = false;

    public string SegmentCompletedScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string SegmentCompletedScriptPath { get; set; } = string.Empty;

    public string SegmentCompletedScriptContent { get; set; } = string.Empty;

    public int EventScriptTimeoutSeconds { get; set; } = 60;

    public int EventScriptRetryAttempts { get; set; } = 3;

    public int EventScriptRetryDelaySeconds { get; set; } = 10;

    public bool EnableRetentionCleanup { get; set; } = false;

    public int RetentionDays { get; set; } = 30;

    public bool RetentionDeleteFiles { get; set; } = false;

    public bool RetentionRequireUploadSuccess { get; set; } = false;

    public string RetentionVideoFileCondition { get; set; } = CleanupVideoFileConditions.Any;

    public IReadOnlyList<int> RetentionTaskStatuses { get; set; } = [];

    public bool EnableEmailNotification { get; set; } = false;

    public string EmailSmtpHost { get; set; } = string.Empty;

    public int EmailSmtpPort { get; set; } = 587;

    public bool EmailUseSsl { get; set; } = true;

    public string EmailUsername { get; set; } = string.Empty;

    public string EmailPassword { get; set; } = string.Empty;

    public string EmailFromAddress { get; set; } = string.Empty;

    public string EmailFromDisplayName { get; set; } = "Live Recorder";

    public string EmailToAddresses { get; set; } = string.Empty;

    public bool NotifyOnLiveStarted { get; set; } = true;

    public bool NotifyOnException { get; set; } = true;

    public string EmailLiveStartedSubjectTemplate { get; set; } = "[{{appName}}] Live started: {{anchor}} {{title}} ({{roomId}})";

    public string EmailLiveStartedBodyTemplateHtml { get; set; } = """
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #3e5f7c;">Live started</h2>
  <p>The monitored live room is now online.</p>
  <ul>
    <li><strong>Platform:</strong> {{platform}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Title:</strong> {{title}}</li>
    <li><strong>Anchor:</strong> {{anchor}}</li>
    <li><strong>Detected At (Beijing Time):</strong> {{detectedAtUtc}}</li>
  </ul>
  <p><strong>Source URL:</strong> <a href="{{sourceUrl}}">{{sourceUrl}}</a></p>
  <div style="margin-top: 16px;">
    <strong>Event Script Output:</strong>
  </div>
  <div style="margin-top: 8px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{eventScriptOutput}}</div>
</div>
""";

    public string EmailExceptionSubjectTemplate { get; set; } = "[{{appName}}] Exception: {{source}}";

    public string EmailExceptionBodyTemplateHtml { get; set; } = """
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #8b5e3c;">Exception detected</h2>
  <p>{{summary}}</p>
  <ul>
    <li><strong>Source:</strong> {{source}}</li>
    <li><strong>Live Room ID:</strong> {{liveRoomId}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Record Task ID:</strong> {{recordTaskId}}</li>
    <li><strong>Task Status:</strong> {{taskStatus}}</li>
    <li><strong>Occurred At (Beijing Time):</strong> {{occurredAtUtc}}</li>
  </ul>
  <div style="margin-top: 16px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{detail}}</div>
</div>
""";

    public bool EnableWebhookNotification { get; set; } = false;

    public string WebhookUrl { get; set; } = string.Empty;

    public string WebhookHeaders { get; set; } = string.Empty;

    public string WebhookBodyTemplate { get; set; } = string.Empty;

    public int WebhookTimeoutSeconds { get; set; } = 15;

    public bool NotifyWebhookOnLiveStarted { get; set; } = true;

    public bool NotifyWebhookOnException { get; set; } = true;

    [JsonIgnore]
    public PlatformProxySettingsDto DouyinProxy
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).Proxy;
        set => SetPlatformProxy(LivePlatformType.Douyin, value);
    }

    [JsonIgnore]
    public PlatformProxySettingsDto BilibiliProxy
    {
        get => GetPlatformRequestSettings(LivePlatformType.Bilibili).Proxy;
        set => SetPlatformProxy(LivePlatformType.Bilibili, value);
    }

    [JsonIgnore]
    public PlatformProxySettingsDto HuyaProxy
    {
        get => GetPlatformRequestSettings(LivePlatformType.Huya).Proxy;
        set => SetPlatformProxy(LivePlatformType.Huya, value);
    }

    [JsonIgnore]
    public string DouyinUserAgent
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).UserAgent;
        set => UpdatePlatformRequestSettings(LivePlatformType.Douyin, settings => settings.UserAgent = value?.Trim() ?? string.Empty);
    }

    [JsonIgnore]
    public string DouyinReferer
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).Referer;
        set => UpdatePlatformRequestSettings(LivePlatformType.Douyin, settings => settings.Referer = value?.Trim() ?? string.Empty);
    }

    [JsonIgnore]
    public string DouyinCookie
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).Cookie;
        set => UpdatePlatformRequestSettings(LivePlatformType.Douyin, settings => settings.Cookie = value?.Trim() ?? string.Empty);
    }

    public PlatformRequestSettingsDto GetPlatformRequestSettings(LivePlatformType platformType)
    {
        PlatformRequestSettings ??= SystemSettingsDto.CreatePlatformRequestSettingsMap();
        var platformKey = LivePlatformCatalog.GetKey(platformType);
        if (!PlatformRequestSettings.TryGetValue(platformKey, out var settings) || settings is null)
        {
            settings = PlatformRequestSettingsDto.CreateDefault(platformType);
            PlatformRequestSettings[platformKey] = settings;
        }

        settings.Proxy ??= new PlatformProxySettingsDto();
        settings.UserAgent = string.IsNullOrWhiteSpace(settings.UserAgent)
            ? LivePlatformCatalog.Get(platformType).DefaultUserAgent
            : settings.UserAgent.Trim();
        settings.Referer = string.IsNullOrWhiteSpace(settings.Referer)
            ? LivePlatformCatalog.Get(platformType).DefaultReferer
            : settings.Referer.Trim();
        settings.Cookie = settings.Cookie?.Trim() ?? string.Empty;
        settings.Proxy.ProxyUrl = settings.Proxy.ProxyUrl?.Trim() ?? string.Empty;
        return settings;
    }

    public static Dictionary<string, PlatformRequestSettingsDto> CreatePlatformRequestSettingsMap()
    {
        return LivePlatformCatalog.All.ToDictionary(
            static item => item.Key,
            static item => PlatformRequestSettingsDto.CreateDefault(item.Type),
            StringComparer.OrdinalIgnoreCase);
    }

    private void SetPlatformProxy(LivePlatformType platformType, PlatformProxySettingsDto? proxy)
    {
        UpdatePlatformRequestSettings(
            platformType,
            settings =>
            {
                settings.Proxy = proxy ?? new PlatformProxySettingsDto();
                settings.Proxy.ProxyUrl = settings.Proxy.ProxyUrl?.Trim() ?? string.Empty;
            });
    }

    private void UpdatePlatformRequestSettings(LivePlatformType platformType, Action<PlatformRequestSettingsDto> update)
    {
        var settings = GetPlatformRequestSettings(platformType);
        update(settings);
    }
}

public sealed class UpdateSystemSettingsRequest
{
    public string FfmpegPath { get; set; } = "ffmpeg";

    public string OutputRoot { get; set; } = "records";

    public string OutputDirectoryTemplate { get; set; } = "{platform}/{yyyy}/{MM}/{dd}/{anchor}";

    public string OutputFileNameTemplate { get; set; } = "{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}";

    public string DefaultQuality { get; set; } = "origin";

    public RecordOutputFormat DefaultOutputFormat { get; set; } = RecordOutputFormat.Mp4;

    public RecordSaveMode SaveMode { get; set; } = RecordSaveMode.SingleFile;

    public RecordingTemplateType RecordingTemplate { get; set; } = RecordingTemplateType.StreamCopy;

    public int SegmentDurationMinutes { get; set; } = 30;

    public int MaxConcurrentFfmpegTranscodeTasks { get; set; } = 1;

    public int Mp4FinalizeTimeoutMinutes { get; set; } = 60;

    public bool EnableStorageGuard { get; set; } = true;

    public int PauseRecordingWhenFreeSpaceBelowMegabytes { get; set; } = 1024;

    public int ResumeRecordingWhenFreeSpaceAboveMegabytes { get; set; } = 4096;

    /// <summary>Disk free percentage above which storage is considered healthy (Green tier). Default 30%.</summary>
    public double StorageGreenThresholdPercent { get; set; } = 30;

    /// <summary>Disk free percentage below which storage is critical (Red tier). Default 10%.</summary>
    public double StorageRedThresholdPercent { get; set; } = 10;

    public bool EnableAutoReconnect { get; set; } = true;

    public int ReconnectDelayMaxSeconds { get; set; } = 5;

    public int ReadWriteTimeoutMilliseconds { get; set; } = 15000000;

    public bool EnableDanmakuRecording { get; set; } = true;

    public bool DanmakuIncludeNonChatEvents { get; set; } = true;

    public int DanmakuMinPollIntervalMilliseconds { get; set; } = 1000;

    public int DanmakuRetryDelayMaxSeconds { get; set; } = 15;

    public bool EnableBackgroundPolling { get; set; } = true;

    public bool AutoStartRecordingOnLive { get; set; } = true;

    public int PollingIntervalSeconds { get; set; } = 60;

    public bool UseAliasForStorage { get; set; }

    public bool EnableFileUpload { get; set; }

    public bool EnableAutoUpload { get; set; }

    public bool DeleteLocalFilesAfterUpload { get; set; }

    public UploadTargetType UploadTarget { get; set; } = UploadTargetType.None;

    public IDictionary<string, PlatformRequestSettingsDto> PlatformRequestSettings { get; set; } =
        SystemSettingsDto.CreatePlatformRequestSettingsMap();

    public WebDavUploadSettingsDto WebDavUpload { get; set; } = new();

    public S3UploadSettingsDto S3Upload { get; set; } = new();

    public OpenListUploadSettingsDto OpenListUpload { get; set; } = new();

    public bool EnableEventScripts { get; set; } = false;

    public bool EnableLiveStartedScript { get; set; } = false;

    public string LiveStartedScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string LiveStartedScriptPath { get; set; } = string.Empty;

    public string LiveStartedScriptContent { get; set; } = string.Empty;

    public bool EnableLiveEndedScript { get; set; } = false;

    public string LiveEndedScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string LiveEndedScriptPath { get; set; } = string.Empty;

    public string LiveEndedScriptContent { get; set; } = string.Empty;

    public bool EnableSegmentCompletedScript { get; set; } = false;

    public string SegmentCompletedScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string SegmentCompletedScriptPath { get; set; } = string.Empty;

    public string SegmentCompletedScriptContent { get; set; } = string.Empty;

    public int EventScriptTimeoutSeconds { get; set; } = 60;

    public int EventScriptRetryAttempts { get; set; } = 3;

    public int EventScriptRetryDelaySeconds { get; set; } = 10;

    public bool EnableRetentionCleanup { get; set; } = false;

    public int RetentionDays { get; set; } = 30;

    public bool RetentionDeleteFiles { get; set; } = false;

    public bool RetentionRequireUploadSuccess { get; set; } = false;

    public string RetentionVideoFileCondition { get; set; } = CleanupVideoFileConditions.Any;

    public IReadOnlyList<int> RetentionTaskStatuses { get; set; } = [];

    public bool EnableEmailNotification { get; set; } = false;

    public string EmailSmtpHost { get; set; } = string.Empty;

    public int EmailSmtpPort { get; set; } = 587;

    public bool EmailUseSsl { get; set; } = true;

    public string EmailUsername { get; set; } = string.Empty;

    public string EmailPassword { get; set; } = string.Empty;

    public string EmailFromAddress { get; set; } = string.Empty;

    public string EmailFromDisplayName { get; set; } = "Live Recorder";

    public string EmailToAddresses { get; set; } = string.Empty;

    public bool NotifyOnLiveStarted { get; set; } = true;

    public bool NotifyOnException { get; set; } = true;

    public string EmailLiveStartedSubjectTemplate { get; set; } = "[{{appName}}] Live started: {{anchor}} {{title}} ({{roomId}})";

    public string EmailLiveStartedBodyTemplateHtml { get; set; } = """
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #3e5f7c;">Live started</h2>
  <p>The monitored live room is now online.</p>
  <ul>
    <li><strong>Platform:</strong> {{platform}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Title:</strong> {{title}}</li>
    <li><strong>Anchor:</strong> {{anchor}}</li>
    <li><strong>Detected At (Beijing Time):</strong> {{detectedAtUtc}}</li>
  </ul>
  <p><strong>Source URL:</strong> <a href="{{sourceUrl}}">{{sourceUrl}}</a></p>
  <div style="margin-top: 16px;">
    <strong>Event Script Output:</strong>
  </div>
  <div style="margin-top: 8px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{eventScriptOutput}}</div>
</div>
""";

    public string EmailExceptionSubjectTemplate { get; set; } = "[{{appName}}] Exception: {{source}}";

    public string EmailExceptionBodyTemplateHtml { get; set; } = """
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #8b5e3c;">Exception detected</h2>
  <p>{{summary}}</p>
  <ul>
    <li><strong>Source:</strong> {{source}}</li>
    <li><strong>Live Room ID:</strong> {{liveRoomId}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Record Task ID:</strong> {{recordTaskId}}</li>
    <li><strong>Task Status:</strong> {{taskStatus}}</li>
    <li><strong>Occurred At (Beijing Time):</strong> {{occurredAtUtc}}</li>
  </ul>
  <div style="margin-top: 16px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{detail}}</div>
</div>
""";

    public bool EnableWebhookNotification { get; set; } = false;

    public string WebhookUrl { get; set; } = string.Empty;

    public string WebhookHeaders { get; set; } = string.Empty;

    public string WebhookBodyTemplate { get; set; } = string.Empty;

    public int WebhookTimeoutSeconds { get; set; } = 15;

    public bool NotifyWebhookOnLiveStarted { get; set; } = true;

    public bool NotifyWebhookOnException { get; set; } = true;

    [JsonIgnore]
    public PlatformProxySettingsDto DouyinProxy
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).Proxy;
        set => SetPlatformProxy(LivePlatformType.Douyin, value);
    }

    [JsonIgnore]
    public PlatformProxySettingsDto BilibiliProxy
    {
        get => GetPlatformRequestSettings(LivePlatformType.Bilibili).Proxy;
        set => SetPlatformProxy(LivePlatformType.Bilibili, value);
    }

    [JsonIgnore]
    public PlatformProxySettingsDto HuyaProxy
    {
        get => GetPlatformRequestSettings(LivePlatformType.Huya).Proxy;
        set => SetPlatformProxy(LivePlatformType.Huya, value);
    }

    [JsonIgnore]
    public string DouyinUserAgent
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).UserAgent;
        set => UpdatePlatformRequestSettings(LivePlatformType.Douyin, settings => settings.UserAgent = value?.Trim() ?? string.Empty);
    }

    [JsonIgnore]
    public string DouyinReferer
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).Referer;
        set => UpdatePlatformRequestSettings(LivePlatformType.Douyin, settings => settings.Referer = value?.Trim() ?? string.Empty);
    }

    [JsonIgnore]
    public string DouyinCookie
    {
        get => GetPlatformRequestSettings(LivePlatformType.Douyin).Cookie;
        set => UpdatePlatformRequestSettings(LivePlatformType.Douyin, settings => settings.Cookie = value?.Trim() ?? string.Empty);
    }

    public PlatformRequestSettingsDto GetPlatformRequestSettings(LivePlatformType platformType)
    {
        PlatformRequestSettings ??= SystemSettingsDto.CreatePlatformRequestSettingsMap();
        var platformKey = LivePlatformCatalog.GetKey(platformType);
        if (!PlatformRequestSettings.TryGetValue(platformKey, out var settings) || settings is null)
        {
            settings = PlatformRequestSettingsDto.CreateDefault(platformType);
            PlatformRequestSettings[platformKey] = settings;
        }

        settings.Proxy ??= new PlatformProxySettingsDto();
        settings.UserAgent = string.IsNullOrWhiteSpace(settings.UserAgent)
            ? LivePlatformCatalog.Get(platformType).DefaultUserAgent
            : settings.UserAgent.Trim();
        settings.Referer = string.IsNullOrWhiteSpace(settings.Referer)
            ? LivePlatformCatalog.Get(platformType).DefaultReferer
            : settings.Referer.Trim();
        settings.Cookie = settings.Cookie?.Trim() ?? string.Empty;
        settings.Proxy.ProxyUrl = settings.Proxy.ProxyUrl?.Trim() ?? string.Empty;
        return settings;
    }

    private void SetPlatformProxy(LivePlatformType platformType, PlatformProxySettingsDto? proxy)
    {
        UpdatePlatformRequestSettings(
            platformType,
            settings =>
            {
                settings.Proxy = proxy ?? new PlatformProxySettingsDto();
                settings.Proxy.ProxyUrl = settings.Proxy.ProxyUrl?.Trim() ?? string.Empty;
            });
    }

    private void UpdatePlatformRequestSettings(LivePlatformType platformType, Action<PlatformRequestSettingsDto> update)
    {
        var settings = GetPlatformRequestSettings(platformType);
        update(settings);
    }
}

public sealed class SendTestEmailRequest
{
    public string EmailSmtpHost { get; set; } = string.Empty;

    public int EmailSmtpPort { get; set; } = 587;

    public bool EmailUseSsl { get; set; } = true;

    public string EmailUsername { get; set; } = string.Empty;

    public string EmailPassword { get; set; } = string.Empty;

    public string EmailFromAddress { get; set; } = string.Empty;

    public string EmailFromDisplayName { get; set; } = "Live Recorder";

    public string EmailToAddresses { get; set; } = string.Empty;

    public string EmailLiveStartedSubjectTemplate { get; set; } = "[{{appName}}] Live started: {{anchor}} {{title}} ({{roomId}})";

    public string EmailLiveStartedBodyTemplateHtml { get; set; } = """
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #3e5f7c;">Live started</h2>
  <p>The monitored live room is now online.</p>
  <ul>
    <li><strong>Platform:</strong> {{platform}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Title:</strong> {{title}}</li>
    <li><strong>Anchor:</strong> {{anchor}}</li>
    <li><strong>Detected At (Beijing Time):</strong> {{detectedAtUtc}}</li>
  </ul>
  <p><strong>Source URL:</strong> <a href="{{sourceUrl}}">{{sourceUrl}}</a></p>
  <div style="margin-top: 16px;">
    <strong>Event Script Output:</strong>
  </div>
  <div style="margin-top: 8px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{eventScriptOutput}}</div>
</div>
""";

    public string EmailExceptionSubjectTemplate { get; set; } = "[{{appName}}] Exception: {{source}}";

    public string EmailExceptionBodyTemplateHtml { get; set; } = """
<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #8b5e3c;">Exception detected</h2>
  <p>{{summary}}</p>
  <ul>
    <li><strong>Source:</strong> {{source}}</li>
    <li><strong>Live Room ID:</strong> {{liveRoomId}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Record Task ID:</strong> {{recordTaskId}}</li>
    <li><strong>Task Status:</strong> {{taskStatus}}</li>
    <li><strong>Occurred At (Beijing Time):</strong> {{occurredAtUtc}}</li>
  </ul>
  <div style="margin-top: 16px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{detail}}</div>
</div>
""";
}

public sealed class TestEventScriptRequest
{
    public string EventType { get; set; } = "live_started";

    public string ScriptMode { get; set; } = EventScriptSourceModes.Path;

    public string ScriptPath { get; set; } = string.Empty;

    public string ScriptContent { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 60;
}

public sealed class EventScriptExecutionResultDto
{
    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? Detail { get; init; }

    public string? CustomLogOutput { get; init; }
}

public sealed class EventScriptTestResultDto
{
    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? Detail { get; init; }

    public string? CustomLogOutput { get; init; }
}

public sealed class SendTestWebhookRequest
{
    public string WebhookUrl { get; set; } = string.Empty;

    public string WebhookHeaders { get; set; } = string.Empty;

    public string WebhookBodyTemplate { get; set; } = string.Empty;

    public int WebhookTimeoutSeconds { get; set; } = 15;
}

public sealed class WebhookTestResultDto
{
    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? Detail { get; init; }
}

public sealed class ImportSystemSettingsRequest
{
    public SystemSettingsDto? Settings { get; set; }
}
