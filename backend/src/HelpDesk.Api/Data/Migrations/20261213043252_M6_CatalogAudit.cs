using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M6_CatalogAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "SubjectId",
            table: "AuditEntries",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SubjectType",
            table: "AuditEntries",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_Subject",
            table: "AuditEntries",
            columns: new[] { "SubjectType", "CreatedAt", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_AuditEntries_Subject",
            table: "AuditEntries");

        migrationBuilder.DropColumn(
            name: "SubjectId",
            table: "AuditEntries");

        migrationBuilder.DropColumn(
            name: "SubjectType",
            table: "AuditEntries");
    }
}
