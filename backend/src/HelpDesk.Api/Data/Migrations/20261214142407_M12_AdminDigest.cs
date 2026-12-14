using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M12_AdminDigest : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions");

        migrationBuilder.InsertData(
            table: "AppSettings",
            columns: new[] { "Key", "Description", "UpdatedAt", "Value", "ValueType" },
            values: new object[] { "Ai.DigestEnabled", "Admins can ask for a short written digest of the last days on the Operations Dashboard.", new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "true", "bool" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions",
            sql: "[Kind] BETWEEN 1 AND 6");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions");

        migrationBuilder.DeleteData(
            table: "AppSettings",
            keyColumn: "Key",
            keyValue: "Ai.DigestEnabled");

        migrationBuilder.AddCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions",
            sql: "[Kind] BETWEEN 1 AND 5");
    }
}
