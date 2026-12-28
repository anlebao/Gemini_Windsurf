using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVipSiloFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "VipSiloEnabled",
                table: "TenantPriorityConfigs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "VipSiloSettlementPercent",
                table: "TenantPriorityConfigs",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScopedTenantId",
                table: "PrioritySubscriptions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AttributedTenantId",
                table: "PriorityCreditLots",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrioritySubscriptions_ScopedTenantId",
                table: "PrioritySubscriptions",
                column: "ScopedTenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PriorityPlanCatalogs_TenantId_IsActive",
                table: "PriorityPlanCatalogs",
                columns: new[] { "TenantId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_PriorityCreditLots_AttributedTenantId",
                table: "PriorityCreditLots",
                column: "AttributedTenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PrioritySubscriptions_ScopedTenantId",
                table: "PrioritySubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_PriorityPlanCatalogs_TenantId_IsActive",
                table: "PriorityPlanCatalogs");

            migrationBuilder.DropIndex(
                name: "IX_PriorityCreditLots_AttributedTenantId",
                table: "PriorityCreditLots");

            migrationBuilder.DropColumn(
                name: "VipSiloEnabled",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "VipSiloSettlementPercent",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "ScopedTenantId",
                table: "PrioritySubscriptions");

            migrationBuilder.DropColumn(
                name: "AttributedTenantId",
                table: "PriorityCreditLots");
        }
    }
}
