using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AbbonamentiRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RataNumero",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RateTotali",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Abbonamenti",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StripeSubscriptionId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    StripeCustomerId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    StudenteId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Piano = table.Column<int>(type: "INTEGER", nullable: false),
                    RateTotali = table.Column<int>(type: "INTEGER", nullable: false),
                    RataCentesimi = table.Column<long>(type: "INTEGER", nullable: false),
                    Valuta = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    RatePagate = table.Column<int>(type: "INTEGER", nullable: false),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UltimoPagamentoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DaRivedere = table.Column<bool>(type: "INTEGER", nullable: false),
                    Nota = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Abbonamenti", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Abbonamenti_StripeSubscriptionId",
                table: "Abbonamenti",
                column: "StripeSubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Abbonamenti_StudenteId",
                table: "Abbonamenti",
                column: "StudenteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Abbonamenti");

            migrationBuilder.DropColumn(
                name: "RataNumero",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "RateTotali",
                table: "Pagamenti");
        }
    }
}
