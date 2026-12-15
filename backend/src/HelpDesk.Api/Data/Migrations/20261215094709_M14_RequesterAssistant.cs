using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M14_RequesterAssistant : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "AppSettings",
            columns: new[] { "Key", "Description", "UpdatedAt", "Value", "ValueType" },
            values: new object[] { "Ai.RequesterAssistantEnabled", "Requesters can chat with an assistant that knows their own requests and approvals and answers questions about them.", new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "true", "bool" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "AppSettings",
            keyColumn: "Key",
            keyValue: "Ai.RequesterAssistantEnabled");
    }
}
