using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase13_DomainEmailPattern : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DomainEmailPatterns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Domain = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    Pattern = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    ConfirmedSamples = table.Column<int>(type: "INTEGER", nullable: false),
                    Confidence = table.Column<double>(type: "REAL", nullable: false),
                    LastUpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DomainEmailPatterns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DomainEmailPatterns_Domain",
                table: "DomainEmailPatterns",
                column: "Domain",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DomainEmailPatterns");
        }
    }
}
