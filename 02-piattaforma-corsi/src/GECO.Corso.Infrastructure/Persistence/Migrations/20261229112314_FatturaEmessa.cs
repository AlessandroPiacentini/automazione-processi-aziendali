using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FatturaEmessa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FatturaClienteId",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FatturaEmessaIl",
                table: "Pagamenti",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FatturaErrore",
                table: "Pagamenti",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FatturaId",
                table: "Pagamenti",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FatturaNumero",
                table: "Pagamenti",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FatturaTentativi",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FatturaClienteId",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "FatturaEmessaIl",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "FatturaErrore",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "FatturaId",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "FatturaNumero",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "FatturaTentativi",
                table: "Pagamenti");
        }
    }
}
