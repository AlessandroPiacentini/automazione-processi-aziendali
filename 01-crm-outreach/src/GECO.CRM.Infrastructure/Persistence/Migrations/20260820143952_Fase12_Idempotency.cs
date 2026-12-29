using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase12_Idempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "SendJobs",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "AgentRuns",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SendJobs_IdempotencyKey",
                table: "SendJobs",
                column: "IdempotencyKey",
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_IdempotencyKey",
                table: "AgentRuns",
                column: "IdempotencyKey",
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SendJobs_IdempotencyKey",
                table: "SendJobs");

            migrationBuilder.DropIndex(
                name: "IX_AgentRuns_IdempotencyKey",
                table: "AgentRuns");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "AgentRuns");
        }
    }
}
