using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Omni.Istruttoria.Persistenza.Migrazioni.Sqlite
{
    /// <inheritdoc />
    public partial class CreazioneIniziale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pratiche",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "TEXT", nullable: false),
                    RiferimentoEsterno = table.Column<string>(type: "TEXT", nullable: true),
                    DefinizioneId = table.Column<string>(type: "TEXT", nullable: false),
                    Variante = table.Column<string>(type: "TEXT", nullable: false),
                    VarianteOrigine = table.Column<string>(type: "TEXT", nullable: false),
                    DataIstruttoria = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Stato = table.Column<string>(type: "TEXT", nullable: false),
                    CreataIl = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CreataDa = table.Column<string>(type: "TEXT", nullable: false),
                    VersioneRiga = table.Column<uint>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pratiche", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "correzioni",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PraticaId = table.Column<string>(type: "TEXT", nullable: false),
                    DocumentoId = table.Column<string>(type: "TEXT", nullable: true),
                    NomeCampo = table.Column<string>(type: "TEXT", nullable: false),
                    ValoreOriginale = table.Column<string>(type: "TEXT", nullable: true),
                    ValoreCorretto = table.Column<string>(type: "TEXT", nullable: false),
                    Motivazione = table.Column<string>(type: "TEXT", nullable: false),
                    Autore = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    EsecuzioneRicalcoloId = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_correzioni", x => x.Id);
                    table.ForeignKey(
                        name: "FK_correzioni_pratiche_PraticaId",
                        column: x => x.PraticaId,
                        principalTable: "pratiche",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "decisioni",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PraticaId = table.Column<string>(type: "TEXT", nullable: false),
                    EsecuzioneId = table.Column<string>(type: "TEXT", nullable: false),
                    Esito = table.Column<string>(type: "TEXT", nullable: false),
                    Motivazione = table.Column<string>(type: "TEXT", nullable: true),
                    Autore = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_decisioni", x => x.Id);
                    table.ForeignKey(
                        name: "FK_decisioni_pratiche_PraticaId",
                        column: x => x.PraticaId,
                        principalTable: "pratiche",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "documenti",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PraticaId = table.Column<string>(type: "TEXT", nullable: false),
                    TipoDocumentoId = table.Column<string>(type: "TEXT", nullable: false),
                    TipoOrigine = table.Column<string>(type: "TEXT", nullable: false),
                    ClassificazioneConfidenza = table.Column<decimal>(type: "TEXT", precision: 5, scale: 4, nullable: true),
                    NomeFile = table.Column<string>(type: "TEXT", nullable: false),
                    Formato = table.Column<string>(type: "TEXT", nullable: false),
                    Pagine = table.Column<int>(type: "INTEGER", nullable: true),
                    Sha256 = table.Column<string>(type: "TEXT", nullable: true),
                    RifArchivio = table.Column<string>(type: "TEXT", nullable: false),
                    Stato = table.Column<string>(type: "TEXT", nullable: false),
                    SostituisceDocumentoId = table.Column<string>(type: "TEXT", nullable: true),
                    CaricatoIl = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CaricatoDa = table.Column<string>(type: "TEXT", nullable: false),
                    CampiJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documenti", x => x.Id);
                    table.ForeignKey(
                        name: "FK_documenti_pratiche_PraticaId",
                        column: x => x.PraticaId,
                        principalTable: "pratiche",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "esecuzioni",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PraticaId = table.Column<string>(type: "TEXT", nullable: false),
                    Numero = table.Column<int>(type: "INTEGER", nullable: false),
                    Tipo = table.Column<string>(type: "TEXT", nullable: false),
                    Motivo = table.Column<string>(type: "TEXT", nullable: true),
                    AvviataIl = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ConclusaIl = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Stato = table.Column<string>(type: "TEXT", nullable: false),
                    ImprontaConfigurazioneJson = table.Column<string>(type: "TEXT", nullable: true),
                    TokenInput = table.Column<int>(type: "INTEGER", nullable: true),
                    TokenOutput = table.Column<int>(type: "INTEGER", nullable: true),
                    CostoStimato = table.Column<decimal>(type: "TEXT", precision: 12, scale: 6, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_esecuzioni", x => x.Id);
                    table.ForeignKey(
                        name: "FK_esecuzioni_pratiche_PraticaId",
                        column: x => x.PraticaId,
                        principalTable: "pratiche",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "campi_estratti",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EsecuzioneId = table.Column<string>(type: "TEXT", nullable: false),
                    DocumentoId = table.Column<string>(type: "TEXT", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Valore = table.Column<string>(type: "TEXT", nullable: true),
                    TestoOriginale = table.Column<string>(type: "TEXT", nullable: true),
                    Confidenza = table.Column<decimal>(type: "TEXT", precision: 5, scale: 4, nullable: true),
                    Pagina = table.Column<int>(type: "INTEGER", nullable: true),
                    X = table.Column<decimal>(type: "TEXT", precision: 10, scale: 4, nullable: true),
                    Y = table.Column<decimal>(type: "TEXT", precision: 10, scale: 4, nullable: true),
                    W = table.Column<decimal>(type: "TEXT", precision: 10, scale: 4, nullable: true),
                    H = table.Column<decimal>(type: "TEXT", precision: 10, scale: 4, nullable: true),
                    MetodoLocalizzazione = table.Column<string>(type: "TEXT", nullable: true),
                    Stato = table.Column<string>(type: "TEXT", nullable: false),
                    GravitaValidatore = table.Column<string>(type: "TEXT", nullable: true),
                    Nota = table.Column<string>(type: "TEXT", nullable: true),
                    TipoFonte = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campi_estratti", x => x.Id);
                    table.ForeignKey(
                        name: "FK_campi_estratti_esecuzioni_EsecuzioneId",
                        column: x => x.EsecuzioneId,
                        principalTable: "esecuzioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "esiti_calcoli",
                columns: table => new
                {
                    EsecuzioneId = table.Column<string>(type: "TEXT", nullable: false),
                    CalcoloId = table.Column<string>(type: "TEXT", nullable: false),
                    PassaggiJson = table.Column<string>(type: "TEXT", nullable: true),
                    UsciteJson = table.Column<string>(type: "TEXT", nullable: true),
                    Motivo = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_esiti_calcoli", x => new { x.EsecuzioneId, x.CalcoloId });
                    table.ForeignKey(
                        name: "FK_esiti_calcoli_esecuzioni_EsecuzioneId",
                        column: x => x.EsecuzioneId,
                        principalTable: "esecuzioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "esiti_controlli",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EsecuzioneId = table.Column<string>(type: "TEXT", nullable: false),
                    ConfrontoId = table.Column<string>(type: "TEXT", nullable: false),
                    Esito = table.Column<string>(type: "TEXT", nullable: false),
                    Gravita = table.Column<string>(type: "TEXT", nullable: false),
                    Famiglia = table.Column<string>(type: "TEXT", nullable: false),
                    Dettaglio = table.Column<string>(type: "TEXT", nullable: true),
                    CampiJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_esiti_controlli", x => x.Id);
                    table.ForeignKey(
                        name: "FK_esiti_controlli_esecuzioni_EsecuzioneId",
                        column: x => x.EsecuzioneId,
                        principalTable: "esecuzioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "esiti_passi",
                columns: table => new
                {
                    EsecuzioneId = table.Column<string>(type: "TEXT", nullable: false),
                    Passo = table.Column<string>(type: "TEXT", nullable: false),
                    Stato = table.Column<string>(type: "TEXT", nullable: false),
                    DatiJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_esiti_passi", x => new { x.EsecuzioneId, x.Passo });
                    table.ForeignKey(
                        name: "FK_esiti_passi_esecuzioni_EsecuzioneId",
                        column: x => x.EsecuzioneId,
                        principalTable: "esecuzioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "esiti_pratica",
                columns: table => new
                {
                    EsecuzioneId = table.Column<string>(type: "TEXT", nullable: false),
                    Classe = table.Column<string>(type: "TEXT", nullable: false),
                    Titolo = table.Column<string>(type: "TEXT", nullable: false),
                    Motivazione = table.Column<string>(type: "TEXT", nullable: false),
                    CauseJson = table.Column<string>(type: "TEXT", nullable: true),
                    SegnalazioniJson = table.Column<string>(type: "TEXT", nullable: true),
                    InformazioniJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_esiti_pratica", x => x.EsecuzioneId);
                    table.ForeignKey(
                        name: "FK_esiti_pratica_esecuzioni_EsecuzioneId",
                        column: x => x.EsecuzioneId,
                        principalTable: "esecuzioni",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campi_estratti_EsecuzioneId_DocumentoId_Nome",
                table: "campi_estratti",
                columns: new[] { "EsecuzioneId", "DocumentoId", "Nome" });

            migrationBuilder.CreateIndex(
                name: "IX_correzioni_PraticaId_NomeCampo",
                table: "correzioni",
                columns: new[] { "PraticaId", "NomeCampo" });

            migrationBuilder.CreateIndex(
                name: "IX_decisioni_PraticaId",
                table: "decisioni",
                column: "PraticaId");

            migrationBuilder.CreateIndex(
                name: "IX_documenti_PraticaId_Id",
                table: "documenti",
                columns: new[] { "PraticaId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_esecuzioni_PraticaId_Numero",
                table: "esecuzioni",
                columns: new[] { "PraticaId", "Numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_esiti_controlli_EsecuzioneId_ConfrontoId",
                table: "esiti_controlli",
                columns: new[] { "EsecuzioneId", "ConfrontoId" });

            migrationBuilder.CreateIndex(
                name: "IX_pratiche_RiferimentoEsterno",
                table: "pratiche",
                column: "RiferimentoEsterno");

            migrationBuilder.CreateIndex(
                name: "IX_pratiche_TenantId_Id",
                table: "pratiche",
                columns: new[] { "TenantId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "campi_estratti");

            migrationBuilder.DropTable(
                name: "correzioni");

            migrationBuilder.DropTable(
                name: "decisioni");

            migrationBuilder.DropTable(
                name: "documenti");

            migrationBuilder.DropTable(
                name: "esiti_calcoli");

            migrationBuilder.DropTable(
                name: "esiti_controlli");

            migrationBuilder.DropTable(
                name: "esiti_passi");

            migrationBuilder.DropTable(
                name: "esiti_pratica");

            migrationBuilder.DropTable(
                name: "esecuzioni");

            migrationBuilder.DropTable(
                name: "pratiche");
        }
    }
}
