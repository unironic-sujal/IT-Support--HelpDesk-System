using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M3_ApprovalsAttachments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Attachments",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RequestId = table.Column<int>(type: "int", nullable: false),
                UploadedById = table.Column<int>(type: "int", nullable: false),
                OriginalFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                StoredFileName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Attachments", x => x.Id);
                table.CheckConstraint("CK_Attachments_Size", "[SizeBytes] > 0");
                table.ForeignKey(
                    name: "FK_Attachments_AspNetUsers_UploadedById",
                    column: x => x.UploadedById,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Attachments_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RequestApprovals",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RequestId = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                ApproverId = table.Column<int>(type: "int", nullable: false),
                ApproverType = table.Column<byte>(type: "tinyint", nullable: false),
                RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Decision = table.Column<byte>(type: "tinyint", nullable: false),
                DecidedById = table.Column<int>(type: "int", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                AiSummary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ReminderSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequestApprovals", x => x.Id);
                table.CheckConstraint("CK_RequestApprovals_ApproverType", "[ApproverType] BETWEEN 1 AND 3");
                table.CheckConstraint("CK_RequestApprovals_DecidedAt", "([Decision] = 0 AND [DecidedAt] IS NULL) OR ([Decision] <> 0 AND [DecidedAt] IS NOT NULL)");
                table.CheckConstraint("CK_RequestApprovals_Decision", "[Decision] BETWEEN 0 AND 2");
                table.CheckConstraint("CK_RequestApprovals_Kind", "[Kind] BETWEEN 1 AND 2");
                table.CheckConstraint("CK_RequestApprovals_RejectionReason", "[Decision] <> 2 OR [DecisionReason] IS NOT NULL");
                table.ForeignKey(
                    name: "FK_RequestApprovals_AspNetUsers_ApproverId",
                    column: x => x.ApproverId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RequestApprovals_AspNetUsers_DecidedById",
                    column: x => x.DecidedById,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RequestApprovals_Requests_RequestId",
                    column: x => x.RequestId,
                    principalTable: "Requests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Attachments_Request",
            table: "Attachments",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_Attachments_UploadedById",
            table: "Attachments",
            column: "UploadedById");

        migrationBuilder.CreateIndex(
            name: "UX_Attachments_StoredFileName",
            table: "Attachments",
            column: "StoredFileName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RequestApprovals_Approver",
            table: "RequestApprovals",
            columns: new[] { "ApproverId", "Decision" });

        migrationBuilder.CreateIndex(
            name: "IX_RequestApprovals_DecidedById",
            table: "RequestApprovals",
            column: "DecidedById");

        migrationBuilder.CreateIndex(
            name: "IX_RequestApprovals_Reminder",
            table: "RequestApprovals",
            column: "RequestedAt",
            filter: "[Decision] = 0")
            .Annotation("SqlServer:Include", new[] { "ReminderSentAt", "ApproverId" });

        migrationBuilder.CreateIndex(
            name: "UX_RequestApprovals_OnePending",
            table: "RequestApprovals",
            column: "RequestId",
            unique: true,
            filter: "[Decision] = 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Attachments");

        migrationBuilder.DropTable(
            name: "RequestApprovals");
    }
}
