using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M20_CommentKindAndApprovalNote : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // A comment now says where it came from (a reply, or the words that went with a hold, a resolution or a rejection) and, for a
        // hold, why. Every comment that exists today is a reply, which is what the default of 0 says.
        migrationBuilder.AddColumn<byte>(
            name: "HoldReason",
            table: "RequestComments",
            type: "tinyint",
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "Kind",
            table: "RequestComments",
            type: "tinyint",
            nullable: false,
            defaultValue: (byte)0);

        // An approval asked for by an Assignee now keeps who asked and what they wrote, so the approver reads it where they decide.
        // Approvals that exist today have neither, and show as before.
        migrationBuilder.AddColumn<string>(
            name: "RequestNote",
            table: "RequestApprovals",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RequestedById",
            table: "RequestApprovals",
            type: "int",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestComments_HoldReason",
            table: "RequestComments",
            sql: "([Kind] = 1 AND [HoldReason] IN (1, 2, 3)) OR ([Kind] <> 1 AND [HoldReason] IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestComments_Kind",
            table: "RequestComments",
            sql: "[Kind] BETWEEN 0 AND 3");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestComments_NoteIsReply",
            table: "RequestComments",
            sql: "[IsInternal] = 0 OR [Kind] = 0");

        migrationBuilder.CreateIndex(
            name: "IX_RequestApprovals_RequestedById",
            table: "RequestApprovals",
            column: "RequestedById");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestApprovals_RequestNote",
            table: "RequestApprovals",
            sql: "[RequestNote] IS NULL OR [Kind] = 2");

        migrationBuilder.AddForeignKey(
            name: "FK_RequestApprovals_AspNetUsers_RequestedById",
            table: "RequestApprovals",
            column: "RequestedById",
            principalTable: "AspNetUsers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_RequestApprovals_AspNetUsers_RequestedById",
            table: "RequestApprovals");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestComments_HoldReason",
            table: "RequestComments");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestComments_Kind",
            table: "RequestComments");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestComments_NoteIsReply",
            table: "RequestComments");

        migrationBuilder.DropIndex(
            name: "IX_RequestApprovals_RequestedById",
            table: "RequestApprovals");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestApprovals_RequestNote",
            table: "RequestApprovals");

        migrationBuilder.DropColumn(
            name: "HoldReason",
            table: "RequestComments");

        migrationBuilder.DropColumn(
            name: "Kind",
            table: "RequestComments");

        migrationBuilder.DropColumn(
            name: "RequestNote",
            table: "RequestApprovals");

        migrationBuilder.DropColumn(
            name: "RequestedById",
            table: "RequestApprovals");
    }
}
