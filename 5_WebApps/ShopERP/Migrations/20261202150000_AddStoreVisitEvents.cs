using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <summary>
    /// Customer Context CC-W2 (2026-12-02): visit log SQLite-only (SRS D9/D16).
    /// Additive — 1 bảng mới + 3 index, không đụng bảng cũ.
    /// </summary>
    public partial class AddStoreVisitEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StoreVisitEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Confidence = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CustomerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DeviceId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    VehicleSessionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PlateNormalized = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    DedupeKey = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreVisitEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StoreVisitEvents_DedupeKey",
                table: "StoreVisitEvents",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoreVisitEvents_TenantId_CustomerId_OccurredAt",
                table: "StoreVisitEvents",
                columns: new[] { "TenantId", "CustomerId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StoreVisitEvents_TenantId_PlateNormalized_OccurredAt",
                table: "StoreVisitEvents",
                columns: new[] { "TenantId", "PlateNormalized", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "StoreVisitEvents");
        }
    }
}
