using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityCredentialsAndIssuers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CredentialIssuers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuerType = table.Column<int>(type: "integer", nullable: false),
                    TrustLevel = table.Column<int>(type: "integer", nullable: false),
                    TenantIdValue = table.Column<Guid>(type: "uuid", nullable: true),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    LegalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReviewNote = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CredentialIssuers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CredentialPresentations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetTenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CodeHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CredentialIdsJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ConsumedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ConsumedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConsentEvidenceReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CredentialPresentations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerCredentialEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CredentialId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<int>(type: "integer", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    MetadataJson = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCredentialEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerCredentialEvidences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CredentialId = table.Column<Guid>(type: "uuid", nullable: false),
                    VaultDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCredentialEvidences", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerCredentials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CredentialType = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IssuedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    SourceMemberId = table.Column<Guid>(type: "uuid", nullable: true),
                    MetadataJson = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCredentials", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CredentialIssuers_Tenant_Type_Status",
                table: "CredentialIssuers",
                columns: new[] { "TenantIdValue", "IssuerType", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_CredentialIssuers_Active_Platform",
                table: "CredentialIssuers",
                column: "IssuerType",
                unique: true,
                filter: "\"Status\" = 2 AND \"IssuerType\" = 1");

            migrationBuilder.CreateIndex(
                name: "UX_CredentialIssuers_Active_TenantType",
                table: "CredentialIssuers",
                columns: new[] { "IssuerType", "TenantIdValue" },
                unique: true,
                filter: "\"Status\" = 2 AND \"TenantIdValue\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CredentialPresentations_Customer_Status",
                table: "CredentialPresentations",
                columns: new[] { "CustomerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_CredentialPresentations_CodeHash",
                table: "CredentialPresentations",
                column: "CodeHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCredentialEvents_Credential_CreatedAt",
                table: "CustomerCredentialEvents",
                columns: new[] { "CredentialId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCredentialEvidences_CredentialId",
                table: "CustomerCredentialEvidences",
                column: "CredentialId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCredentialEvidences_VaultDocumentId",
                table: "CustomerCredentialEvidences",
                column: "VaultDocumentId");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerCredentialEvidences_Cred_Doc",
                table: "CustomerCredentialEvidences",
                columns: new[] { "CredentialId", "VaultDocumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCredentials_Customer_Type_Status",
                table: "CustomerCredentials",
                columns: new[] { "CustomerId", "CredentialType", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_CustomerCredentials_Active_CustomerTypeIssuer",
                table: "CustomerCredentials",
                columns: new[] { "CustomerId", "CredentialType", "IssuerId" },
                unique: true,
                filter: "\"Status\" = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CredentialIssuers");

            migrationBuilder.DropTable(
                name: "CredentialPresentations");

            migrationBuilder.DropTable(
                name: "CustomerCredentialEvents");

            migrationBuilder.DropTable(
                name: "CustomerCredentialEvidences");

            migrationBuilder.DropTable(
                name: "CustomerCredentials");
        }
    }
}
