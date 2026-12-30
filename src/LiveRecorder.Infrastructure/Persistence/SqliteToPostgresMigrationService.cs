using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Persistence;

public sealed class SqliteToPostgresMigrationService
{
    private static readonly string[] MigrationTableOrder =
    [
        "AppSettings",
        "UserAccounts",
        "UserSessions",
        "LiveRooms",
        "RecordSessions",
        "RecordTasks",
        "RecordResults",
        "SystemLogEntries"
    ];

    private readonly LiveRecorderDbContext _dbContext;
    private readonly ILogger<SqliteToPostgresMigrationService> _logger;

    public SqliteToPostgresMigrationService(
        LiveRecorderDbContext dbContext,
        ILogger<SqliteToPostgresMigrationService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task<SqliteMigrationReport> MigrateAsync(
        string sqliteDbPath,
        CancellationToken cancellationToken = default)
    {
        SQLitePCL.Batteries_V2.Init();

        if (string.IsNullOrWhiteSpace(sqliteDbPath))
        {
            throw new ArgumentException("SQLite database path is required.", nameof(sqliteDbPath));
        }

        var fullPath = Path.GetFullPath(sqliteDbPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("SQLite database file was not found.", fullPath);
        }

        await EnsureTargetDatabaseIsEmptyAsync(cancellationToken);

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var sqliteConnection = CreateReadOnlySqliteConnection(fullPath);
            await sqliteConnection.OpenAsync(cancellationToken);

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            var postgresConnection = _dbContext.Database.GetDbConnection();
            if (postgresConnection.State != ConnectionState.Open)
            {
                await postgresConnection.OpenAsync(cancellationToken);
            }

            var targetTransaction = transaction.GetDbTransaction();
            var sourceCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var tableName in MigrationTableOrder)
            {
                sourceCounts[tableName] = tableName switch
                {
                    "AppSettings" => await ImportAppSettingsAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "UserAccounts" => await ImportUserAccountsAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "UserSessions" => await ImportUserSessionsAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "LiveRooms" => await ImportLiveRoomsAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "RecordSessions" => await ImportRecordSessionsAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "RecordTasks" => await ImportRecordTasksAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "RecordResults" => await ImportRecordResultsAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    "SystemLogEntries" => await ImportSystemLogEntriesAsync(sqliteConnection, postgresConnection, targetTransaction, cancellationToken),
                    _ => throw new InvalidOperationException($"Unsupported migration table: {tableName}")
                };
            }

            var targetCounts = await ReadTargetCountsAsync(cancellationToken);
            foreach (var tableName in MigrationTableOrder)
            {
                var sourceCount = sourceCounts[tableName];
                var targetCount = (int)targetCounts[tableName];
                if (sourceCount != targetCount)
                {
                    throw new InvalidOperationException(
                        $"Migration count mismatch for {tableName}. Source={sourceCount}; Target={targetCount}.");
                }
            }

            await transaction.CommitAsync(cancellationToken);
            _logger.LogInformation(
                "SQLite to PostgreSQL migration completed successfully. Source={SourcePath}; Tables={TableCount}",
                fullPath,
                sourceCounts.Count);

            return new SqliteMigrationReport(fullPath, sourceCounts, targetCounts);
        });
    }

    private async Task EnsureTargetDatabaseIsEmptyAsync(CancellationToken cancellationToken)
    {
        var counts = await ReadTargetCountsAsync(cancellationToken);
        var nonEmpty = counts.Where(static item => item.Value > 0).ToArray();
        if (nonEmpty.Length == 0)
        {
            return;
        }

        var detail = string.Join(", ", nonEmpty.Select(static item => $"{item.Key}={item.Value}"));
        throw new InvalidOperationException(
            $"The target PostgreSQL database is not empty. Refusing to import into a non-empty database. {detail}");
    }

    private async Task<Dictionary<string, long>> ReadTargetCountsAsync(CancellationToken cancellationToken)
    {
        return new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["AppSettings"] = await _dbContext.AppSettings.LongCountAsync(cancellationToken),
            ["UserAccounts"] = await _dbContext.UserAccounts.LongCountAsync(cancellationToken),
            ["UserSessions"] = await _dbContext.UserSessions.LongCountAsync(cancellationToken),
            ["LiveRooms"] = await _dbContext.LiveRooms.LongCountAsync(cancellationToken),
            ["RecordSessions"] = await _dbContext.RecordSessions.LongCountAsync(cancellationToken),
            ["RecordTasks"] = await _dbContext.RecordTasks.LongCountAsync(cancellationToken),
            ["RecordResults"] = await _dbContext.RecordResults.LongCountAsync(cancellationToken),
            ["SystemLogEntries"] = await _dbContext.SystemLogEntries.LongCountAsync(cancellationToken)
        };
    }

    private static SqliteConnection CreateReadOnlySqliteConnection(string sqliteDbPath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = sqliteDbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        return new SqliteConnection(builder.ToString());
    }

    private static async Task<int> ImportAppSettingsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT Id, Key, Value, UpdatedAt
            FROM AppSettings
            ORDER BY Key;
            """;
        const string insertSql = """
            INSERT INTO "AppSettings" ("Id", "Key", "Value", "UpdatedAt")
            VALUES (@Id, @Key, @Value, @UpdatedAt);
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                SetParameter(command, "@Id", GetGuid(reader, 0));
                SetParameter(command, "@Key", reader.GetString(1));
                SetParameter(command, "@Value", reader.IsDBNull(2) ? string.Empty : reader.GetString(2));
                SetParameter(command, "@UpdatedAt", GetDateTimeOffset(reader, 3));
            },
            cancellationToken);
    }

    private static async Task<int> ImportUserAccountsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT Id, Username, DisplayName, PasswordHash, IsActive, CreatedAt
            FROM UserAccounts
            ORDER BY Username;
            """;
        const string insertSql = """
            INSERT INTO "UserAccounts" ("Id", "Username", "DisplayName", "PasswordHash", "IsActive", "CreatedAt")
            VALUES (@Id, @Username, @DisplayName, @PasswordHash, @IsActive, @CreatedAt);
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                SetParameter(command, "@Id", GetGuid(reader, 0));
                SetParameter(command, "@Username", reader.GetString(1));
                SetParameter(command, "@DisplayName", reader.GetString(2));
                SetParameter(command, "@PasswordHash", reader.GetString(3));
                SetParameter(command, "@IsActive", GetBoolean(reader, 4));
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, 5));
            },
            cancellationToken);
    }

    private static async Task<int> ImportUserSessionsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT Id, UserAccountId, Token, ExpiresAt, CreatedAt, RevokedAt
            FROM UserSessions
            ORDER BY CreatedAt;
            """;
        const string insertSql = """
            INSERT INTO "UserSessions" ("Id", "UserAccountId", "Token", "ExpiresAt", "CreatedAt", "RevokedAt")
            VALUES (@Id, @UserAccountId, @Token, @ExpiresAt, @CreatedAt, @RevokedAt);
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                SetParameter(command, "@Id", GetGuid(reader, 0));
                SetParameter(command, "@UserAccountId", GetGuid(reader, 1));
                SetParameter(command, "@Token", reader.GetString(2));
                SetParameter(command, "@ExpiresAt", GetDateTimeOffset(reader, 3));
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, 4));
                SetParameter(command, "@RevokedAt", GetNullableDateTimeOffset(reader, 5));
            },
            cancellationToken);
    }

    private static async Task<int> ImportLiveRoomsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT
                Id, Platform, SourceUrl, RoomId, NormalizedUrl, Title, AnchorName, AnchorId, AvatarUrl, CoverUrl,
                Remark, IsPinned, Alias, IsPriority, PollingIntervalSecondsOverride,
                PreferredQualityOverride, OutputFormatOverride, SaveModeOverride, RecordingTemplateOverride,
                SegmentDurationMinutesOverride, EnableAutoReconnectOverride, ReconnectDelayMaxSecondsOverride,
                ReadWriteTimeoutMillisecondsOverride, EnableDanmakuRecordingOverride, DanmakuIncludeNonChatEventsOverride,
                DanmakuMinPollIntervalMillisecondsOverride, DanmakuRetryDelayMaxSecondsOverride,
                IsEnabled, HasSentLiveNotificationForCurrentSession, AvailabilityStatus,
                LastAutoStartDecisionCode, LastAutoStartDecisionSummary, LastAutoStartDecisionDetail, LastAutoStartDecisionAt,
                CreatedAt, UpdatedAt, LastCheckedAt, LastStartRecordingTriggeredAt
            FROM LiveRooms
            ORDER BY UpdatedAt DESC;
            """;
        const string insertSql = """
            INSERT INTO "LiveRooms" (
                "Id", "Platform", "SourceUrl", "RoomId", "NormalizedUrl", "Title", "AnchorName", "AnchorId", "AvatarUrl", "CoverUrl",
                "Remark", "IsPinned", "Alias", "IsPriority", "PollingIntervalSecondsOverride",
                "PreferredQualityOverride", "OutputFormatOverride", "SaveModeOverride", "RecordingTemplateOverride",
                "SegmentDurationMinutesOverride", "EnableAutoReconnectOverride", "ReconnectDelayMaxSecondsOverride",
                "ReadWriteTimeoutMillisecondsOverride", "EnableDanmakuRecordingOverride", "DanmakuIncludeNonChatEventsOverride",
                "DanmakuMinPollIntervalMillisecondsOverride", "DanmakuRetryDelayMaxSecondsOverride",
                "IsEnabled", "HasSentLiveNotificationForCurrentSession", "AvailabilityStatus",
                "LastAutoStartDecisionCode", "LastAutoStartDecisionSummary", "LastAutoStartDecisionDetail", "LastAutoStartDecisionAt",
                "CreatedAt", "UpdatedAt", "LastCheckedAt", "LastStartRecordingTriggeredAt"
            ) VALUES (
                @Id, @Platform, @SourceUrl, @RoomId, @NormalizedUrl, @Title, @AnchorName, @AnchorId, @AvatarUrl, @CoverUrl,
                @Remark, @IsPinned, @Alias, @IsPriority, @PollingIntervalSecondsOverride,
                @PreferredQualityOverride, @OutputFormatOverride, @SaveModeOverride, @RecordingTemplateOverride,
                @SegmentDurationMinutesOverride, @EnableAutoReconnectOverride, @ReconnectDelayMaxSecondsOverride,
                @ReadWriteTimeoutMillisecondsOverride, @EnableDanmakuRecordingOverride, @DanmakuIncludeNonChatEventsOverride,
                @DanmakuMinPollIntervalMillisecondsOverride, @DanmakuRetryDelayMaxSecondsOverride,
                @IsEnabled, @HasSentLiveNotificationForCurrentSession, @AvailabilityStatus,
                @LastAutoStartDecisionCode, @LastAutoStartDecisionSummary, @LastAutoStartDecisionDetail, @LastAutoStartDecisionAt,
                @CreatedAt, @UpdatedAt, @LastCheckedAt, @LastStartRecordingTriggeredAt
            );
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                var i = 0;
                SetParameter(command, "@Id", GetGuid(reader, i++));
                SetParameter(command, "@Platform", reader.GetInt32(i++));
                SetParameter(command, "@SourceUrl", reader.GetString(i++));
                SetParameter(command, "@RoomId", reader.GetString(i++));
                SetParameter(command, "@NormalizedUrl", reader.GetString(i++));
                SetParameter(command, "@Title", GetNullableString(reader, i++));
                SetParameter(command, "@AnchorName", GetNullableString(reader, i++));
                SetParameter(command, "@AnchorId", GetNullableString(reader, i++));
                SetParameter(command, "@AvatarUrl", GetNullableString(reader, i++));
                SetParameter(command, "@CoverUrl", GetNullableString(reader, i++));
                SetParameter(command, "@Remark", GetNullableString(reader, i++));
                SetParameter(command, "@IsPinned", GetBoolean(reader, i++));
                SetParameter(command, "@Alias", GetNullableString(reader, i++));
                SetParameter(command, "@IsPriority", GetBoolean(reader, i++));
                SetParameter(command, "@PollingIntervalSecondsOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@PreferredQualityOverride", GetNullableString(reader, i++));
                SetParameter(command, "@OutputFormatOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@SaveModeOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@RecordingTemplateOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@SegmentDurationMinutesOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@EnableAutoReconnectOverride", GetNullableBoolean(reader, i++));
                SetParameter(command, "@ReconnectDelayMaxSecondsOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@ReadWriteTimeoutMillisecondsOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@EnableDanmakuRecordingOverride", GetNullableBoolean(reader, i++));
                SetParameter(command, "@DanmakuIncludeNonChatEventsOverride", GetNullableBoolean(reader, i++));
                SetParameter(command, "@DanmakuMinPollIntervalMillisecondsOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@DanmakuRetryDelayMaxSecondsOverride", GetNullableInt32(reader, i++));
                SetParameter(command, "@IsEnabled", GetBoolean(reader, i++));
                SetParameter(command, "@HasSentLiveNotificationForCurrentSession", GetBoolean(reader, i++));
                SetParameter(command, "@AvailabilityStatus", reader.GetInt32(i++));
                SetParameter(command, "@LastAutoStartDecisionCode", GetNullableString(reader, i++));
                SetParameter(command, "@LastAutoStartDecisionSummary", GetNullableString(reader, i++));
                SetParameter(command, "@LastAutoStartDecisionDetail", GetNullableString(reader, i++));
                SetParameter(command, "@LastAutoStartDecisionAt", GetNullableDateTimeOffset(reader, i++));
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, i++));
                SetParameter(command, "@UpdatedAt", GetDateTimeOffset(reader, i++));
                SetParameter(command, "@LastCheckedAt", GetNullableDateTimeOffset(reader, i++));
                SetParameter(command, "@LastStartRecordingTriggeredAt", GetNullableDateTimeOffset(reader, i++));
            },
            cancellationToken);
    }

    private static async Task<int> ImportRecordSessionsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT
                Id, LiveRoomId, Status, PreferredQuality, OutputFormat, SaveMode, StreamUrl, OutputPathPattern,
                ActiveSegmentIndex, SegmentCount, RecorderProcessId, ErrorMessage, CreatedAt, UpdatedAt, StartedAt, EndedAt
            FROM RecordSessions
            ORDER BY CreatedAt;
            """;
        const string insertSql = """
            INSERT INTO "RecordSessions" (
                "Id", "LiveRoomId", "Status", "PreferredQuality", "OutputFormat", "SaveMode", "StreamUrl", "OutputPathPattern",
                "ActiveSegmentIndex", "SegmentCount", "RecorderProcessId", "ErrorMessage", "CreatedAt", "UpdatedAt", "StartedAt", "EndedAt"
            ) VALUES (
                @Id, @LiveRoomId, @Status, @PreferredQuality, @OutputFormat, @SaveMode, @StreamUrl, @OutputPathPattern,
                @ActiveSegmentIndex, @SegmentCount, @RecorderProcessId, @ErrorMessage, @CreatedAt, @UpdatedAt, @StartedAt, @EndedAt
            );
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                var i = 0;
                SetParameter(command, "@Id", GetGuid(reader, i++));
                SetParameter(command, "@LiveRoomId", GetGuid(reader, i++));
                SetParameter(command, "@Status", reader.GetInt32(i++));
                SetParameter(command, "@PreferredQuality", reader.GetString(i++));
                SetParameter(command, "@OutputFormat", reader.GetInt32(i++));
                SetParameter(command, "@SaveMode", reader.GetInt32(i++));
                SetParameter(command, "@StreamUrl", GetNullableString(reader, i++));
                SetParameter(command, "@OutputPathPattern", GetNullableString(reader, i++));
                SetParameter(command, "@ActiveSegmentIndex", reader.GetInt32(i++));
                SetParameter(command, "@SegmentCount", reader.GetInt32(i++));
                SetParameter(command, "@RecorderProcessId", GetNullableInt32(reader, i++));
                SetParameter(command, "@ErrorMessage", GetNullableString(reader, i++));
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, i++));
                SetParameter(command, "@UpdatedAt", GetDateTimeOffset(reader, i++));
                SetParameter(command, "@StartedAt", GetNullableDateTimeOffset(reader, i++));
                SetParameter(command, "@EndedAt", GetNullableDateTimeOffset(reader, i++));
            },
            cancellationToken);
    }

    private static async Task<int> ImportRecordTasksAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT
                Id, LiveRoomId, RecordSessionId, SegmentIndex, Status, PreferredQuality, OutputFormat, StreamUrl, OutputFilePath,
                RecorderProcessId, ErrorMessage, CreatedAt, UpdatedAt, StartedAt, EndedAt, DurationSeconds
            FROM RecordTasks
            ORDER BY CreatedAt;
            """;
        const string insertSql = """
            INSERT INTO "RecordTasks" (
                "Id", "LiveRoomId", "RecordSessionId", "SegmentIndex", "Status", "PreferredQuality", "OutputFormat", "StreamUrl", "OutputFilePath",
                "RecorderProcessId", "ErrorMessage", "CreatedAt", "UpdatedAt", "StartedAt", "EndedAt", "DurationSeconds"
            ) VALUES (
                @Id, @LiveRoomId, @RecordSessionId, @SegmentIndex, @Status, @PreferredQuality, @OutputFormat, @StreamUrl, @OutputFilePath,
                @RecorderProcessId, @ErrorMessage, @CreatedAt, @UpdatedAt, @StartedAt, @EndedAt, @DurationSeconds
            );
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                var i = 0;
                var recordSessionId = GetNullableGuid(reader, i + 2)
                    ?? throw new InvalidOperationException("RecordTasks contains rows without RecordSessionId. Please repair the SQLite database before migration.");

                SetParameter(command, "@Id", GetGuid(reader, i++));
                SetParameter(command, "@LiveRoomId", GetGuid(reader, i++));
                SetParameter(command, "@RecordSessionId", recordSessionId);
                i++;
                SetParameter(command, "@SegmentIndex", reader.GetInt32(i++));
                SetParameter(command, "@Status", reader.GetInt32(i++));
                SetParameter(command, "@PreferredQuality", reader.GetString(i++));
                SetParameter(command, "@OutputFormat", reader.GetInt32(i++));
                SetParameter(command, "@StreamUrl", GetNullableString(reader, i++));
                SetParameter(command, "@OutputFilePath", GetNullableString(reader, i++));
                SetParameter(command, "@RecorderProcessId", GetNullableInt32(reader, i++));
                SetParameter(command, "@ErrorMessage", GetNullableString(reader, i++));
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, i++));
                SetParameter(command, "@UpdatedAt", GetDateTimeOffset(reader, i++));
                SetParameter(command, "@StartedAt", GetNullableDateTimeOffset(reader, i++));
                SetParameter(command, "@EndedAt", GetNullableDateTimeOffset(reader, i++));
                SetParameter(command, "@DurationSeconds", GetNullableDouble(reader, i++));
            },
            cancellationToken);
    }

    private static async Task<int> ImportRecordResultsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT
                Id, RecordTaskId, FilePath, FileSizeBytes, DurationSeconds, DanmakuFilePath, DanmakuMessageCount, FinalStatus,
                ErrorMessage, UploadStatus, LastUploadProvider, RemoteVideoPath, RemoteDanmakuPath, LastUploadedAt,
                UploadErrorMessage, DeletedLocalFilesAfterUpload, CreatedAt
            FROM RecordResults
            ORDER BY CreatedAt;
            """;
        const string insertSql = """
            INSERT INTO "RecordResults" (
                "Id", "RecordTaskId", "FilePath", "FileSizeBytes", "DurationSeconds", "DanmakuFilePath", "DanmakuMessageCount", "FinalStatus",
                "ErrorMessage", "UploadStatus", "LastUploadProvider", "RemoteVideoPath", "RemoteDanmakuPath", "LastUploadedAt",
                "UploadErrorMessage", "DeletedLocalFilesAfterUpload", "CreatedAt"
            ) VALUES (
                @Id, @RecordTaskId, @FilePath, @FileSizeBytes, @DurationSeconds, @DanmakuFilePath, @DanmakuMessageCount, @FinalStatus,
                @ErrorMessage, @UploadStatus, @LastUploadProvider, @RemoteVideoPath, @RemoteDanmakuPath, @LastUploadedAt,
                @UploadErrorMessage, @DeletedLocalFilesAfterUpload, @CreatedAt
            );
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                var i = 0;
                SetParameter(command, "@Id", GetGuid(reader, i++));
                SetParameter(command, "@RecordTaskId", GetGuid(reader, i++));
                SetParameter(command, "@FilePath", reader.GetString(i++));
                SetParameter(command, "@FileSizeBytes", GetNullableInt64(reader, i++));
                SetParameter(command, "@DurationSeconds", GetNullableDouble(reader, i++));
                SetParameter(command, "@DanmakuFilePath", GetNullableString(reader, i++));
                SetParameter(command, "@DanmakuMessageCount", reader.GetInt32(i++));
                SetParameter(command, "@FinalStatus", reader.GetInt32(i++));
                SetParameter(command, "@ErrorMessage", GetNullableString(reader, i++));
                SetParameter(command, "@UploadStatus", GetNullableInt32(reader, i++) ?? 0);
                SetParameter(command, "@LastUploadProvider", GetNullableString(reader, i++));
                SetParameter(command, "@RemoteVideoPath", GetNullableString(reader, i++));
                SetParameter(command, "@RemoteDanmakuPath", GetNullableString(reader, i++));
                SetParameter(command, "@LastUploadedAt", GetNullableDateTimeOffset(reader, i++));
                SetParameter(command, "@UploadErrorMessage", GetNullableString(reader, i++));
                SetParameter(command, "@DeletedLocalFilesAfterUpload", GetNullableBoolean(reader, i++) ?? false);
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, i++));
            },
            cancellationToken);
    }

    private static async Task<int> ImportSystemLogEntriesAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT Id, Level, Category, Message, Detail, LiveRoomId, RecordSessionId, RecordTaskId, CreatedAt
            FROM SystemLogEntries
            ORDER BY CreatedAt;
            """;
        const string insertSql = """
            INSERT INTO "SystemLogEntries" (
                "Id", "Level", "Category", "Message", "Detail", "LiveRoomId", "RecordSessionId", "RecordTaskId", "CreatedAt"
            ) VALUES (
                @Id, @Level, @Category, @Message, @Detail, @LiveRoomId, @RecordSessionId, @RecordTaskId, @CreatedAt
            );
            """;

        return await CopyRowsAsync(
            source,
            target,
            transaction,
            selectSql,
            insertSql,
            static (reader, command) =>
            {
                var i = 0;
                SetParameter(command, "@Id", GetGuid(reader, i++));
                SetParameter(command, "@Level", reader.GetInt32(i++));
                SetParameter(command, "@Category", reader.GetString(i++));
                SetParameter(command, "@Message", reader.GetString(i++));
                SetParameter(command, "@Detail", GetNullableString(reader, i++));
                SetParameter(command, "@LiveRoomId", GetNullableGuid(reader, i++));
                SetParameter(command, "@RecordSessionId", GetNullableGuid(reader, i++));
                SetParameter(command, "@RecordTaskId", GetNullableGuid(reader, i++));
                SetParameter(command, "@CreatedAt", GetDateTimeOffset(reader, i++));
            },
            cancellationToken);
    }

    private static async Task<int> CopyRowsAsync(
        SqliteConnection source,
        DbConnection target,
        DbTransaction transaction,
        string selectSql,
        string insertSql,
        Action<SqliteDataReader, DbCommand> bindValues,
        CancellationToken cancellationToken)
    {
        await using var selectCommand = source.CreateCommand();
        selectCommand.CommandText = selectSql;

        await using var reader = await selectCommand.ExecuteReaderAsync(cancellationToken);
        await using var insertCommand = target.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = insertSql;

        var count = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            insertCommand.Parameters.Clear();
            bindValues(reader, insertCommand);
            await insertCommand.ExecuteNonQueryAsync(cancellationToken);
            count++;
        }

        return count;
    }

    private static void SetParameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static Guid GetGuid(SqliteDataReader reader, int index) =>
        Guid.Parse(reader.GetString(index));

    private static Guid? GetNullableGuid(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : Guid.Parse(reader.GetString(index));

    private static string? GetNullableString(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetString(index);

    private static DateTimeOffset GetDateTimeOffset(SqliteDataReader reader, int index) =>
        DateTimeOffset.Parse(reader.GetString(index), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? GetNullableDateTimeOffset(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index)
            ? null
            : DateTimeOffset.Parse(reader.GetString(index), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static bool GetBoolean(SqliteDataReader reader, int index) =>
        reader.GetInt64(index) != 0;

    private static bool? GetNullableBoolean(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetInt64(index) != 0;

    private static int? GetNullableInt32(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetInt32(index);

    private static long? GetNullableInt64(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetInt64(index);

    private static double? GetNullableDouble(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetDouble(index);
}

public sealed record SqliteMigrationReport(
    string SourcePath,
    IReadOnlyDictionary<string, int> SourceCounts,
    IReadOnlyDictionary<string, long> TargetCounts);
