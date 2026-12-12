using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M4_Reporting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsOutage",
            table: "SubCategories",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 1,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 2,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 3,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 4,
            column: "IsOutage",
            value: true);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 5,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 6,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 7,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 8,
            column: "IsOutage",
            value: false);

        migrationBuilder.UpdateData(
            table: "SubCategories",
            keyColumn: "Id",
            keyValue: 9,
            column: "IsOutage",
            value: false);

        migrationBuilder.CreateIndex(
            name: "IX_Requests_Created",
            table: "Requests",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_Requests_Resolved",
            table: "Requests",
            column: "ResolvedAt",
            filter: "[ResolvedAt] IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Requests_Created",
            table: "Requests");

        migrationBuilder.DropIndex(
            name: "IX_Requests_Resolved",
            table: "Requests");

        migrationBuilder.DropColumn(
            name: "IsOutage",
            table: "SubCategories");

    }
}
