using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrdiniEConsulenze : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Piano",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.AddColumn<long>(
                name: "ImportoListinoCentesimi",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "NotaSconto",
                table: "Pagamenti",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Ore",
                table: "Pagamenti",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ScontoCentesimi",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "Tipo",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImportoListinoCentesimi",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "NotaSconto",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "Ore",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "ScontoCentesimi",
                table: "Pagamenti");

            migrationBuilder.DropColumn(
                name: "Tipo",
                table: "Pagamenti");

            migrationBuilder.AlterColumn<int>(
                name: "Piano",
                table: "Pagamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);
        }
    }
}
