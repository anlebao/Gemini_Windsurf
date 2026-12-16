using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityVisitSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PrioritySessionId",
                table: "StoreVisitEvents",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PriorityVisitSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CustomerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CheckInMethod = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    CheckedInAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EndReason = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    BookingId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OpenSessionKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    AcknowledgedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AcknowledgedByStaffUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    AssignedToStaffUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    AssignedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedByStaffUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriorityVisitSessions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StoreVisitEvents_PrioritySessionId",
                table: "StoreVisitEvents",
                column: "PrioritySessionId");

            migrationBuilder.CreateIndex(
                name: "IX_PriorityVisitSessions_IdempotencyKey",
                table: "PriorityVisitSessions",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PriorityVisitSessions_OpenSessionKey",
                table: "PriorityVisitSessions",
                column: "OpenSessionKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PriorityVisitSessions_TenantId_CustomerId_CheckedInAt",
                table: "PriorityVisitSessions",
                columns: new[] { "TenantId", "CustomerId", "CheckedInAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PriorityVisitSessions_TenantId_Status_ExpiresAt",
                table: "PriorityVisitSessions",
                columns: new[] { "TenantId", "Status", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PriorityVisitSessions");

            migrationBuilder.DropIndex(
                name: "IX_StoreVisitEvents_PrioritySessionId",
                table: "StoreVisitEvents");

            migrationBuilder.DropColumn(
                name: "PrioritySessionId",
                table: "StoreVisitEvents");
        }
    }
}
