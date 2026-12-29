using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.Corso.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnticipoESbloccoRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AnticipoCentesimi",
                table: "Abbonamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "SbloccoProgressivo",
                table: "Abbonamenti",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnticipoCentesimi",
                table: "Abbonamenti");

            migrationBuilder.DropColumn(
                name: "SbloccoProgressivo",
                table: "Abbonamenti");
        }
    }
}
