using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityGrantAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GrantReason",
                table: "PrioritySubscriptions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GrantedByUserId",
                table: "PrioritySubscriptions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GrantedTenantId",
                table: "PrioritySubscriptions",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GrantReason",
                table: "PrioritySubscriptions");

            migrationBuilder.DropColumn(
                name: "GrantedByUserId",
                table: "PrioritySubscriptions");

            migrationBuilder.DropColumn(
                name: "GrantedTenantId",
                table: "PrioritySubscriptions");
        }
    }
}
