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

    public PlatformProxySettingsDto DouyinProxy { get; set; } = new();

    public PlatformProxySettingsDto BilibiliProxy { get; set; } = new();

    public PlatformProxySettingsDto HuyaProxy { get; set; } = new();

    public WebDavUploadSettingsDto WebDavUpload { get; set; } = new();

    public S3UploadSettingsDto S3Upload { get; set; } = new();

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

    public bool EnableRetentionCleanup { get; set; } = false;

    public int RetentionDays { get; set; } = 30;

    public bool RetentionDeleteFiles { get; set; } = false;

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

    public string DouyinUserAgent { get; set; } =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36";

    public string DouyinReferer { get; set; } = "https://live.douyin.com/";

    public string DouyinCookie { get; set; } = string.Empty;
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

    public PlatformProxySettingsDto DouyinProxy { get; set; } = new();

    public PlatformProxySettingsDto BilibiliProxy { get; set; } = new();

    public PlatformProxySettingsDto HuyaProxy { get; set; } = new();

    public WebDavUploadSettingsDto WebDavUpload { get; set; } = new();

    public S3UploadSettingsDto S3Upload { get; set; } = new();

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

    public bool EnableRetentionCleanup { get; set; } = false;

    public int RetentionDays { get; set; } = 30;

    public bool RetentionDeleteFiles { get; set; } = false;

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

    public string DouyinUserAgent { get; set; } =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36";

    public string DouyinReferer { get; set; } = "https://live.douyin.com/";

    public string DouyinCookie { get; set; } = string.Empty;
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

public sealed class RetentionCleanupResultDto
{
    public int DeletedSessionCount { get; init; }

    public int DeletedTaskCount { get; init; }

    public int DeletedResultCount { get; init; }

    public int DeletedLogCount { get; init; }

    public int DeletedFileCount { get; init; }

    public int DeletedDanmakuFileCount { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }
}

public sealed class ImportSystemSettingsRequest
{
    public SystemSettingsDto? Settings { get; set; }
}
