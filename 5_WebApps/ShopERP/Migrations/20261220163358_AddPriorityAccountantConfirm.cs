using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityAccountantConfirm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AccountantConfirmedAt",
                table: "TenantPriorityConfigs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccountantConfirmedByName",
                table: "TenantPriorityConfigs",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountantConfirmedByUserId",
                table: "TenantPriorityConfigs",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccountantConfirmedAt",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "AccountantConfirmedByName",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "AccountantConfirmedByUserId",
                table: "TenantPriorityConfigs");
        }
    }
}
