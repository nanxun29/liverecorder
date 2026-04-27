using LiveRecorder.Application.Common;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Persistence;

public sealed class DatabaseInitializer
{
    private readonly LiveRecorderDbContext _dbContext;

    public DatabaseInitializer(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _dbContext.Database.EnsureCreatedAsync(cancellationToken);
        await _dbContext.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
        await _dbContext.Database.ExecuteSqlRawAsync("PRAGMA synchronous=NORMAL;", cancellationToken);
        await EnsureSchemaAsync(cancellationToken);
        await BackfillRecordSessionsAsync(cancellationToken);

        if (!await _dbContext.UserAccounts.AnyAsync(cancellationToken))
        {
            var now = DateTimeOffset.UtcNow;
            var admin = new UserAccount("admin", "Administrator", PasswordHasher.Hash("Admin@123"), now);
            await _dbContext.UserAccounts.AddAsync(admin, cancellationToken);
        }

        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ffmpeg.path"] = "ffmpeg",
            ["recording.output_root"] = "records",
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
            ["platform_proxy.douyin.enabled"] = "False",
            ["platform_proxy.douyin.url"] = string.Empty,
            ["platform_proxy.bilibili.enabled"] = "False",
            ["platform_proxy.bilibili.url"] = string.Empty,
            ["platform_proxy.huya.enabled"] = "False",
            ["platform_proxy.huya.url"] = string.Empty,
            ["event_scripts.enabled"] = "False",
            ["event_scripts.live_started.path"] = string.Empty,
            ["event_scripts.live_ended.path"] = string.Empty,
            ["event_scripts.segment_completed.path"] = string.Empty,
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

    private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _dbContext.Database.ExecuteSqlRawAsync(
                "ALTER TABLE LiveRooms ADD COLUMN IsEnabled INTEGER NOT NULL DEFAULT 1;",
                cancellationToken);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 &&
                                         ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
        {
        }

        try
        {
            await _dbContext.Database.ExecuteSqlRawAsync(
                "ALTER TABLE LiveRooms ADD COLUMN HasSentLiveNotificationForCurrentSession INTEGER NOT NULL DEFAULT 0;",
                cancellationToken);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 &&
                                         ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
        {
        }

        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN AvatarUrl TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN AnchorId TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN PreferredQualityOverride TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN OutputFormatOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN SaveModeOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN RecordingTemplateOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN SegmentDurationMinutesOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN EnableAutoReconnectOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN ReconnectDelayMaxSecondsOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN ReadWriteTimeoutMillisecondsOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN EnableDanmakuRecordingOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN DanmakuIncludeNonChatEventsOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN DanmakuMinPollIntervalMillisecondsOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN DanmakuRetryDelayMaxSecondsOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN LastAutoStartDecisionCode TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN LastAutoStartDecisionSummary TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN LastAutoStartDecisionDetail TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN LastAutoStartDecisionAt TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN Remark TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN IsPinned INTEGER NOT NULL DEFAULT 0;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN Alias TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN IsPriority INTEGER NOT NULL DEFAULT 0;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN PollingIntervalSecondsOverride INTEGER NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE LiveRooms ADD COLUMN LastStartRecordingTriggeredAt TEXT NULL;", cancellationToken);

        await _dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS RecordSessions (
                Id TEXT NOT NULL CONSTRAINT PK_RecordSessions PRIMARY KEY,
                LiveRoomId TEXT NOT NULL,
                Status INTEGER NOT NULL,
                PreferredQuality TEXT NOT NULL,
                OutputFormat INTEGER NOT NULL,
                SaveMode INTEGER NOT NULL,
                StreamUrl TEXT NULL,
                OutputPathPattern TEXT NULL,
                ActiveSegmentIndex INTEGER NOT NULL,
                SegmentCount INTEGER NOT NULL,
                RecorderProcessId INTEGER NULL,
                ErrorMessage TEXT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL,
                StartedAt TEXT NULL,
                EndedAt TEXT NULL
            );
            """,
            cancellationToken);

        await ExecuteAddColumnAsync("ALTER TABLE RecordTasks ADD COLUMN RecordSessionId TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordTasks ADD COLUMN SegmentIndex INTEGER NOT NULL DEFAULT 1;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN DanmakuFilePath TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN DanmakuMessageCount INTEGER NOT NULL DEFAULT 0;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN UploadStatus INTEGER NOT NULL DEFAULT 0;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN LastUploadProvider TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN RemoteVideoPath TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN RemoteDanmakuPath TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN LastUploadedAt TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN UploadErrorMessage TEXT NULL;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE RecordResults ADD COLUMN DeletedLocalFilesAfterUpload INTEGER NOT NULL DEFAULT 0;", cancellationToken);
        await ExecuteAddColumnAsync("ALTER TABLE SystemLogEntries ADD COLUMN RecordSessionId TEXT NULL;", cancellationToken);

        await _dbContext.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_RecordTasks_RecordSessionId_SegmentIndex ON RecordTasks (RecordSessionId, SegmentIndex);",
            cancellationToken);
        await _dbContext.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_RecordSessions_LiveRoomId_CreatedAt ON RecordSessions (LiveRoomId, CreatedAt);",
            cancellationToken);
        await _dbContext.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_SystemLogEntries_RecordSessionId ON SystemLogEntries (RecordSessionId);",
            cancellationToken);
    }

    private async Task ExecuteAddColumnAsync(string sql, CancellationToken cancellationToken)
    {
        try
        {
            await _dbContext.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 &&
                                         ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
        {
        }
    }

    private async Task BackfillRecordSessionsAsync(CancellationToken cancellationToken)
    {
        await using var connection = (SqliteConnection)_dbContext.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var selectCommand = connection.CreateCommand();
        selectCommand.CommandText =
            """
            SELECT Id, LiveRoomId, Status, PreferredQuality, OutputFormat, StreamUrl, OutputFilePath, ErrorMessage, CreatedAt, UpdatedAt, StartedAt, EndedAt
            FROM RecordTasks
            WHERE RecordSessionId IS NULL OR RecordSessionId = '';
            """;

        var orphanTasks = new List<LegacyTaskRow>();
        await using (var reader = await selectCommand.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                orphanTasks.Add(new LegacyTaskRow(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.IsDBNull(3) ? "origin" : reader.GetString(3),
                    reader.GetInt32(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11)));
            }
        }

        foreach (var orphanTask in orphanTasks)
        {
            var sessionId = Guid.NewGuid().ToString();
            var saveMode = !string.IsNullOrWhiteSpace(orphanTask.OutputFilePath) && orphanTask.OutputFilePath.Contains('%')
                ? (int)RecordSaveMode.Segmented
                : (int)RecordSaveMode.SingleFile;
            var segmentCount = 1;
            var activeSegmentIndex = orphanTask.Status is (int)RecordTaskStatus.Starting or (int)RecordTaskStatus.Running or (int)RecordTaskStatus.Stopping
                ? 1
                : 0;
            var insertSessionCommand = connection.CreateCommand();
            insertSessionCommand.CommandText =
                """
                INSERT INTO RecordSessions (
                    Id, LiveRoomId, Status, PreferredQuality, OutputFormat, SaveMode, StreamUrl, OutputPathPattern,
                    ActiveSegmentIndex, SegmentCount, RecorderProcessId, ErrorMessage, CreatedAt, UpdatedAt, StartedAt, EndedAt
                ) VALUES (
                    $id, $liveRoomId, $status, $preferredQuality, $outputFormat, $saveMode, $streamUrl, $outputPathPattern,
                    $activeSegmentIndex, $segmentCount, NULL, $errorMessage, $createdAt, $updatedAt, $startedAt, $endedAt
                );
                """;
            insertSessionCommand.Parameters.AddWithValue("$id", sessionId);
            insertSessionCommand.Parameters.AddWithValue("$liveRoomId", orphanTask.LiveRoomId);
            insertSessionCommand.Parameters.AddWithValue("$status", MapLegacyTaskStatusToSessionStatus(orphanTask.Status));
            insertSessionCommand.Parameters.AddWithValue("$preferredQuality", orphanTask.PreferredQuality);
            insertSessionCommand.Parameters.AddWithValue("$outputFormat", orphanTask.OutputFormat);
            insertSessionCommand.Parameters.AddWithValue("$saveMode", saveMode);
            insertSessionCommand.Parameters.AddWithValue("$streamUrl", (object?)orphanTask.StreamUrl ?? DBNull.Value);
            insertSessionCommand.Parameters.AddWithValue("$outputPathPattern", (object?)orphanTask.OutputFilePath ?? DBNull.Value);
            insertSessionCommand.Parameters.AddWithValue("$activeSegmentIndex", activeSegmentIndex);
            insertSessionCommand.Parameters.AddWithValue("$segmentCount", segmentCount);
            insertSessionCommand.Parameters.AddWithValue("$errorMessage", (object?)orphanTask.ErrorMessage ?? DBNull.Value);
            insertSessionCommand.Parameters.AddWithValue("$createdAt", orphanTask.CreatedAt);
            insertSessionCommand.Parameters.AddWithValue("$updatedAt", orphanTask.UpdatedAt);
            insertSessionCommand.Parameters.AddWithValue("$startedAt", (object?)orphanTask.StartedAt ?? DBNull.Value);
            insertSessionCommand.Parameters.AddWithValue("$endedAt", (object?)orphanTask.EndedAt ?? DBNull.Value);
            await insertSessionCommand.ExecuteNonQueryAsync(cancellationToken);

            var updateTaskCommand = connection.CreateCommand();
            updateTaskCommand.CommandText =
                """
                UPDATE RecordTasks
                SET RecordSessionId = $recordSessionId, SegmentIndex = COALESCE(SegmentIndex, 1)
                WHERE Id = $taskId;
                """;
            updateTaskCommand.Parameters.AddWithValue("$recordSessionId", sessionId);
            updateTaskCommand.Parameters.AddWithValue("$taskId", orphanTask.Id);
            await updateTaskCommand.ExecuteNonQueryAsync(cancellationToken);

            var updateLogsCommand = connection.CreateCommand();
            updateLogsCommand.CommandText =
                """
                UPDATE SystemLogEntries
                SET RecordSessionId = $recordSessionId
                WHERE RecordTaskId = $taskId AND (RecordSessionId IS NULL OR RecordSessionId = '');
                """;
            updateLogsCommand.Parameters.AddWithValue("$recordSessionId", sessionId);
            updateLogsCommand.Parameters.AddWithValue("$taskId", orphanTask.Id);
            await updateLogsCommand.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static int MapLegacyTaskStatusToSessionStatus(int taskStatus) =>
        taskStatus switch
        {
            (int)RecordTaskStatus.Pending => (int)RecordSessionStatus.Pending,
            (int)RecordTaskStatus.Starting => (int)RecordSessionStatus.Starting,
            (int)RecordTaskStatus.Running => (int)RecordSessionStatus.Running,
            (int)RecordTaskStatus.Stopping => (int)RecordSessionStatus.Stopping,
            (int)RecordTaskStatus.Completed => (int)RecordSessionStatus.Completed,
            (int)RecordTaskStatus.Failed => (int)RecordSessionStatus.Failed,
            (int)RecordTaskStatus.Stopped => (int)RecordSessionStatus.Stopped,
            _ => (int)RecordSessionStatus.Stopped
        };

    private sealed record LegacyTaskRow(
        string Id,
        string LiveRoomId,
        int Status,
        string PreferredQuality,
        int OutputFormat,
        string? StreamUrl,
        string? OutputFilePath,
        string? ErrorMessage,
        string CreatedAt,
        string UpdatedAt,
        string? StartedAt,
        string? EndedAt);
}
