using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TentativiPagamento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TentativiPagamento",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Riferimento = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    StripeSessionId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    StripePaymentIntentId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Piano = table.Column<int>(type: "INTEGER", nullable: true),
                    ImportoCentesimi = table.Column<long>(type: "INTEGER", nullable: false),
                    Valuta = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    Metodo = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Codice = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    Motivo = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    AvvenutoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RisoltoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Gestito = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TentativiPagamento", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TentativiPagamento_AvvenutoIl",
                table: "TentativiPagamento",
                column: "AvvenutoIl");

            migrationBuilder.CreateIndex(
                name: "IX_TentativiPagamento_Riferimento",
                table: "TentativiPagamento",
                column: "Riferimento",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TentativiPagamento_StripePaymentIntentId",
                table: "TentativiPagamento",
                column: "StripePaymentIntentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TentativiPagamento");
        }
    }
}
