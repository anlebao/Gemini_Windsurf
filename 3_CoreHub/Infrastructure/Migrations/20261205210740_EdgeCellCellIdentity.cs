using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EdgeCellCellIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CellId",
                table: "Tenants",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CellId",
                table: "ShopInstances",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InvoiceId",
                table: "PendingInvoiceQueues",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "IssuedAt",
                table: "PendingInvoiceQueues",
                type: "timestamp without time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "PendingInvoiceQueues",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingInvoiceQueues_Status_IssuedAt",
                table: "PendingInvoiceQueues",
                columns: new[] { "Status", "IssuedAt" });

            // Same compliance backfill as the AccountingDbContext chain: CreatedAt is the
            // closest truthful approximation of retroactive obligation time.
            migrationBuilder.Sql(
                "UPDATE \"PendingInvoiceQueues\" SET \"IssuedAt\" = \"CreatedAt\" WHERE \"IssuedAt\" < '0002-01-01'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PendingInvoiceQueues_Status_IssuedAt",
                table: "PendingInvoiceQueues");

            migrationBuilder.DropColumn(
                name: "CellId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CellId",
                table: "ShopInstances");

            migrationBuilder.DropColumn(
                name: "InvoiceId",
                table: "PendingInvoiceQueues");

            migrationBuilder.DropColumn(
                name: "IssuedAt",
                table: "PendingInvoiceQueues");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "PendingInvoiceQueues");
        }
    }
}
