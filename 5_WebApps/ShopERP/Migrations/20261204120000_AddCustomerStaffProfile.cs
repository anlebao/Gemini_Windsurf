using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VanAn.ShopERP.Infrastructure;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <summary>
    /// CC-W4-V6-3 (2026-12-04): personel profil bilgisi — doğum yılı + ghi chü.
    /// Additive — 1 tablo + 1 unique index, başka tabloya dokunmaz. SQLite-only.
    /// </summary>
    [DbContext(typeof(ShopERPDbContext))]
    [Migration("20261204120000_AddCustomerStaffProfile")]
    public partial class AddCustomerStaffProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerStaffProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CustomerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    BirthYear = table.Column<int>(type: "INTEGER", nullable: true),
                    StaffNote = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerStaffProfiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerStaffProfiles_TenantId_CustomerId",
                table: "CustomerStaffProfiles",
                columns: new[] { "TenantId", "CustomerId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CustomerStaffProfiles");
        }
    }
}
