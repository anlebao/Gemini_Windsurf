using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <summary>
    /// Customer Context CC-W1 (2026-12-02): danh xưng có nguồn gốc (SRS_Customer_Context_Greeting_v1.0).
    /// Additive only — 6 cột nullable/false-default trên Customers (Gateway PG).
    /// </summary>
    public partial class AddCustomerPreferredName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "NameConfirmedAt",
                table: "Customers",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "NameConfirmedBy",
                table: "Customers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NameSource",
                table: "Customers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NicknamePublic",
                table: "Customers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PreferredName",
                table: "Customers",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Salutation",
                table: "Customers",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "NameConfirmedAt", table: "Customers");
            migrationBuilder.DropColumn(name: "NameConfirmedBy", table: "Customers");
            migrationBuilder.DropColumn(name: "NameSource", table: "Customers");
            migrationBuilder.DropColumn(name: "NicknamePublic", table: "Customers");
            migrationBuilder.DropColumn(name: "PreferredName", table: "Customers");
            migrationBuilder.DropColumn(name: "Salutation", table: "Customers");
        }
    }
}
