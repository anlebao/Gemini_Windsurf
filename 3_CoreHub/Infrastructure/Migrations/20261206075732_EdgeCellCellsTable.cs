using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EdgeCellCellsTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Cells",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "edge"),
                    NatsLeafUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ApiBaseUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IngressRelayRoute = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SiteId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Provisioning"),
                    HealthStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Unknown"),
                    LastHealthCheck = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cells", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Cells_Code",
                table: "Cells",
                column: "Code",
                unique: true);

            // Edge-Cell S2-9 (2026-12-06): seed lab cell — mirrors cells.json entry
            // (dbId "ce11ce11-..." recorded in cells.json for registry↔DB traceability).
            migrationBuilder.InsertData(
                table: "Cells",
                columns: new[] { "Id", "Code", "Type", "NatsLeafUrl", "ApiBaseUrl", "IngressRelayRoute", "SiteId", "Status", "HealthStatus", "LastHealthCheck", "TenantId", "CreatedAt", "UpdatedAt", "IsDeleted" },
                columnTypes: new[] { "uuid", "character varying(100)", "character varying(20)", "character varying(500)", "character varying(500)", "character varying(500)", "character varying(100)", "character varying(20)", "character varying(20)", "timestamp without time zone", "uuid", "timestamp without time zone", "timestamp without time zone", "boolean" },
                values: new object[] {
                    new Guid("ce11ce11-0000-4000-8000-ce11ce11ce11"),
                    "cell-lab",
                    "edge",
                    null,
                    null,
                    "api-labcell.khachvip.online",
                    "lab-virtual",
                    "Provisioning",
                    "Unknown",
                    null,
                    Guid.Empty,  // platform sentinel
                    new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc),
                    new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc),
                    false
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Cells");
        }
    }
}
