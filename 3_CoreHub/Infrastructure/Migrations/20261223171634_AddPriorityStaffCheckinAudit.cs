using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityStaffCheckinAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PriorityStaffCheckinAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantRef = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriorityStaffCheckinAudits", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PriorityStaffCheckinAudits_SessionId",
                table: "PriorityStaffCheckinAudits",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_PriorityStaffCheckinAudits_StaffUserId",
                table: "PriorityStaffCheckinAudits",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PriorityStaffCheckinAudits_TenantRef_CreatedAtUtc",
                table: "PriorityStaffCheckinAudits",
                columns: new[] { "TenantRef", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PriorityStaffCheckinAudits");
        }
    }
}
