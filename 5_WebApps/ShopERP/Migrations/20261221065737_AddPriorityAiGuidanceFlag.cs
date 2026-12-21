using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityAiGuidanceFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AiGuidanceChangedByUserId",
                table: "TenantPriorityConfigs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EnableAiGuidance",
                table: "TenantPriorityConfigs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AiGuidanceChangedByUserId",
                table: "TenantPriorityConfigs");

            migrationBuilder.DropColumn(
                name: "EnableAiGuidance",
                table: "TenantPriorityConfigs");
        }
    }
}
