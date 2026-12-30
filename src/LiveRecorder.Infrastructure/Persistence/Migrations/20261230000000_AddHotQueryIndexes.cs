using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHotQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_RecordTasks_CreatedAt",
                table: "RecordTasks",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RecordTasks_Status",
                table: "RecordTasks",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_RecordSessions_CreatedAt",
                table: "RecordSessions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RecordSessions_StartedAt",
                table: "RecordSessions",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RecordSessions_Status",
                table: "RecordSessions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_RecordResults_CreatedAt",
                table: "RecordResults",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RecordResults_UploadStatus",
                table: "RecordResults",
                column: "UploadStatus");

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogEntries_RecordTaskId",
                table: "SystemLogEntries",
                column: "RecordTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogEntries_LiveRoomId",
                table: "SystemLogEntries",
                column: "LiveRoomId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogEntries_Level_CreatedAt",
                table: "SystemLogEntries",
                columns: new[] { "Level", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogEntries_Category_Message_CreatedAt",
                table: "SystemLogEntries",
                columns: new[] { "Category", "Message", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RecordTasks_CreatedAt",
                table: "RecordTasks");

            migrationBuilder.DropIndex(
                name: "IX_RecordTasks_Status",
                table: "RecordTasks");

            migrationBuilder.DropIndex(
                name: "IX_RecordSessions_CreatedAt",
                table: "RecordSessions");

            migrationBuilder.DropIndex(
                name: "IX_RecordSessions_StartedAt",
                table: "RecordSessions");

            migrationBuilder.DropIndex(
                name: "IX_RecordSessions_Status",
                table: "RecordSessions");

            migrationBuilder.DropIndex(
                name: "IX_RecordResults_CreatedAt",
                table: "RecordResults");

            migrationBuilder.DropIndex(
                name: "IX_RecordResults_UploadStatus",
                table: "RecordResults");

            migrationBuilder.DropIndex(
                name: "IX_SystemLogEntries_RecordTaskId",
                table: "SystemLogEntries");

            migrationBuilder.DropIndex(
                name: "IX_SystemLogEntries_LiveRoomId",
                table: "SystemLogEntries");

            migrationBuilder.DropIndex(
                name: "IX_SystemLogEntries_Level_CreatedAt",
                table: "SystemLogEntries");

            migrationBuilder.DropIndex(
                name: "IX_SystemLogEntries_Category_Message_CreatedAt",
                table: "SystemLogEntries");
        }
    }
}
