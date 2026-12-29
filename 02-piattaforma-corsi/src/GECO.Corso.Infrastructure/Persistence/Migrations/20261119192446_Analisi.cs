using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Analisi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Interno",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // gli admin esistenti non devono sporcare le statistiche
            migrationBuilder.Sql("UPDATE AspNetUsers SET Interno = 1 WHERE Id IN (SELECT ur.UserId FROM AspNetUserRoles ur JOIN AspNetRoles r ON r.Id = ur.RoleId WHERE r.Name = 'Admin');");

            migrationBuilder.CreateTable(
                name: "Contatori",
                columns: table => new
                {
                    Giorno = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Chiave = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    Valore = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contatori", x => new { x.Giorno, x.Chiave });
                });

            migrationBuilder.CreateTable(
                name: "SaltiBin",
                columns: table => new
                {
                    LezioneId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Bin = table.Column<int>(type: "INTEGER", nullable: false),
                    Verso = table.Column<int>(type: "INTEGER", nullable: false),
                    Conteggio = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SaltiBin", x => new { x.LezioneId, x.Bin, x.Verso });
                    table.ForeignKey(
                        name: "FK_SaltiBin_Lezioni_LezioneId",
                        column: x => x.LezioneId,
                        principalTable: "Lezioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SessioniVideo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StudenteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LezioneId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Inizio = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Ultimo = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SecondiGuardati = table.Column<double>(type: "REAL", nullable: false),
                    SecondiPerVelocita = table.Column<double>(type: "REAL", nullable: false),
                    PosizioneMax = table.Column<int>(type: "INTEGER", nullable: false),
                    Pause = table.Column<int>(type: "INTEGER", nullable: false),
                    Salti = table.Column<int>(type: "INTEGER", nullable: false),
                    Stalli = table.Column<int>(type: "INTEGER", nullable: false),
                    SecondiStallo = table.Column<double>(type: "REAL", nullable: false),
                    Errori = table.Column<int>(type: "INTEGER", nullable: false),
                    Altezza = table.Column<int>(type: "INTEGER", nullable: true),
                    Dispositivo = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    UltimoSeq = table.Column<int>(type: "INTEGER", nullable: false),
                    Finita = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessioniVideo", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SessioniVideo_AspNetUsers_StudenteId",
                        column: x => x.StudenteId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SessioniVideo_Lezioni_LezioneId",
                        column: x => x.LezioneId,
                        principalTable: "Lezioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VisioniBin",
                columns: table => new
                {
                    StudenteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LezioneId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Bin = table.Column<int>(type: "INTEGER", nullable: false),
                    Secondi = table.Column<float>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisioniBin", x => new { x.StudenteId, x.LezioneId, x.Bin });
                    table.ForeignKey(
                        name: "FK_VisioniBin_AspNetUsers_StudenteId",
                        column: x => x.StudenteId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VisioniBin_Lezioni_LezioneId",
                        column: x => x.LezioneId,
                        principalTable: "Lezioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SessioniVideo_Inizio",
                table: "SessioniVideo",
                column: "Inizio");

            migrationBuilder.CreateIndex(
                name: "IX_SessioniVideo_LezioneId_StudenteId",
                table: "SessioniVideo",
                columns: new[] { "LezioneId", "StudenteId" });

            migrationBuilder.CreateIndex(
                name: "IX_SessioniVideo_StudenteId_Inizio",
                table: "SessioniVideo",
                columns: new[] { "StudenteId", "Inizio" });

            migrationBuilder.CreateIndex(
                name: "IX_VisioniBin_LezioneId_Bin",
                table: "VisioniBin",
                columns: new[] { "LezioneId", "Bin" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Contatori");

            migrationBuilder.DropTable(
                name: "SaltiBin");

            migrationBuilder.DropTable(
                name: "SessioniVideo");

            migrationBuilder.DropTable(
                name: "VisioniBin");

            migrationBuilder.DropColumn(
                name: "Interno",
                table: "AspNetUsers");
        }
    }
}
