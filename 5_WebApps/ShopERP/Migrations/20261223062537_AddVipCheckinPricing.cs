using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddVipCheckinPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AnnualDiscountPercent",
                table: "TenantPriorityConfigs",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "VipCheckinFeeVnd",
                table: "TenantPriorityConfigs",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnnualDiscountPercent",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "VipCheckinFeeVnd",
                table: "TenantPriorityConfigs");
        }
    }
}
