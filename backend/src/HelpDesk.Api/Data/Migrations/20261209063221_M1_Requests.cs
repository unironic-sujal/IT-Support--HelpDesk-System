using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class M1_Requests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Requests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestNumber = table.Column<int>(type: "int", nullable: false, defaultValueSql: "NEXT VALUE FOR dbo.RequestNumberSeq"),
                    Reference = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false, computedColumnSql: "'IT-' + RIGHT('00000' + CONVERT(varchar(10), [RequestNumber]), 6)", stored: true),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    SubCategoryId = table.Column<int>(type: "int", nullable: false),
                    RequesterId = table.Column<int>(type: "int", nullable: false),
                    AssigneeId = table.Column<int>(type: "int", nullable: true),
                    AssignedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Priority = table.Column<byte>(type: "tinyint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    HoldReason = table.Column<byte>(type: "tinyint", nullable: true),
                    ResolutionType = table.Column<byte>(type: "tinyint", nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AssetTag = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DeviceType = table.Column<byte>(type: "tinyint", nullable: true),
                    TargetSystem = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    VpnStartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    VpnDurationMonths = table.Column<byte>(type: "tinyint", nullable: true),
                    VpnReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    VpnExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SlaTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    SlaConsumedSeconds = table.Column<int>(type: "int", nullable: false),
                    SlaRunStartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SlaAtRiskAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SlaDueAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReopenCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Requests", x => x.Id);
                    table.CheckConstraint("CK_Requests_DeviceType", "[DeviceType] IS NULL OR [DeviceType] BETWEEN 1 AND 6");
                    table.CheckConstraint("CK_Requests_HoldReason", "([Status] = 3 AND [HoldReason] IN (1, 2, 3)) OR ([Status] <> 3 AND [HoldReason] IS NULL)");
                    table.CheckConstraint("CK_Requests_Priority", "[Priority] BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_Requests_ResolutionType", "([Status] = 4 AND [ResolutionType] IN (1, 2)) OR ([Status] <> 4 AND [ResolutionType] IS NULL)");
                    table.CheckConstraint("CK_Requests_ResolvedAt", "([Status] = 4 AND [ResolvedAt] IS NOT NULL) OR ([Status] <> 4 AND [ResolvedAt] IS NULL)");
                    table.CheckConstraint("CK_Requests_Status", "[Status] BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_Requests_VpnDuration", "[VpnDurationMonths] IS NULL OR [VpnDurationMonths] BETWEEN 1 AND 3");
                    table.CheckConstraint("CK_Requests_VpnFields", "([VpnStartDate] IS NULL AND [VpnDurationMonths] IS NULL AND [VpnReason] IS NULL) OR ([VpnStartDate] IS NOT NULL AND [VpnDurationMonths] IS NOT NULL AND [VpnReason] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Requests_AspNetUsers_AssigneeId",
                        column: x => x.AssigneeId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Requests_AspNetUsers_RequesterId",
                        column: x => x.RequesterId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Requests_SubCategories_SubCategoryId",
                        column: x => x.SubCategoryId,
                        principalTable: "SubCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequestHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestId = table.Column<int>(type: "int", nullable: false),
                    EventType = table.Column<byte>(type: "tinyint", nullable: false),
                    OldValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NewValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ActorUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestHistory", x => x.Id);
                    table.CheckConstraint("CK_RequestHistory_EventType", "[EventType] BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "FK_RequestHistory_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestHistory_Requests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "Requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestHistory_ActorUserId",
                table: "RequestHistory",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RequestHistory_Request",
                table: "RequestHistory",
                columns: new[] { "RequestId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_Assignee_Status",
                table: "Requests",
                columns: new[] { "AssigneeId", "Status" })
                .Annotation("SqlServer:Include", new[] { "Priority", "SlaDueAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_Requester_Created",
                table: "Requests",
                columns: new[] { "RequesterId", "CreatedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_SlaDue",
                table: "Requests",
                column: "SlaDueAt",
                filter: "[SlaDueAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Requests_Status_Priority",
                table: "Requests",
                columns: new[] { "Status", "Priority", "CreatedAt" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_SubCategory_Created",
                table: "Requests",
                columns: new[] { "SubCategoryId", "CreatedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_Unassigned",
                table: "Requests",
                column: "CreatedAt",
                filter: "[Status] = 1 AND [AssigneeId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Requests_VpnExpiry",
                table: "Requests",
                column: "VpnExpiryDate",
                filter: "[VpnExpiryDate] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Requests_Reference",
                table: "Requests",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Requests_RequestNumber",
                table: "Requests",
                column: "RequestNumber",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequestHistory");

            migrationBuilder.DropTable(
                name: "Requests");
        }
    }
}
