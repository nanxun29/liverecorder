using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOpenListUploadJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RecordUploadJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderEndpoint = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    SourceVideoPath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    TargetVideoPath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    VideoSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    SourceDanmakuPath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    TargetDanmakuPath = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    DanmakuSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    DeleteLocalFilesAfterUpload = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CurrentArtifact = table.Column<int>(type: "integer", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    ProgressPercent = table.Column<double>(type: "double precision", nullable: false),
                    ExternalTaskId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ExternalTaskType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ExternalTaskStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    VerificationStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordUploadJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecordUploadJobs_RecordTasks_RecordTaskId",
                        column: x => x.RecordTaskId,
                        principalTable: "RecordTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUploadJobs_RecordTaskId",
                table: "RecordUploadJobs",
                column: "RecordTaskId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordUploadJobs_Status_NextAttemptAt_RequestedAt",
                table: "RecordUploadJobs",
                columns: new[] { "Status", "NextAttemptAt", "RequestedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecordUploadJobs");
        }
    }
}
