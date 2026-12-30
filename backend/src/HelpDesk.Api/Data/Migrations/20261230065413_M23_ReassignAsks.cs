using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M23_ReassignAsks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory");

        migrationBuilder.CreateTable(
            name: "ReassignAsks",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RequestId = table.Column<int>(type: "int", nullable: false),
                AskedById = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                AskedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                ClosedById = table.Column<int>(type: "int", nullable: true),
                ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReassignAsks", x => x.Id);
                table.CheckConstraint("CK_ReassignAsks_Closed", "([Outcome] = 0 AND [ClosedAt] IS NULL AND [ClosedById] IS NULL) OR ([Outcome] <> 0 AND [ClosedAt] IS NOT NULL AND [ClosedById] IS NOT NULL)");
                table.CheckConstraint("CK_ReassignAsks_Outcome", "[Outcome] BETWEEN 0 AND 4");
                table.ForeignKey(
                    name: "FK_ReassignAsks_AspNetUsers_AskedById",
                    column: x => x.AskedById,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReassignAsks_AspNetUsers_ClosedById",
                    column: x => x.ClosedById,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReassignAsks_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory",
            sql: "[EventType] BETWEEN 1 AND 16");

        migrationBuilder.CreateIndex(
            name: "IX_ReassignAsks_AskedById",
            table: "ReassignAsks",
            column: "AskedById");

        migrationBuilder.CreateIndex(
            name: "IX_ReassignAsks_ClosedById",
            table: "ReassignAsks",
            column: "ClosedById");

        migrationBuilder.CreateIndex(
            name: "UX_ReassignAsks_OnePending",
            table: "ReassignAsks",
            column: "RequestId",
            unique: true,
            filter: "[Outcome] = 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReassignAsks");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory",
            sql: "[EventType] BETWEEN 1 AND 13");
    }
}
