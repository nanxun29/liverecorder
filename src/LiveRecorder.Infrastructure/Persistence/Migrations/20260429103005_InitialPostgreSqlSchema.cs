using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPostgreSqlSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Value = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LiveRooms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Platform = table.Column<int>(type: "integer", nullable: false),
                    SourceUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    RoomId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    NormalizedUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    AnchorName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AnchorId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AvatarUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    CoverUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Remark = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    IsPinned = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    Alias = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    IsPriority = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    PollingIntervalSecondsOverride = table.Column<int>(type: "integer", nullable: true),
                    PreferredQualityOverride = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    OutputFormatOverride = table.Column<int>(type: "integer", nullable: true),
                    SaveModeOverride = table.Column<int>(type: "integer", nullable: true),
                    RecordingTemplateOverride = table.Column<int>(type: "integer", nullable: true),
                    SegmentDurationMinutesOverride = table.Column<int>(type: "integer", nullable: true),
                    EnableAutoReconnectOverride = table.Column<bool>(type: "boolean", nullable: true),
                    ReconnectDelayMaxSecondsOverride = table.Column<int>(type: "integer", nullable: true),
                    ReadWriteTimeoutMillisecondsOverride = table.Column<int>(type: "integer", nullable: true),
                    EnableDanmakuRecordingOverride = table.Column<bool>(type: "boolean", nullable: true),
                    DanmakuIncludeNonChatEventsOverride = table.Column<bool>(type: "boolean", nullable: true),
                    DanmakuMinPollIntervalMillisecondsOverride = table.Column<int>(type: "integer", nullable: true),
                    DanmakuRetryDelayMaxSecondsOverride = table.Column<int>(type: "integer", nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    HasSentLiveNotificationForCurrentSession = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    AvailabilityStatus = table.Column<int>(type: "integer", nullable: false),
                    LastAutoStartDecisionCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastAutoStartDecisionSummary = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    LastAutoStartDecisionDetail = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    LastAutoStartDecisionAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastStartRecordingTriggeredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LiveRooms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SystemLogEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Category = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Message = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Detail = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    LiveRoomId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordSessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordTaskId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemLogEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Username = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RecordSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LiveRoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PreferredQuality = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OutputFormat = table.Column<int>(type: "integer", nullable: false),
                    SaveMode = table.Column<int>(type: "integer", nullable: false),
                    StreamUrl = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    OutputPathPattern = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    ActiveSegmentIndex = table.Column<int>(type: "integer", nullable: false),
                    SegmentCount = table.Column<int>(type: "integer", nullable: false),
                    RecorderProcessId = table.Column<int>(type: "integer", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecordSessions_LiveRooms_LiveRoomId",
                        column: x => x.LiveRoomId,
                        principalTable: "LiveRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Token = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserSessions_UserAccounts_UserAccountId",
                        column: x => x.UserAccountId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecordTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LiveRoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SegmentIndex = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PreferredQuality = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OutputFormat = table.Column<int>(type: "integer", nullable: false),
                    StreamUrl = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    OutputFilePath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    RecorderProcessId = table.Column<int>(type: "integer", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DurationSeconds = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordTasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecordTasks_LiveRooms_LiveRoomId",
                        column: x => x.LiveRoomId,
                        principalTable: "LiveRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RecordTasks_RecordSessions_RecordSessionId",
                        column: x => x.RecordSessionId,
                        principalTable: "RecordSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecordResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    FilePath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    DurationSeconds = table.Column<double>(type: "double precision", nullable: true),
                    DanmakuFilePath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    DanmakuMessageCount = table.Column<int>(type: "integer", nullable: false),
                    FinalStatus = table.Column<int>(type: "integer", nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    UploadStatus = table.Column<int>(type: "integer", nullable: false),
                    LastUploadProvider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    RemoteVideoPath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    RemoteDanmakuPath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    LastUploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UploadErrorMessage = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    DeletedLocalFilesAfterUpload = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecordResults_RecordTasks_RecordTaskId",
                        column: x => x.RecordTaskId,
                        principalTable: "RecordTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppSettings_Key",
                table: "AppSettings",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LiveRooms_Platform_RoomId",
                table: "LiveRooms",
                columns: new[] { "Platform", "RoomId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordResults_RecordTaskId",
                table: "RecordResults",
                column: "RecordTaskId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordSessions_LiveRoomId",
                table: "RecordSessions",
                column: "LiveRoomId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordTasks_LiveRoomId",
                table: "RecordTasks",
                column: "LiveRoomId");

            migrationBuilder.CreateIndex(
                name: "IX_RecordTasks_RecordSessionId_SegmentIndex",
                table: "RecordTasks",
                columns: new[] { "RecordSessionId", "SegmentIndex" });

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogEntries_CreatedAt",
                table: "SystemLogEntries",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogEntries_RecordSessionId",
                table: "SystemLogEntries",
                column: "RecordSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_UserAccounts_Username",
                table: "UserAccounts",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_Token",
                table: "UserSessions",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_UserAccountId",
                table: "UserSessions",
                column: "UserAccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "RecordResults");

            migrationBuilder.DropTable(
                name: "SystemLogEntries");

            migrationBuilder.DropTable(
                name: "UserSessions");

            migrationBuilder.DropTable(
                name: "RecordTasks");

            migrationBuilder.DropTable(
                name: "UserAccounts");

            migrationBuilder.DropTable(
                name: "RecordSessions");

            migrationBuilder.DropTable(
                name: "LiveRooms");
        }
    }
}
