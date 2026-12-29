using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GECO.CRM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Fase16_TemplateVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ActiveVersionId",
                table: "EmailTemplates",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "VerticalId",
                table: "EmailTemplates",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MessageTemplateVersionId",
                table: "Activities",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MessageTemplateVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    VerticalId = table.Column<Guid>(type: "TEXT", nullable: true),
                    TemplateKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    ExperimentArm = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Subject = table.Column<string>(type: "TEXT", nullable: false),
                    HtmlBody = table.Column<string>(type: "TEXT", nullable: false),
                    AngleId = table.Column<string>(type: "TEXT", nullable: true),
                    ChangeReason = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    SendsCount = table.Column<int>(type: "INTEGER", nullable: false),
                    RepliesCount = table.Column<int>(type: "INTEGER", nullable: false),
                    PositiveRepliesCount = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PromotedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageTemplateVersions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_MessageTemplateVersionId",
                table: "Activities",
                column: "MessageTemplateVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_MessageTemplateVersions_TemplateKey_Status",
                table: "MessageTemplateVersions",
                columns: new[] { "TemplateKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_MessageTemplateVersions_TemplateKey_Version",
                table: "MessageTemplateVersions",
                columns: new[] { "TemplateKey", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MessageTemplateVersions");

            migrationBuilder.DropIndex(
                name: "IX_Activities_MessageTemplateVersionId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "ActiveVersionId",
                table: "EmailTemplates");

            migrationBuilder.DropColumn(
                name: "VerticalId",
                table: "EmailTemplates");

            migrationBuilder.DropColumn(
                name: "MessageTemplateVersionId",
                table: "Activities");
        }
    }
}
