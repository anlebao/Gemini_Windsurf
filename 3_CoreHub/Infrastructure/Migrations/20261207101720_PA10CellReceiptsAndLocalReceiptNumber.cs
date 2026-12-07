using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PA10CellReceiptsAndLocalReceiptNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LocalReceiptNumber",
                table: "Orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CellReceipts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    CellCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LocalReceiptNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    AccountingEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    VoucherNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LinkedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CellReceipts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_LocalReceiptNumber",
                table: "Orders",
                column: "LocalReceiptNumber");

            migrationBuilder.CreateIndex(
                name: "IX_CellReceipts_CellCode_LocalReceiptNumber",
                table: "CellReceipts",
                columns: new[] { "CellCode", "LocalReceiptNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CellReceipts_OrderId",
                table: "CellReceipts",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CellReceipts_TenantId",
                table: "CellReceipts",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CellReceipts");

            migrationBuilder.DropIndex(
                name: "IX_Orders_LocalReceiptNumber",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "LocalReceiptNumber",
                table: "Orders");
        }
    }
}
