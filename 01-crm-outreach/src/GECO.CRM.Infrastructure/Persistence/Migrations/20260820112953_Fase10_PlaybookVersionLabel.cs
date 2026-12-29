using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase10_PlaybookVersionLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VersionLabel",
                table: "Playbooks",
                type: "TEXT",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VersionLabel",
                table: "Playbooks");
        }
    }
}
