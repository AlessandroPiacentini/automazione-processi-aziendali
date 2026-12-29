using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase11_ActivityDecisionLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DecisionId",
                table: "SendJobs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DecisionId",
                table: "Activities",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlaybookVersion",
                table: "Activities",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TemplateVersionId",
                table: "Activities",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SendJobs_DecisionId",
                table: "SendJobs",
                column: "DecisionId");

            migrationBuilder.CreateIndex(
                name: "IX_Activities_DecisionId",
                table: "Activities",
                column: "DecisionId");

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_AgentDecisions_DecisionId",
                table: "Activities",
                column: "DecisionId",
                principalTable: "AgentDecisions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_SendJobs_AgentDecisions_DecisionId",
                table: "SendJobs",
                column: "DecisionId",
                principalTable: "AgentDecisions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Activities_AgentDecisions_DecisionId",
                table: "Activities");

            migrationBuilder.DropForeignKey(
                name: "FK_SendJobs_AgentDecisions_DecisionId",
                table: "SendJobs");

            migrationBuilder.DropIndex(
                name: "IX_SendJobs_DecisionId",
                table: "SendJobs");

            migrationBuilder.DropIndex(
                name: "IX_Activities_DecisionId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "DecisionId",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "DecisionId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "PlaybookVersion",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "TemplateVersionId",
                table: "Activities");
        }
    }
}
