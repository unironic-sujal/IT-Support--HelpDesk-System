using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M13_AssigneeAssistant : Migration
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
            values: new object[] { "Ai.AssistantEnabled", "Assignees can chat with an assistant that knows their own queue and answers questions about it.", new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "true", "bool" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions",
            sql: "[Kind] BETWEEN 1 AND 7");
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
            keyValue: "Ai.AssistantEnabled");

        migrationBuilder.AddCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions",
            sql: "[Kind] BETWEEN 1 AND 6");
    }
}
