using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LiveRecorderDbContext))]
[Migration("20260803120000_AddRecordingIdempotency")]
public sealed class AddRecordingIdempotency : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            WITH ranked AS (
                SELECT "Id", ROW_NUMBER() OVER (
                    PARTITION BY "RecordSessionId"
                    ORDER BY "SegmentIndex", "CreatedAt", "Id") AS "NewSegmentIndex"
                FROM "RecordTasks"
            )
            UPDATE "RecordTasks" AS task
            SET "SegmentIndex" = ranked."NewSegmentIndex"
            FROM ranked
            WHERE task."Id" = ranked."Id";

            UPDATE "RecordSessions" AS session
            SET "SegmentCount" = counts."SegmentCount",
                "ActiveSegmentIndex" = LEAST(session."ActiveSegmentIndex", counts."SegmentCount")
            FROM (
                SELECT "RecordSessionId", COUNT(*)::integer AS "SegmentCount"
                FROM "RecordTasks"
                GROUP BY "RecordSessionId"
            ) AS counts
            WHERE session."Id" = counts."RecordSessionId";

            WITH duplicate_active AS (
                SELECT "Id", ROW_NUMBER() OVER (
                    PARTITION BY "LiveRoomId"
                    ORDER BY "CreatedAt" DESC, "Id" DESC) AS "Rank"
                FROM "RecordSessions"
                WHERE "Status" IN (0, 1, 2, 3)
            )
            UPDATE "RecordSessions" AS session
            SET "Status" = 6,
                "EndedAt" = COALESCE(session."EndedAt", NOW()),
                "RecorderProcessId" = NULL,
                "ErrorMessage" = 'Duplicate active reservation reconciled during the 1.2.5 upgrade.',
                "UpdatedAt" = NOW()
            FROM duplicate_active
            WHERE session."Id" = duplicate_active."Id" AND duplicate_active."Rank" > 1;
            """);

        migrationBuilder.DropIndex(
            name: "IX_RecordSessions_LiveRoomId",
            table: "RecordSessions");

        migrationBuilder.CreateIndex(
            name: "IX_RecordSessions_LiveRoomId",
            table: "RecordSessions",
            column: "LiveRoomId",
            unique: true,
            filter: "\"Status\" IN (0, 1, 2, 3)");

        migrationBuilder.DropIndex(
            name: "IX_RecordTasks_RecordSessionId_SegmentIndex",
            table: "RecordTasks");

        migrationBuilder.CreateIndex(
            name: "IX_RecordTasks_RecordSessionId_SegmentIndex",
            table: "RecordTasks",
            columns: new[] { "RecordSessionId", "SegmentIndex" },
            unique: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LastProgressAt",
            table: "RecordUploadJobs",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TransferTargetPath",
            table: "RecordUploadJobs",
            type: "character varying(2048)",
            maxLength: 2048,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "RecordCompletionDispatches",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RecordTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                ScriptDispatched = table.Column<bool>(type: "boolean", nullable: false),
                UploadDispatched = table.Column<bool>(type: "boolean", nullable: false),
                AttemptCount = table.Column<int>(type: "integer", nullable: false),
                LastError = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecordCompletionDispatches", x => x.Id);
                table.ForeignKey(
                    name: "FK_RecordCompletionDispatches_RecordTasks_RecordTaskId",
                    column: x => x.RecordTaskId,
                    principalTable: "RecordTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RecordCompletionDispatches_CompletedAt_NextAttemptAt_CreatedAt",
            table: "RecordCompletionDispatches",
            columns: new[] { "CompletedAt", "NextAttemptAt", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_RecordCompletionDispatches_RecordTaskId",
            table: "RecordCompletionDispatches",
            column: "RecordTaskId",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "LastProgressAt", table: "RecordUploadJobs");
        migrationBuilder.DropColumn(name: "TransferTargetPath", table: "RecordUploadJobs");
        migrationBuilder.DropTable(name: "RecordCompletionDispatches");

        migrationBuilder.DropIndex(
            name: "IX_RecordSessions_LiveRoomId",
            table: "RecordSessions");

        migrationBuilder.CreateIndex(
            name: "IX_RecordSessions_LiveRoomId",
            table: "RecordSessions",
            column: "LiveRoomId");

        migrationBuilder.DropIndex(
            name: "IX_RecordTasks_RecordSessionId_SegmentIndex",
            table: "RecordTasks");

        migrationBuilder.CreateIndex(
            name: "IX_RecordTasks_RecordSessionId_SegmentIndex",
            table: "RecordTasks",
            columns: new[] { "RecordSessionId", "SegmentIndex" });
    }
}
