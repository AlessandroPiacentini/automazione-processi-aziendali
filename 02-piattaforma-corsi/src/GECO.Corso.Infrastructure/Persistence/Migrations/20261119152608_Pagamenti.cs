using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Pagamenti : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Pagamenti",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StripeSessionId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    StripePaymentIntentId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Piano = table.Column<int>(type: "INTEGER", nullable: false),
                    ImportoCentesimi = table.Column<long>(type: "INTEGER", nullable: false),
                    Valuta = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    Metodo = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    StudenteId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ImportoRimborsatoCentesimi = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PagatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RimborsatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DaRivedere = table.Column<bool>(type: "INTEGER", nullable: false),
                    Nota = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pagamenti", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StripeEventi",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Tipo = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ElaboratoIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StripeEventi", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pagamenti_CreatoIl",
                table: "Pagamenti",
                column: "CreatoIl");

            migrationBuilder.CreateIndex(
                name: "IX_Pagamenti_StripePaymentIntentId",
                table: "Pagamenti",
                column: "StripePaymentIntentId");

            migrationBuilder.CreateIndex(
                name: "IX_Pagamenti_StripeSessionId",
                table: "Pagamenti",
                column: "StripeSessionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Pagamenti");

            migrationBuilder.DropTable(
                name: "StripeEventi");
        }
    }
}
