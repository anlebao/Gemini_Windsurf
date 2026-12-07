using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class PA10LocalReceiptNumbering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LocalReceiptNumber",
                table: "Orders",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CellReceiptSequences",
                columns: table => new
                {
                    CellCode = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    NextValue = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CellReceiptSequences", x => x.CellCode);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_LocalReceiptNumber",
                table: "Orders",
                column: "LocalReceiptNumber");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CellReceiptSequences");

            migrationBuilder.DropIndex(
                name: "IX_Orders_LocalReceiptNumber",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "LocalReceiptNumber",
                table: "Orders");
        }
    }
}
