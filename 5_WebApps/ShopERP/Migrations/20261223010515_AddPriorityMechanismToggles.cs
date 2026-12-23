using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityMechanismToggles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinBooking_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinGeofencePrompt_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinNfc_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_CheckinStaffInitiated_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Priority_StaffAssistedOnboarding_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
