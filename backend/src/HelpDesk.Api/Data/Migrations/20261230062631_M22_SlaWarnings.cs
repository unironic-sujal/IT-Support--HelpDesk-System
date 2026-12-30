using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M22_SlaWarnings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SlaWarnings",
            columns: table => new
            {
                RequestId = table.Column<int>(type: "int", nullable: false),
                AssigneeId = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                TargetMinutes = table.Column<int>(type: "int", nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SlaWarnings", x => new { x.RequestId, x.AssigneeId, x.Kind, x.TargetMinutes });
                table.ForeignKey(
                    name: "FK_SlaWarnings_AspNetUsers_AssigneeId",
                    column: x => x.AssigneeId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SlaWarnings_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SlaWarnings_AssigneeId",
            table: "SlaWarnings",
            column: "AssigneeId");

        // Requests that are already at risk (kind 1) or overdue (kind 2) count as warned, so the first run after an upgrade does not
        // send a burst of old news. Status 1 is New and 2 is In Progress: the clock runs in no other. An at-risk one is still warned
        // about when it becomes overdue.
        migrationBuilder.Sql(
            """
            INSERT INTO [SlaWarnings] ([RequestId], [AssigneeId], [Kind], [TargetMinutes], [SentAt])
            SELECT [Id], [AssigneeId], CASE WHEN [SlaDueAt] <= SYSUTCDATETIME() THEN 2 ELSE 1 END, [SlaTargetMinutes], SYSUTCDATETIME()
            FROM [Requests]
            WHERE [Status] IN (1, 2) AND [AssigneeId] IS NOT NULL AND [SlaDueAt] IS NOT NULL AND [SlaAtRiskAt] <= SYSUTCDATETIME();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SlaWarnings");
    }
}
