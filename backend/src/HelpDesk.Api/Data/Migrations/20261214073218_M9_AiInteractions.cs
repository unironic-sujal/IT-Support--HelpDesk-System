using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M9_AiInteractions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AiInteractions",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Kind = table.Column<int>(type: "int", nullable: false),
                UserId = table.Column<int>(type: "int", nullable: false),
                RequestId = table.Column<int>(type: "int", nullable: true),
                Provider = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                IsFallback = table.Column<bool>(type: "bit", nullable: false),
                Outcome = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiInteractions", x => x.Id);
                table.CheckConstraint("CK_AiInteractions_Kind", "[Kind] BETWEEN 1 AND 2");
                table.CheckConstraint("CK_AiInteractions_Outcome", "[Outcome] BETWEEN 1 AND 2");
                table.ForeignKey(
                    name: "FK_AiInteractions_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AiInteractions_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "AppSettings",
            columns: new[] { "Key", "Description", "UpdatedAt", "Value", "ValueType" },
            values: new object[,]
            {
                { "Ai.AssigneeSuggestionEnabled", "Admins are shown a suggested Assignee when they assign or reassign a request.", new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "true", "bool" },
                { "Ai.IntakeEnabled", "Requesters can describe a problem to the assistant, which drafts the request for them.", new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "true", "bool" }
            });

        migrationBuilder.CreateIndex(
            name: "IX_AiInteractions_Kind",
            table: "AiInteractions",
            columns: new[] { "Kind", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AiInteractions_RequestId",
            table: "AiInteractions",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_AiInteractions_UserId",
            table: "AiInteractions",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AiInteractions");

        migrationBuilder.DeleteData(
            table: "AppSettings",
            keyColumn: "Key",
            keyValue: "Ai.AssigneeSuggestionEnabled");

        migrationBuilder.DeleteData(
            table: "AppSettings",
            keyColumn: "Key",
            keyValue: "Ai.IntakeEnabled");
    }
}
