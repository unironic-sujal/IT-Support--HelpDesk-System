using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M11_ThreadAssist : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions",
            sql: "[Kind] BETWEEN 1 AND 5");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions");

        migrationBuilder.AddCheckConstraint(
            name: "CK_AiInteractions_Kind",
            table: "AiInteractions",
            sql: "[Kind] BETWEEN 1 AND 3");
    }
}
