using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations;

/// <inheritdoc />
public partial class M21_ApprovalAndReopenComments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Two more kinds of comment: the approver's note when approving, and the reason for reopening. The allowed range grows by two.
        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestComments_Kind",
            table: "RequestComments");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestComments_Kind",
            table: "RequestComments",
            sql: "[Kind] BETWEEN 0 AND 5");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Going back keeps what was said: the two new kinds become plain replies, so no comment is lost.
        migrationBuilder.Sql("UPDATE [RequestComments] SET [Kind] = 0 WHERE [Kind] > 3;");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RequestComments_Kind",
            table: "RequestComments");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RequestComments_Kind",
            table: "RequestComments",
            sql: "[Kind] BETWEEN 0 AND 3");
    }
}
