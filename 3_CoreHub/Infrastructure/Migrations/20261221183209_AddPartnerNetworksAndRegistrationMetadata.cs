using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPartnerNetworksAndRegistrationMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DesiredNetworkCode",
                table: "TenantRegistrations",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartnerType",
                table: "TenantRegistrations",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "RegionCode",
                table: "TenantRegistrations",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PartnerNetworkTenants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    NetworkId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantIdValue = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    TrustPlatformCredentials = table.Column<bool>(type: "boolean", nullable: false),
                    TrustHtxMemberCredentials = table.Column<bool>(type: "boolean", nullable: false),
                    TrustBusinessLicenseCredentials = table.Column<bool>(type: "boolean", nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RemovedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    StatusReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerNetworkTenants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PartnerNetworks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    RegionCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RegionName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ManagingHtxTenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActivatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    StatusReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerNetworks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerNetworkTenants_Tenant_Status",
                table: "PartnerNetworkTenants",
                columns: new[] { "TenantIdValue", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_PartnerNetworkTenants_Active_Network_Tenant",
                table: "PartnerNetworkTenants",
                columns: new[] { "NetworkId", "TenantIdValue" },
                unique: true,
                filter: "\"Status\" IN (1, 2, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerNetworks_Status_Region",
                table: "PartnerNetworks",
                columns: new[] { "Status", "RegionCode" });

            migrationBuilder.CreateIndex(
                name: "UX_PartnerNetworks_Code",
                table: "PartnerNetworks",
                column: "Code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PartnerNetworkTenants");

            migrationBuilder.DropTable(
                name: "PartnerNetworks");

            migrationBuilder.DropColumn(
                name: "DesiredNetworkCode",
                table: "TenantRegistrations");

            migrationBuilder.DropColumn(
                name: "PartnerType",
                table: "TenantRegistrations");

            migrationBuilder.DropColumn(
                name: "RegionCode",
                table: "TenantRegistrations");
        }
    }
}
