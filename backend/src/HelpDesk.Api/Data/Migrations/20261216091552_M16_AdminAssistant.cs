using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M16_AdminAssistant : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "AppSettings",
            columns: new[] { "Key", "Description", "UpdatedAt", "Value", "ValueType" },
            values: new object[] { "Ai.AdminAssistantEnabled", "Admins can chat with an assistant that knows the whole help desk, explains what is going on and sends them to the right screen. It only reads.", new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "true", "bool" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "AppSettings",
            keyColumn: "Key",
            keyValue: "Ai.AdminAssistantEnabled");
    }
}
