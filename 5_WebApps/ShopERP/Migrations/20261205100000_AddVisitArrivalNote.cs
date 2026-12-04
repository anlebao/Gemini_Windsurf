using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <summary>CC-W4-V6: StoreVisitEvents.ArrivalNote — ghi chú nhanh của bảo vệ (JSON ≤500).</summary>
    public partial class AddVisitArrivalNote : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ArrivalNote",
                table: "StoreVisitEvents",
                type: "TEXT",
                maxLength: 500,
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ArrivalNote",
                table: "StoreVisitEvents");
        }
    }
}
