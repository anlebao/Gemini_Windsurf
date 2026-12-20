using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVIPRankProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RankConfigVersion",
                table: "LoyaltyTenantConfigs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RankGoldThreshold",
                table: "LoyaltyTenantConfigs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RankPlatinumThreshold",
                table: "LoyaltyTenantConfigs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RankSilverThreshold",
                table: "LoyaltyTenantConfigs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TenantVIPProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CurrentRank = table.Column<int>(type: "integer", nullable: false),
                    RankComputedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RankConfigVersion = table.Column<int>(type: "integer", nullable: true),
                    BenefitOverridesJson = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    LastMissionEventAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantVIPProfiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TenantVIPProfiles_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TenantVIPProfiles_TenantId_CustomerId",
                table: "TenantVIPProfiles",
                columns: new[] { "TenantId", "CustomerId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TenantVIPProfiles");

            migrationBuilder.DropColumn(
                name: "RankConfigVersion",
                table: "LoyaltyTenantConfigs");

            migrationBuilder.DropColumn(
                name: "RankGoldThreshold",
                table: "LoyaltyTenantConfigs");

            migrationBuilder.DropColumn(
                name: "RankPlatinumThreshold",
                table: "LoyaltyTenantConfigs");

            migrationBuilder.DropColumn(
                name: "RankSilverThreshold",
                table: "LoyaltyTenantConfigs");
        }
    }
}
