using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHtxAdmissionRuleSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HtxAdmissionRuleSets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AppliesToMembershipType = table.Column<int>(type: "integer", nullable: false),
                    RequiredVerificationLevel = table.Column<int>(type: "integer", nullable: true),
                    CapitalFeeMustBeSatisfied = table.Column<bool>(type: "boolean", nullable: false),
                    AllowedRegions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AllowedExpectedRoles = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    MaxActiveMembers = table.Column<int>(type: "integer", nullable: true),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HtxAdmissionRuleSets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HtxAdmissionRuleSets_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HtxAdmissionRuleSets_Tenant_Type_Effective",
                table: "HtxAdmissionRuleSets",
                columns: new[] { "TenantId", "AppliesToMembershipType", "EffectiveFrom" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HtxAdmissionRuleSets");
        }
    }
}
