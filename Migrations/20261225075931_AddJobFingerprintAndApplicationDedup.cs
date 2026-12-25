using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mail_automation.Migrations
{
    /// <inheritdoc />
    public partial class AddJobFingerprintAndApplicationDedup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDuplicate",
                table: "JobApplications",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "JobFingerprint",
                table: "DiscoveredJobs",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_UserId_DiscoveredJobId",
                table: "JobApplications",
                columns: new[] { "UserId", "DiscoveredJobId" },
                unique: true,
                filter: "[Status] != 'Cancelled'");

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
                name: "IX_JobApplications_UserId_DiscoveredJobId",
                table: "JobApplications");

            migrationBuilder.DropIndex(
                name: "IX_DiscoveredJobs_UserId_JobFingerprint",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "IsDuplicate",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "JobFingerprint",
                table: "DiscoveredJobs");
        }
    }
}
