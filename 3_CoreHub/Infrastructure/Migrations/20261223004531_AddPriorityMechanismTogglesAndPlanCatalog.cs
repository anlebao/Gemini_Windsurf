using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityMechanismTogglesAndPlanCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinBooking_Enabled",
                table: "ShopFeatureSettings",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinGeofencePrompt_Enabled",
                table: "ShopFeatureSettings",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinNfc_Enabled",
                table: "ShopFeatureSettings",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinStaffInitiated_Enabled",
                table: "ShopFeatureSettings",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_StaffAssistedOnboarding_Enabled",
                table: "ShopFeatureSettings",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PriorityPlanCatalogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    NameVi = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DurationDays = table.Column<int>(type: "integer", nullable: false),
                    PriceVnd = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    AutoRenew = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriorityPlanCatalogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PriorityPlanCatalogs_Code",
                table: "PriorityPlanCatalogs",
                column: "Code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PriorityPlanCatalogs");

            migrationBuilder.DropColumn(
                name: "Priority_CheckinBooking_Enabled",
                table: "ShopFeatureSettings");

            migrationBuilder.DropColumn(
                name: "Priority_CheckinGeofencePrompt_Enabled",
                table: "ShopFeatureSettings");

            migrationBuilder.DropColumn(
                name: "Priority_CheckinNfc_Enabled",
                table: "ShopFeatureSettings");

            migrationBuilder.DropColumn(
                name: "Priority_CheckinStaffInitiated_Enabled",
                table: "ShopFeatureSettings");

            migrationBuilder.DropColumn(
                name: "Priority_StaffAssistedOnboarding_Enabled",
                table: "ShopFeatureSettings");
        }
    }
}
