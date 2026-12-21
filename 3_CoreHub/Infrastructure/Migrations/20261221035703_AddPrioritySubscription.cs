using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPrioritySubscription : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReferenceId",
                table: "GatewayPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReferenceType",
                table: "GatewayPayments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PriorityMemberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LastLevelChangedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriorityMemberships", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrioritySubscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Period = table.Column<int>(type: "integer", nullable: false),
                    PriceVnd = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CurrentPeriodStart = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CurrentPeriodEnd = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    GraceUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AutoRenew = table.Column<bool>(type: "boolean", nullable: false),
                    CancelledAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PendingGatewayPaymentId = table.Column<Guid>(type: "uuid", nullable: true),
                    PendingCheckoutUrl = table.Column<string>(type: "text", nullable: true),
                    LastRenewalReminderAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrioritySubscriptions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GatewayPayments_ReferenceId",
                table: "GatewayPayments",
                column: "ReferenceId");

            migrationBuilder.CreateIndex(
                name: "IX_PriorityMemberships_CustomerId",
                table: "PriorityMemberships",
                column: "CustomerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrioritySubscriptions_CustomerId",
                table: "PrioritySubscriptions",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_PrioritySubscriptions_MembershipId",
                table: "PrioritySubscriptions",
                column: "MembershipId",
                unique: true,
                filter: "\"Status\" IN (0,1,2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PriorityMemberships");

            migrationBuilder.DropTable(
                name: "PrioritySubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_GatewayPayments_ReferenceId",
                table: "GatewayPayments");

            migrationBuilder.DropColumn(
                name: "ReferenceId",
                table: "GatewayPayments");

            migrationBuilder.DropColumn(
                name: "ReferenceType",
                table: "GatewayPayments");
        }
    }
}
