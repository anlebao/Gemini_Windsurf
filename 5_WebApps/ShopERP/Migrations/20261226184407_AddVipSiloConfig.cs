using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddVipSiloConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "VipSiloEnabled",
                table: "TenantPriorityConfigs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "VipSiloSettlementPercent",
                table: "TenantPriorityConfigs",
                type: "TEXT",
                precision: 5,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VipSiloEnabled",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "VipSiloSettlementPercent",
                table: "TenantPriorityConfigs");
        }
    }
}
