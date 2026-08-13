using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LiveRecorderDbContext))]
[Migration("20260813214000_AddUploadReplacementCleanup")]
public sealed class AddUploadReplacementCleanup : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("CleanupErrorMessage", "RecordUploadJobs", type: "character varying(4096)", maxLength: 4096, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("NextCleanupAttemptAt", "RecordUploadJobs", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>("PendingCleanupDanmakuPath", "RecordUploadJobs", type: "character varying(2048)", maxLength: 2048, nullable: true);
        migrationBuilder.AddColumn<string>("PendingCleanupVideoPath", "RecordUploadJobs", type: "character varying(2048)", maxLength: 2048, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("CleanupErrorMessage", "RecordUploadJobs");
        migrationBuilder.DropColumn("NextCleanupAttemptAt", "RecordUploadJobs");
        migrationBuilder.DropColumn("PendingCleanupDanmakuPath", "RecordUploadJobs");
        migrationBuilder.DropColumn("PendingCleanupVideoPath", "RecordUploadJobs");
    }
}
