using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LiveRecorderDbContext))]
[Migration("20260805143000_AddMergedArtifactTracking")]
public sealed class AddMergedArtifactTracking : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsHiddenArtifactSource",
            table: "RecordTasks",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "MergedIntoRecordTaskId",
            table: "RecordTasks",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecordTasks_MergedIntoRecordTaskId",
            table: "RecordTasks",
            column: "MergedIntoRecordTaskId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_RecordTasks_MergedIntoRecordTaskId", table: "RecordTasks");
        migrationBuilder.DropColumn(name: "IsHiddenArtifactSource", table: "RecordTasks");
        migrationBuilder.DropColumn(name: "MergedIntoRecordTaskId", table: "RecordTasks");
    }
}
