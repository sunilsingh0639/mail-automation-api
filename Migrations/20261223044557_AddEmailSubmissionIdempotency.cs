using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mail_automation.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailSubmissionIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "EmailBatches",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                table: "EmailBatches",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnknownCount",
                table: "EmailBatches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_EmailBatches_UserId_IdempotencyKey",
                table: "EmailBatches",
                columns: new[] { "UserId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EmailBatches_UserId_IdempotencyKey",
                table: "EmailBatches");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "EmailBatches");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                table: "EmailBatches");

            migrationBuilder.DropColumn(
                name: "UnknownCount",
                table: "EmailBatches");
        }
    }
}
