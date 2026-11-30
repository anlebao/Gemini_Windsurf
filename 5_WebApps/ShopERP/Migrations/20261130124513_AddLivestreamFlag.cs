using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddLivestreamFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // LIVESTREAM (SRS G1/G3): flag per-tenant Livestream_Enabled.
            // NOTE: EF còn scaffold DropTable AppointmentOffering/Booking/BookingTenantConfig
            // (snapshot cũ trước khi 3 entity này bị Ignore trong OnModelCreating) — đã strip
            // thủ công: bảng cũ nếu tồn tại trong SQLite tenant là harmless-unused, KHÔNG drop
            // dữ liệu tenant trong migration tính năng.
            migrationBuilder.AddColumn<bool>(
                name: "Livestream_Enabled",
                table: "ShopFeatureSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Livestream_Enabled",
                table: "ShopFeatureSettings");
        }
    }
}
