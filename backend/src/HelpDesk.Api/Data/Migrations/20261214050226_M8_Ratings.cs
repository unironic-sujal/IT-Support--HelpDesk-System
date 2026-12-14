using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M8_Ratings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory");

        migrationBuilder.CreateTable(
            name: "RequestRatings",
            columns: table => new
            {
                RequestId = table.Column<int>(type: "int", nullable: false),
                Score = table.Column<byte>(type: "tinyint", nullable: false),
                Comment = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequestRatings", x => x.RequestId);
                table.CheckConstraint("CK_RequestRatings_Score", "[Score] BETWEEN 1 AND 5");
                table.ForeignKey(
                    name: "FK_RequestRatings_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory",
            sql: "[EventType] BETWEEN 1 AND 11");

        migrationBuilder.CreateIndex(
            name: "IX_RequestRatings_RatedAt",
            table: "RequestRatings",
            column: "RatedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RequestRatings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestHistory_EventType",
            table: "RequestHistory",
            sql: "[EventType] BETWEEN 1 AND 10");
    }
}
