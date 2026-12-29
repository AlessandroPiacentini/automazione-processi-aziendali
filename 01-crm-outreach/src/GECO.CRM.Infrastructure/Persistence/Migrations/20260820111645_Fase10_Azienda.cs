using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase10_Azienda : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AziendaId",
                table: "Contacts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastTouchedAt",
                table: "Contacts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PriorityScore",
                table: "Contacts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "VerticalId",
                table: "Contacts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Aziende",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    VerticalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    NameNormalized = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    PartitaIva = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    Website = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    EmailDomain = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    City = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Province = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true),
                    Employees = table.Column<int>(type: "INTEGER", nullable: true),
                    Revenue = table.Column<decimal>(type: "TEXT", nullable: true),
                    FitScore = table.Column<int>(type: "INTEGER", nullable: false),
                    FitReason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    DiscardReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    SourceName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Aziende", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Aziende_Verticals_VerticalId",
                        column: x => x.VerticalId,
                        principalTable: "Verticals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_AziendaId",
                table: "Contacts",
                column: "AziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_VerticalId",
                table: "Contacts",
                column: "VerticalId");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_EmailDomain",
                table: "Aziende",
                column: "EmailDomain");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_FitScore",
                table: "Aziende",
                column: "FitScore");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_NameNormalized",
                table: "Aziende",
                column: "NameNormalized");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_PartitaIva",
                table: "Aziende",
                column: "PartitaIva",
                unique: true,
                filter: "\"PartitaIva\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_VerticalId_Status",
                table: "Aziende",
                columns: new[] { "VerticalId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contacts_Aziende_AziendaId",
                table: "Contacts",
                column: "AziendaId",
                principalTable: "Aziende",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Contacts_Verticals_VerticalId",
                table: "Contacts",
                column: "VerticalId",
                principalTable: "Verticals",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Contacts_Aziende_AziendaId",
                table: "Contacts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contacts_Verticals_VerticalId",
                table: "Contacts");

            migrationBuilder.DropTable(
                name: "Aziende");

            migrationBuilder.DropIndex(
                name: "IX_Contacts_AziendaId",
                table: "Contacts");

            migrationBuilder.DropIndex(
                name: "IX_Contacts_VerticalId",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "AziendaId",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "LastTouchedAt",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "PriorityScore",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "VerticalId",
                table: "Contacts");
        }
    }
}
