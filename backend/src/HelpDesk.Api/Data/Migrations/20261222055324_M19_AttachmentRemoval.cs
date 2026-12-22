using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M19_AttachmentRemoval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Two new kinds of history line (a file was added, a file was removed), so the allowed range of event types grows by two.
        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory",
            sql: "[EventType] BETWEEN 1 AND 13");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory");

        // The older code does not know these two kinds of line, and the narrower rule would refuse the rows.
        migrationBuilder.Sql("DELETE FROM [RequestHistory] WHERE [EventType] > 11;");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory",
            sql: "[EventType] BETWEEN 1 AND 11");
    }
}
