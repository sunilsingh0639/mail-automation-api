using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mail_automation.Migrations
{
    /// <inheritdoc />
    public partial class AllowDistinctExternalIdsWithSameFingerprint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DiscoveredJobs_UserId_JobFingerprint",
                table: "DiscoveredJobs");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveredJobs_UserId_JobFingerprint",
                table: "DiscoveredJobs",
                columns: new[] { "UserId", "JobFingerprint" },
                filter: "[JobFingerprint] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DiscoveredJobs_UserId_JobFingerprint",
                table: "DiscoveredJobs");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveredJobs_UserId_JobFingerprint",
                table: "DiscoveredJobs",
                columns: new[] { "UserId", "JobFingerprint" },
                unique: true,
                filter: "[JobFingerprint] IS NOT NULL");
        }
    }
}
