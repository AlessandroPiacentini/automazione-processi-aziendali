using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase12_ForbiddenPhrase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ForbiddenPhrases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    VerticalId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Phrase = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    AddedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeactivatedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    DeactivatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DeactivationReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForbiddenPhrases", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ForbiddenPhrases_IsActive",
                table: "ForbiddenPhrases",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_ForbiddenPhrases_VerticalId",
                table: "ForbiddenPhrases",
                column: "VerticalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ForbiddenPhrases");
        }
    }
}
