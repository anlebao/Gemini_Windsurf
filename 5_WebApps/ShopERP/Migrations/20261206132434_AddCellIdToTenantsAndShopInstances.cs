using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddCellIdToTenantsAndShopInstances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CellId",
                table: "Tenants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CellId",
                table: "ShopInstances",
                type: "TEXT",
                nullable: true);

            // NOTE (S1 debt, KHÔNG thuộc migration này): model snapshot còn drift
            // — PendingInvoiceQueue.InvoiceId/IssuedAt/SubmittedAt + tables
            // CustomerStaffProfiles, ParkingCameras đã được các migration cũ tạo
            // trên DB thật nhưng chưa sync snapshot; nếu apply chúng ở đây sẽ
            // crash "table already exists" trên prod. Drift đó cần migration
            // riêng sau khi đối soát snapshot↔DB từng môi trường.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CellId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CellId",
                table: "ShopInstances");
        }
    }
}
