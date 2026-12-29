using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase11_AuditTrail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    RunType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Role = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    VerticalId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PlaybookVersion = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    TriggeredBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Error = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    ItemsProcessed = table.Column<int>(type: "INTEGER", nullable: false),
                    DecisionsCount = table.Column<int>(type: "INTEGER", nullable: false),
                    EscalationsCount = table.Column<int>(type: "INTEGER", nullable: false),
                    EstimatedCostUnits = table.Column<double>(type: "REAL", nullable: false),
                    SummaryText = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    RunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SequenceNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    DecisionType = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Target = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Chosen = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    SupersedesDecisionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Reasoning = table.Column<string>(type: "TEXT", nullable: false),
                    AlternativesJson = table.Column<string>(type: "TEXT", nullable: true),
                    SourcesJson = table.Column<string>(type: "TEXT", nullable: true),
                    Confidence = table.Column<double>(type: "REAL", nullable: false),
                    Assumptions = table.Column<string>(type: "TEXT", nullable: true),
                    PlaybookVersion = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    PromptVersion = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    TemplateVersionId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ModelId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    InputHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    StateBeforeHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    StateAfterHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrevHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Timestamp = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgentDecisions_AgentRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AgentRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentDecisions_PrevHash",
                table: "AgentDecisions",
                column: "PrevHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentDecisions_RunId_SequenceNumber",
                table: "AgentDecisions",
                columns: new[] { "RunId", "SequenceNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentDecisions_Target",
                table: "AgentDecisions",
                column: "Target");

            migrationBuilder.CreateIndex(
                name: "IX_AgentDecisions_Timestamp",
                table: "AgentDecisions",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_RunType",
                table: "AgentRuns",
                column: "RunType");

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_Status",
                table: "AgentRuns",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_VerticalId",
                table: "AgentRuns",
                column: "VerticalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentDecisions");

            migrationBuilder.DropTable(
                name: "AgentRuns");
        }
    }
}
