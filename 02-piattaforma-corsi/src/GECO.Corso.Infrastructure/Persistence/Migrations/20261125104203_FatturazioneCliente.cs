using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FatturazioneCliente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Intestatario",
                table: "Pagamenti",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Paese",
                table: "Pagamenti",
                type: "TEXT",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PartitaIva",
                table: "Pagamenti",
                type: "TEXT",
                maxLength: 80,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Intestatario",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "Paese",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "PartitaIva",
                table: "Pagamenti");
        }
    }
}
