using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityOptInFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Priority_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MinorRestricted",
                table: "Customers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PriorityEnabled",
                table: "Customers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PriorityMode",
                table: "Customers",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Priority_Enabled",
                table: "ShopFeatureSettings");

            migrationBuilder.DropColumn(
                name: "MinorRestricted",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PriorityEnabled",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PriorityMode",
                table: "Customers");
        }
    }
}
