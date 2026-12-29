using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase11_Prediction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Predictions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DecisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PredictionType = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    PredictedValue = table.Column<double>(type: "REAL", nullable: false),
                    PredictedOutcome = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    HorizonAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ActualOutcome = table.Column<bool>(type: "INTEGER", nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    BrierScore = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Predictions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Predictions_AgentDecisions_DecisionId",
                        column: x => x.DecisionId,
                        principalTable: "AgentDecisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Predictions_DecisionId",
                table: "Predictions",
                column: "DecisionId");

            migrationBuilder.CreateIndex(
                name: "IX_Predictions_HorizonAt_ActualOutcome",
                table: "Predictions",
                columns: new[] { "HorizonAt", "ActualOutcome" });

            migrationBuilder.CreateIndex(
                name: "IX_Predictions_PredictionType_ResolvedAt",
                table: "Predictions",
                columns: new[] { "PredictionType", "ResolvedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Predictions");
        }
    }
}
