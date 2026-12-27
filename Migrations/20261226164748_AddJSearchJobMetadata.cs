using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mail_automation.Migrations
{
    /// <inheritdoc />
    public partial class AddJSearchJobMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CountryCode",
                table: "JobPreferences",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "in");

            migrationBuilder.AddColumn<string>(
                name: "City",
                table: "DiscoveredJobs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompanyLogo",
                table: "DiscoveredJobs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Country",
                table: "DiscoveredJobs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalJobId",
                table: "DiscoveredJobs",
                type: "nvarchar(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsRemote",
                table: "DiscoveredJobs",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedDate",
                table: "DiscoveredJobs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Publisher",
                table: "DiscoveredJobs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceProvider",
                table: "DiscoveredJobs",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveredJobs_UserId_SourceProvider",
                table: "DiscoveredJobs",
                columns: new[] { "UserId", "SourceProvider" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DiscoveredJobs_UserId_SourceProvider",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "CountryCode",
                table: "JobPreferences");

            migrationBuilder.DropColumn(
                name: "City",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "CompanyLogo",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "Country",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "ExternalJobId",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "IsRemote",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "PublishedDate",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "Publisher",
                table: "DiscoveredJobs");

            migrationBuilder.DropColumn(
                name: "SourceProvider",
                table: "DiscoveredJobs");
        }
    }
}
