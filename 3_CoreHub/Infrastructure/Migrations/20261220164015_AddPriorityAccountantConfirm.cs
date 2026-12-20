using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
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
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccountantConfirmedByName",
                table: "TenantPriorityConfigs",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountantConfirmedByUserId",
                table: "TenantPriorityConfigs",
                type: "uuid",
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
