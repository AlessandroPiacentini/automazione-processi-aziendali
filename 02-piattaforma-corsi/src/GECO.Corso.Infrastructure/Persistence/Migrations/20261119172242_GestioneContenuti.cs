using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GestioneContenuti : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Cartella",
                table: "Lezioni",
                type: "TEXT",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            // Le lezioni già esistenti hanno i file in cartelle col nome del numero (es. "2.3"): la chiave resta quella.
            migrationBuilder.Sql("UPDATE Lezioni SET Cartella = Numero WHERE Cartella = '';");

            migrationBuilder.CreateTable(
                name: "Lavorazioni",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LezioneId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    Percentuale = table.Column<int>(type: "INTEGER", nullable: false),
                    Messaggio = table.Column<string>(type: "TEXT", maxLength: 1500, nullable: true),
                    NomeFile = table.Column<string>(type: "TEXT", maxLength: 260, nullable: false),
                    DimensioneByte = table.Column<long>(type: "INTEGER", nullable: false),
                    CreataIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IniziataIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FinitaIl = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lavorazioni", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Lavorazioni_Lezioni_LezioneId",
                        column: x => x.LezioneId,
                        principalTable: "Lezioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Lezioni_Cartella",
                table: "Lezioni",
                column: "Cartella",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Lavorazioni_LezioneId",
                table: "Lavorazioni",
                column: "LezioneId");

            migrationBuilder.CreateIndex(
                name: "IX_Lavorazioni_Stato_CreataIl",
                table: "Lavorazioni",
                columns: new[] { "Stato", "CreataIl" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Lavorazioni");

            migrationBuilder.DropIndex(
                name: "IX_Lezioni_Cartella",
                table: "Lezioni");

            migrationBuilder.DropColumn(
                name: "Cartella",
                table: "Lezioni");
        }
    }
}
