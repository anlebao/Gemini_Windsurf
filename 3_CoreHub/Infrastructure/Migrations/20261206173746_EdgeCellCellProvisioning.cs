using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EdgeCellCellProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AnnouncedAt",
                table: "Cells",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeviceFingerprint",
                table: "Cells",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeviceWgPubkey",
                table: "Cells",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Generation",
                table: "Cells",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "ImageVersion",
                table: "Cells",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProvisionBundle",
                table: "Cells",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProvisionState",
                table: "Cells",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Enrolled");

            migrationBuilder.AddColumn<string>(
                name: "WgTunnelIp",
                table: "Cells",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cells_DeviceFingerprint",
                table: "Cells",
                column: "DeviceFingerprint",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cells_DeviceFingerprint",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "AnnouncedAt",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "DeviceFingerprint",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "DeviceWgPubkey",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "Generation",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "ImageVersion",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "ProvisionBundle",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "ProvisionState",
                table: "Cells");

            migrationBuilder.DropColumn(
                name: "WgTunnelIp",
                table: "Cells");
        }
    }
}
