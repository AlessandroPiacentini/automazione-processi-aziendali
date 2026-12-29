using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TestEAttestati : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Competenze",
                table: "Lezioni",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Attestati",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StudenteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Codice = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Piano = table.Column<int>(type: "INTEGER", nullable: false),
                    EmessoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Competenze = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attestati", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Attestati_AspNetUsers_StudenteId",
                        column: x => x.StudenteId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Domande",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LezioneId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    Testo = table.Column<string>(type: "TEXT", nullable: false),
                    Opzioni = table.Column<string>(type: "TEXT", nullable: false),
                    Corretta = table.Column<int>(type: "INTEGER", nullable: false),
                    Spiegazione = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Domande", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Domande_Lezioni_LezioneId",
                        column: x => x.LezioneId,
                        principalTable: "Lezioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProveTest",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StudenteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LezioneId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SvoltaIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Giuste = table.Column<int>(type: "INTEGER", nullable: false),
                    Totale = table.Column<int>(type: "INTEGER", nullable: false),
                    Risposte = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProveTest", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProveTest_AspNetUsers_StudenteId",
                        column: x => x.StudenteId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProveTest_Lezioni_LezioneId",
                        column: x => x.LezioneId,
                        principalTable: "Lezioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Attestati_Codice",
                table: "Attestati",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attestati_StudenteId_Piano",
                table: "Attestati",
                columns: new[] { "StudenteId", "Piano" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Domande_LezioneId_Ordine",
                table: "Domande",
                columns: new[] { "LezioneId", "Ordine" });

            migrationBuilder.CreateIndex(
                name: "IX_ProveTest_LezioneId",
                table: "ProveTest",
                column: "LezioneId");

            migrationBuilder.CreateIndex(
                name: "IX_ProveTest_StudenteId_LezioneId",
                table: "ProveTest",
                columns: new[] { "StudenteId", "LezioneId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProveTest_SvoltaIl",
                table: "ProveTest",
                column: "SvoltaIl");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Attestati");

            migrationBuilder.DropTable(
                name: "Domande");

            migrationBuilder.DropTable(
                name: "ProveTest");

            migrationBuilder.DropColumn(
                name: "Competenze",
                table: "Lezioni");
        }
    }
}
