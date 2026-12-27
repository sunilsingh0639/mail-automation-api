using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mail_automation.Migrations
{
    /// <inheritdoc />
    public partial class AddJobProviderDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobSourceConnections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    ProviderKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AuthenticationMethod = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AccountLabel = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    EncryptedConfiguration = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LastSyncDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSourceConnections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProviderSyncLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    ProviderKey = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    JobsDiscovered = table.Column<int>(type: "int", nullable: false),
                    HiringPostsDiscovered = table.Column<int>(type: "int", nullable: false),
                    DuplicateRecordsSkipped = table.Column<int>(type: "int", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    StartedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedDate = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderSyncLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobSourceConnections_UserId_IsEnabled",
                table: "JobSourceConnections",
                columns: new[] { "UserId", "IsEnabled" });

            migrationBuilder.CreateIndex(
                name: "IX_JobSourceConnections_UserId_ProviderKey",
                table: "JobSourceConnections",
                columns: new[] { "UserId", "ProviderKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderSyncLogs_UserId_StartedDate",
                table: "ProviderSyncLogs",
                columns: new[] { "UserId", "StartedDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobSourceConnections");

            migrationBuilder.DropTable(
                name: "ProviderSyncLogs");
        }
    }
}
