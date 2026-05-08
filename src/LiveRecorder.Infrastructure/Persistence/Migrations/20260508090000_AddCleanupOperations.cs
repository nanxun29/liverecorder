using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiveRecorder.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCleanupOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CleanupOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    DeleteFiles = table.Column<bool>(type: "boolean", nullable: false),
                    FiltersJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TotalSessionCount = table.Column<int>(type: "integer", nullable: false),
                    ProcessedSessionCount = table.Column<int>(type: "integer", nullable: false),
                    DeletedSessionCount = table.Column<int>(type: "integer", nullable: false),
                    DeletedTaskCount = table.Column<int>(type: "integer", nullable: false),
                    DeletedResultCount = table.Column<int>(type: "integer", nullable: false),
                    DeletedLogCount = table.Column<int>(type: "integer", nullable: false),
                    DeletedFileCount = table.Column<int>(type: "integer", nullable: false),
                    DeletedDanmakuFileCount = table.Column<int>(type: "integer", nullable: false),
                    WarningsJson = table.Column<string>(type: "text", nullable: false),
                    ErrorMessage = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CleanupOperations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CleanupOperations_Status_CreatedAt",
                table: "CleanupOperations",
                columns: new[] { "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CleanupOperations");
        }
    }
}
