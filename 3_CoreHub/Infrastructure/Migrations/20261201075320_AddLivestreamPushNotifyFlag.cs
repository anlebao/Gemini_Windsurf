using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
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
                type: "boolean",
                nullable: false,
                defaultValue: true); // PU2: default ON — owner opt-out
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Livestream_PushNotify",
                table: "ShopFeatureSettings");
        }
    }
}
