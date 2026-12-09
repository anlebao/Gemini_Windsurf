using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessRegistrationAggregate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BusinessRegistrationCaseDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    R2Key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ExtractedJson = table.Column<string>(type: "text", nullable: true),
                    VerifiedByAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    VerifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    VerifiedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessRegistrationCaseDocuments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BusinessRegistrationCaseMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    FullName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CccdNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CapitalShare = table.Column<decimal>(type: "numeric(18,0)", precision: 18, scale: 0, nullable: true),
                    SharePercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    IsLegalRepresentative = table.Column<bool>(type: "boolean", nullable: false),
                    IsBeneficialOwner = table.Column<bool>(type: "boolean", nullable: false),
                    CccdFrontDocKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CccdBackDocKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessRegistrationCaseMembers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BusinessRegistrationCases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Form = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SubMode = table.Column<int>(type: "integer", nullable: false),
                    CaseMailAlias = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PortalDossierRef = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LinkedTenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProfileJson = table.Column<string>(type: "text", nullable: false),
                    DossierVersionNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IssuedTaxCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    IssuedGcnUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CloseReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessRegistrationCases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BusinessRegistrationCaseStatusHistories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromStatus = table.Column<int>(type: "integer", nullable: false),
                    ToStatus = table.Column<int>(type: "integer", nullable: false),
                    ByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessRegistrationCaseStatusHistories", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BizRegCaseDocuments_CaseId",
                table: "BusinessRegistrationCaseDocuments",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_BizRegCaseMembers_CaseId",
                table: "BusinessRegistrationCaseMembers",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessRegistrationCases_LinkedTenant",
                table: "BusinessRegistrationCases",
                column: "LinkedTenantId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessRegistrationCases_MailAlias",
                table: "BusinessRegistrationCases",
                column: "CaseMailAlias");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessRegistrationCases_Tenant_Status",
                table: "BusinessRegistrationCases",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_BizRegCaseStatusHistories_Case_At",
                table: "BusinessRegistrationCaseStatusHistories",
                columns: new[] { "CaseId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BusinessRegistrationCaseDocuments");

            migrationBuilder.DropTable(
                name: "BusinessRegistrationCaseMembers");

            migrationBuilder.DropTable(
                name: "BusinessRegistrationCases");

            migrationBuilder.DropTable(
                name: "BusinessRegistrationCaseStatusHistories");
        }
    }
}
