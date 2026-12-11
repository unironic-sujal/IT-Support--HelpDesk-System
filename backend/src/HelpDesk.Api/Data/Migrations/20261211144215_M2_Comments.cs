using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M2_Comments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RequestComments",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RequestId = table.Column<int>(type: "int", nullable: false),
                AuthorId = table.Column<int>(type: "int", nullable: false),
                Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                IsInternal = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequestComments", x => x.Id);
                table.ForeignKey(
                    name: "FK_RequestComments_AspNetUsers_AuthorId",
                    column: x => x.AuthorId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RequestComments_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RequestComments_AuthorId",
            table: "RequestComments",
            column: "AuthorId");

        migrationBuilder.CreateIndex(
            name: "IX_RequestComments_Request",
            table: "RequestComments",
            columns: new[] { "RequestId", "CreatedAt", "Id" });

        // Requests raised before the SLA clock existed (Sprint 1): start the clock at creation,
        // with the 80% at-risk point the seeded setting Sla.AtRiskPercent describes.
        migrationBuilder.Sql(@"
                UPDATE Requests
                SET SlaRunStartedAt = CreatedAt,
                    SlaDueAt = DATEADD(MINUTE, SlaTargetMinutes, CreatedAt),
                    SlaAtRiskAt = DATEADD(SECOND, SlaTargetMinutes * 60 * 80 / 100, CreatedAt)
                WHERE Status IN (1, 2) AND SlaRunStartedAt IS NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RequestComments");
    }
}
