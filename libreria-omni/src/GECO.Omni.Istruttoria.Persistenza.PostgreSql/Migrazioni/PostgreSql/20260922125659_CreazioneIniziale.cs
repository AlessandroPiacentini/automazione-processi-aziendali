using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GECO.Omni.Istruttoria.Persistenza.Migrazioni.PostgreSql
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
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "text", nullable: false),
                    RiferimentoEsterno = table.Column<string>(type: "text", nullable: true),
                    DefinizioneId = table.Column<string>(type: "text", nullable: false),
                    Variante = table.Column<string>(type: "text", nullable: false),
                    VarianteOrigine = table.Column<string>(type: "text", nullable: false),
                    DataIstruttoria = table.Column<DateOnly>(type: "date", nullable: false),
                    Stato = table.Column<string>(type: "text", nullable: false),
                    CreataIl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreataDa = table.Column<string>(type: "text", nullable: false),
                    VersioneRiga = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pratiche", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "correzioni",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PraticaId = table.Column<string>(type: "character varying(64)", nullable: false),
                    DocumentoId = table.Column<string>(type: "text", nullable: true),
                    NomeCampo = table.Column<string>(type: "text", nullable: false),
                    ValoreOriginale = table.Column<string>(type: "text", nullable: true),
                    ValoreCorretto = table.Column<string>(type: "text", nullable: false),
                    Motivazione = table.Column<string>(type: "text", nullable: false),
                    Autore = table.Column<string>(type: "text", nullable: false),
                    Data = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EsecuzioneRicalcoloId = table.Column<string>(type: "text", nullable: true)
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
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PraticaId = table.Column<string>(type: "character varying(64)", nullable: false),
                    EsecuzioneId = table.Column<string>(type: "text", nullable: false),
                    Esito = table.Column<string>(type: "text", nullable: false),
                    Motivazione = table.Column<string>(type: "text", nullable: true),
                    Autore = table.Column<string>(type: "text", nullable: false),
                    Data = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PraticaId = table.Column<string>(type: "character varying(64)", nullable: false),
                    TipoDocumentoId = table.Column<string>(type: "text", nullable: false),
                    TipoOrigine = table.Column<string>(type: "text", nullable: false),
                    ClassificazioneConfidenza = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                    NomeFile = table.Column<string>(type: "text", nullable: false),
                    Formato = table.Column<string>(type: "text", nullable: false),
                    Pagine = table.Column<int>(type: "integer", nullable: true),
                    Sha256 = table.Column<string>(type: "text", nullable: true),
                    RifArchivio = table.Column<string>(type: "text", nullable: false),
                    Stato = table.Column<string>(type: "text", nullable: false),
                    SostituisceDocumentoId = table.Column<string>(type: "text", nullable: true),
                    CaricatoIl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CaricatoDa = table.Column<string>(type: "text", nullable: false),
                    CampiJson = table.Column<string>(type: "text", nullable: true)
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
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PraticaId = table.Column<string>(type: "character varying(64)", nullable: false),
                    Numero = table.Column<int>(type: "integer", nullable: false),
                    Tipo = table.Column<string>(type: "text", nullable: false),
                    Motivo = table.Column<string>(type: "text", nullable: true),
                    AvviataIl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConclusaIl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Stato = table.Column<string>(type: "text", nullable: false),
                    ImprontaConfigurazioneJson = table.Column<string>(type: "text", nullable: true),
                    TokenInput = table.Column<int>(type: "integer", nullable: true),
                    TokenOutput = table.Column<int>(type: "integer", nullable: true),
                    CostoStimato = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: true)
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
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EsecuzioneId = table.Column<string>(type: "character varying(64)", nullable: false),
                    DocumentoId = table.Column<string>(type: "text", nullable: false),
                    Nome = table.Column<string>(type: "text", nullable: false),
                    Valore = table.Column<string>(type: "text", nullable: true),
                    TestoOriginale = table.Column<string>(type: "text", nullable: true),
                    Confidenza = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                    Pagina = table.Column<int>(type: "integer", nullable: true),
                    X = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    Y = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    W = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    H = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: true),
                    MetodoLocalizzazione = table.Column<string>(type: "text", nullable: true),
                    Stato = table.Column<string>(type: "text", nullable: false),
                    GravitaValidatore = table.Column<string>(type: "text", nullable: true),
                    Nota = table.Column<string>(type: "text", nullable: true),
                    TipoFonte = table.Column<string>(type: "text", nullable: false)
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
                    EsecuzioneId = table.Column<string>(type: "character varying(64)", nullable: false),
                    CalcoloId = table.Column<string>(type: "text", nullable: false),
                    PassaggiJson = table.Column<string>(type: "text", nullable: true),
                    UsciteJson = table.Column<string>(type: "text", nullable: true),
                    Motivo = table.Column<string>(type: "text", nullable: true)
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
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EsecuzioneId = table.Column<string>(type: "character varying(64)", nullable: false),
                    ConfrontoId = table.Column<string>(type: "text", nullable: false),
                    Esito = table.Column<string>(type: "text", nullable: false),
                    Gravita = table.Column<string>(type: "text", nullable: false),
                    Famiglia = table.Column<string>(type: "text", nullable: false),
                    Dettaglio = table.Column<string>(type: "text", nullable: true),
                    CampiJson = table.Column<string>(type: "text", nullable: true)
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
                    EsecuzioneId = table.Column<string>(type: "character varying(64)", nullable: false),
                    Passo = table.Column<string>(type: "text", nullable: false),
                    Stato = table.Column<string>(type: "text", nullable: false),
                    DatiJson = table.Column<string>(type: "text", nullable: true)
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
                    EsecuzioneId = table.Column<string>(type: "character varying(64)", nullable: false),
                    Classe = table.Column<string>(type: "text", nullable: false),
                    Titolo = table.Column<string>(type: "text", nullable: false),
                    Motivazione = table.Column<string>(type: "text", nullable: false),
                    CauseJson = table.Column<string>(type: "text", nullable: true),
                    SegnalazioniJson = table.Column<string>(type: "text", nullable: true),
                    InformazioniJson = table.Column<string>(type: "text", nullable: true)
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
