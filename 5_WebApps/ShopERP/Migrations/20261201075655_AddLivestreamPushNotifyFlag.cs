using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddLivestreamPushNotifyFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Livestream_PushNotify",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: true); // PU2: default ON — owner opt-out

            migrationBuilder.AddColumn<bool>(
                name: "EmailOptIn",
                table: "Customers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailOptInAt",
                table: "Customers",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Livestream_PushNotify",
                table: "ShopFeatureSettings");

            migrationBuilder.DropColumn(
                name: "EmailOptIn",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "EmailOptInAt",
                table: "Customers");
        }
    }
}
