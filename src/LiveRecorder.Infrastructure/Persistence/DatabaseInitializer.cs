using LiveRecorder.Application.Common;
using LiveRecorder.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Persistence;

public sealed class DatabaseInitializer
{
    private const string DefaultAdminPasswordEnvironmentVariable = "LIVE_RECORDER_DEFAULT_ADMIN_PASSWORD";

    private readonly LiveRecorderDbContext _dbContext;

    public DatabaseInitializer(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        InitializeAsync(seedDefaults: true, cancellationToken);

    public async Task InitializeAsync(bool seedDefaults, CancellationToken cancellationToken = default)
    {
        await _dbContext.Database.MigrateAsync(cancellationToken);

        if (!seedDefaults)
        {
            return;
        }

        if (!await _dbContext.UserAccounts.AnyAsync(cancellationToken))
        {
            var now = DateTimeOffset.UtcNow;
            var passwordHash = PasswordHasher.Hash(GetDefaultAdminPassword());
            Environment.SetEnvironmentVariable(DefaultAdminPasswordEnvironmentVariable, null);
            var admin = new UserAccount("admin", "Administrator", passwordHash, now);
            await _dbContext.UserAccounts.AddAsync(admin, cancellationToken);
        }

        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ffmpeg.path"] = "ffmpeg",
            ["recording.output_root"] = GetDefaultOutputRoot(),
            ["recording.output_directory_template"] = "{platform}/{yyyy}/{MM}/{dd}/{anchor}",
            ["recording.output_file_name_template"] = "{HHmmss}_{anchor}_{title}_{roomId}{segmentSuffix}",
            ["recording.default_quality"] = "origin",
            ["recording.default_output_format"] = "Mp4",
            ["recording.save_mode"] = "SingleFile",
            ["recording.template"] = "StreamCopy",
            ["recording.segment_duration_minutes"] = "30",
            ["recording.max_concurrent_ffmpeg_transcode_tasks"] = "1",
            ["recording.mp4_finalize_timeout_minutes"] = "60",
            ["storage.guard.enabled"] = "True",
            ["storage.guard.pause_recording_below_mb"] = "1024",
            ["storage.guard.resume_recording_above_mb"] = "4096",
            ["recording.enable_auto_reconnect"] = "True",
            ["recording.reconnect_delay_max_seconds"] = "5",
            ["recording.read_write_timeout_milliseconds"] = "15000000",
            ["recording.enable_danmaku_recording"] = "True",
            ["recording.danmaku_include_non_chat_events"] = "True",
            ["recording.danmaku_min_poll_interval_milliseconds"] = "1000",
            ["recording.danmaku_retry_delay_max_seconds"] = "15",
            ["scheduler.enable_background_polling"] = "True",
            ["scheduler.auto_start_recording_on_live"] = "True",
            ["scheduler.polling_interval_seconds"] = "60",
            ["recording.use_alias_for_storage"] = "False",
            ["upload.enabled"] = "False",
            ["upload.auto_upload"] = "False",
            ["upload.delete_local_files_after_upload"] = "False",
            ["upload.target"] = "None",
            ["upload.webdav.endpoint"] = string.Empty,
            ["upload.webdav.base_path"] = string.Empty,
            ["upload.webdav.username"] = string.Empty,
            ["upload.webdav.password"] = string.Empty,
            ["upload.s3.endpoint"] = string.Empty,
            ["upload.s3.bucket"] = string.Empty,
            ["upload.s3.region"] = string.Empty,
            ["upload.s3.access_key"] = string.Empty,
            ["upload.s3.secret_key"] = string.Empty,
            ["upload.s3.prefix"] = string.Empty,
            ["upload.s3.force_path_style"] = "False",
            ["upload.openlist.base_url"] = string.Empty,
            ["upload.openlist.username"] = string.Empty,
            ["upload.openlist.password"] = string.Empty,
            ["upload.openlist.base_path"] = string.Empty,
            ["upload.openlist.source_path"] = string.Empty,
            ["upload.openlist.destination_path"] = string.Empty,
            ["platform_proxy.douyin.enabled"] = "False",
            ["platform_proxy.douyin.url"] = string.Empty,
            ["platform_proxy.bilibili.enabled"] = "False",
            ["platform_proxy.bilibili.url"] = string.Empty,
            ["platform_proxy.huya.enabled"] = "False",
            ["platform_proxy.huya.url"] = string.Empty,
            ["event_scripts.enabled"] = "False",
            ["event_scripts.live_started.enabled"] = "False",
            ["event_scripts.live_started.path"] = string.Empty,
            ["event_scripts.live_started.content"] = string.Empty,
            ["event_scripts.live_started.mode"] = "Path",
            ["event_scripts.live_ended.enabled"] = "False",
            ["event_scripts.live_ended.path"] = string.Empty,
            ["event_scripts.live_ended.content"] = string.Empty,
            ["event_scripts.live_ended.mode"] = "Path",
            ["event_scripts.segment_completed.enabled"] = "False",
            ["event_scripts.segment_completed.path"] = string.Empty,
            ["event_scripts.segment_completed.content"] = string.Empty,
            ["event_scripts.segment_completed.mode"] = "Path",
            ["event_scripts.timeout_seconds"] = "60",
            ["retention.cleanup.enabled"] = "False",
            ["retention.cleanup.days"] = "30",
            ["retention.cleanup.delete_files"] = "False",
            ["notification.email.enabled"] = "False",
            ["notification.email.smtp_host"] = string.Empty,
            ["notification.email.smtp_port"] = "587",
            ["notification.email.use_ssl"] = "True",
            ["notification.email.username"] = string.Empty,
            ["notification.email.password"] = string.Empty,
            ["notification.email.from_address"] = string.Empty,
            ["notification.email.from_display_name"] = "Live Recorder",
            ["notification.email.to_addresses"] = string.Empty,
            ["notification.email.notify_live_started"] = "True",
            ["notification.email.notify_exception"] = "True",
            ["notification.email.live_started.subject_template"] = "[{{appName}}] Live started: {{anchor}} {{title}} ({{roomId}})",
            ["notification.email.live_started.body_template_html"] = """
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
""",
            ["notification.email.exception.subject_template"] = "[{{appName}}] Exception: {{source}}",
            ["notification.email.exception.body_template_html"] = """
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
""",
            ["notification.webhook.enabled"] = "False",
            ["notification.webhook.url"] = string.Empty,
            ["notification.webhook.headers"] = string.Empty,
            ["notification.webhook.timeout_seconds"] = "15",
            ["notification.webhook.notify_live_started"] = "True",
            ["notification.webhook.notify_exception"] = "True",
            ["douyin.user_agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36",
            ["douyin.referer"] = "https://live.douyin.com/",
            ["douyin.cookie"] = string.Empty
        };

        var existingKeys = await _dbContext.AppSettings
            .Select(static item => item.Key)
            .ToListAsync(cancellationToken);

        foreach (var pair in defaults.Where(pair => !existingKeys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)))
        {
            await _dbContext.AppSettings.AddAsync(new AppSetting(pair.Key, pair.Value, DateTimeOffset.UtcNow), cancellationToken);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string GetDefaultOutputRoot()
    {
        var configured = Environment.GetEnvironmentVariable("LIVE_RECORDER_DEFAULT_OUTPUT_ROOT");
        return string.IsNullOrWhiteSpace(configured) ? "records" : configured.Trim();
    }

    private static string GetDefaultAdminPassword()
    {
        var configured = Environment.GetEnvironmentVariable(DefaultAdminPasswordEnvironmentVariable);
        return string.IsNullOrEmpty(configured) ? "Admin@123" : configured;
    }
}
