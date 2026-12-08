using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Migrations.VanAn
{
    /// <inheritdoc />
    public partial class TransactionClassification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransactionClassifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceType = table.Column<int>(type: "integer", nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Label = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InternalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ExternalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BuyerCustomerId = table.Column<Guid>(type: "uuid", nullable: true),
                    BuyerMemberId = table.Column<Guid>(type: "uuid", nullable: true),
                    AgreementRef = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    RuleVersion = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ClassifiedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsLatest = table.Column<bool>(type: "boolean", nullable: false),
                    SupersedesId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClassifiedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransactionClassifications", x => x.Id);
                    table.CheckConstraint("CK_TransactionClassifications_Amounts", "\"Amount\" >= 0 AND \"InternalAmount\" >= 0 AND \"ExternalAmount\" >= 0");
                    table.ForeignKey(
                        name: "FK_TransactionClassifications_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransactionClassifications_TenantLatest",
                table: "TransactionClassifications",
                columns: new[] { "TenantId", "IsLatest" });

            migrationBuilder.CreateIndex(
                name: "IX_TransactionClassifications_TenantSource",
                table: "TransactionClassifications",
                columns: new[] { "TenantId", "SourceType", "SourceId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TransactionClassifications");
        }
    }
}
