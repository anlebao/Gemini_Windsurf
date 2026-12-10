using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerTaxCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TaxCode",
                table: "Customers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CollaboratorJoinRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CustomerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DesiredRole = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RejectionReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollaboratorJoinRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CollaboratorJoinRequests_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CollaboratorJoinRequests_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoopCapitalEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    MemberId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    AssetType = table.Column<int>(type: "INTEGER", nullable: false),
                    EffectiveAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CertificateRef = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RecordedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopCapitalEntries", x => x.Id);
                    table.CheckConstraint("CK_CoopCapitalEntries_Amount", "\"Amount\" <> 0");
                    table.ForeignKey(
                        name: "FK_CoopCapitalEntries_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoopCostEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Period = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Category = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopCostEntries", x => x.Id);
                    table.CheckConstraint("CK_CoopCostEntries_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_CoopCostEntries_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoopGovernanceTerms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    StartDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ResolutionRef = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopGovernanceTerms", x => x.Id);
                    table.CheckConstraint("CK_CoopGovernanceTerms_Dates", "\"EndDate\" IS NULL OR \"EndDate\" > \"StartDate\"");
                    table.ForeignKey(
                        name: "FK_CoopGovernanceTerms_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoopRevenueEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Period = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopRevenueEntries", x => x.Id);
                    table.CheckConstraint("CK_CoopRevenueEntries_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_CoopRevenueEntries_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DistributionResolutions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Period = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    TotalDistributable = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    FundAllocationPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    OtherFundPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    PatronagePoolPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    CapitalPoolPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    ResolutionRef = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    EffectiveDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    QuorumPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: true),
                    ApprovalPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: true),
                    MinutesRef = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    EnteredByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DistributionResolutions", x => x.Id);
                    table.CheckConstraint("CK_DistributionResolutions_Pcts", "\"FundAllocationPct\" >= 0 AND \"FundAllocationPct\" <= 1 AND \"OtherFundPct\" >= 0 AND \"OtherFundPct\" <= 1 AND \"PatronagePoolPct\" >= 0 AND \"PatronagePoolPct\" <= 1 AND \"CapitalPoolPct\" >= 0 AND \"CapitalPoolPct\" <= 1");
                    table.CheckConstraint("CK_DistributionResolutions_Total", "\"TotalDistributable\" >= 0");
                    table.ForeignKey(
                        name: "FK_DistributionResolutions_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HtxCommonFunds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DissolutionDisposition = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HtxCommonFunds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HtxDistributionConfigs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PatronagePoolMinPct = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    FundMinPctExternal = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    UsageWeight = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    LaborWeight = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EnteredByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HtxDistributionConfigs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HtxDistributionConfigs_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TransactionClassifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceType = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Label = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    InternalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ExternalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    BuyerCustomerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    BuyerMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    AgreementRef = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    RuleVersion = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ClassifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IsLatest = table.Column<bool>(type: "INTEGER", nullable: false),
                    SupersedesId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassifiedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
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

            migrationBuilder.CreateTable(
                name: "CoopGovernancePositions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TermId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    MemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ExternalName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    AppointedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EndReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopGovernancePositions", x => x.Id);
                    table.CheckConstraint("CK_CoopPositions_ExternalOnlyDirector", "\"Role\" = 3 OR \"ExternalName\" IS NULL");
                    table.CheckConstraint("CK_CoopPositions_SingleParty", "(\"MemberId\" IS NULL) <> (\"ExternalName\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_CoopGovernancePositions_CoopGovernanceTerms_TermId",
                        column: x => x.TermId,
                        principalTable: "CoopGovernanceTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CoopGovernancePositions_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoopDistributionRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Period = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ResolutionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    TotalDistributable = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    FundTrich = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    OtherTrich = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Remainder = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    PatronagePool = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    CapitalPool = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Undistributed = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    FormulaSnapshotJson = table.Column<string>(type: "text", nullable: false),
                    WarningsJson = table.Column<string>(type: "text", nullable: false),
                    ComputedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ComputedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PaidByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PayoutVoucherNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    PayoutJournalEntryId = table.Column<Guid>(type: "TEXT", nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopDistributionRuns", x => x.Id);
                    table.CheckConstraint("CK_CoopDistributionRuns_Amounts", "\"TotalDistributable\" >= 0 AND \"FundTrich\" >= 0 AND \"OtherTrich\" >= 0 AND \"PatronagePool\" >= 0 AND \"CapitalPool\" >= 0 AND \"Undistributed\" >= 0");
                    table.ForeignKey(
                        name: "FK_CoopDistributionRuns_DistributionResolutions_ResolutionId",
                        column: x => x.ResolutionId,
                        principalTable: "DistributionResolutions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CoopDistributionRuns_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FundEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    FundId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Period = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Basis = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    DocumentRef = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RecordedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundEntries", x => x.Id);
                    table.CheckConstraint("CK_FundEntries_Amount_NotZero", "\"Amount\" <> 0");
                    table.ForeignKey(
                        name: "FK_FundEntries_HtxCommonFunds_FundId",
                        column: x => x.FundId,
                        principalTable: "HtxCommonFunds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoopDistributionDetails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    RunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MemberId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MemberNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    WeightedShare = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    CapitalShare = table.Column<decimal>(type: "TEXT", precision: 9, scale: 6, nullable: false),
                    PatronageAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    CapitalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    WithheldAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    NetAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopDistributionDetails", x => x.Id);
                    table.CheckConstraint("CK_CoopDistributionDetails_Amounts", "\"PatronageAmount\" >= 0 AND \"CapitalAmount\" >= 0 AND (\"PatronageAmount\" + \"CapitalAmount\") > 0");
                    table.ForeignKey(
                        name: "FK_CoopDistributionDetails_CoopDistributionRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "CoopDistributionRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CoopDistributionDetails_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollaboratorJoinRequests_CustomerId",
                table: "CollaboratorJoinRequests",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CollaboratorJoinRequests_Tenant_Status",
                table: "CollaboratorJoinRequests",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_CollaboratorJoinRequests_ActiveReview",
                table: "CollaboratorJoinRequests",
                columns: new[] { "TenantId", "CustomerId", "DesiredRole" },
                unique: true,
                filter: "\"Status\" IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_CoopCapitalEntries_TenantEffective",
                table: "CoopCapitalEntries",
                columns: new[] { "TenantId", "EffectiveAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CoopCapitalEntries_TenantMember",
                table: "CoopCapitalEntries",
                columns: new[] { "TenantId", "MemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_CoopCostEntries_TenantPeriod",
                table: "CoopCostEntries",
                columns: new[] { "TenantId", "Period" });

            migrationBuilder.CreateIndex(
                name: "UX_CoopCostEntries_TenantCategoryRef",
                table: "CoopCostEntries",
                columns: new[] { "TenantId", "Category", "SourceRef" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoopDistributionDetails_RunId",
                table: "CoopDistributionDetails",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_CoopDistributionDetails_TenantMember",
                table: "CoopDistributionDetails",
                columns: new[] { "TenantId", "MemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_CoopDistributionRuns_ResolutionId",
                table: "CoopDistributionRuns",
                column: "ResolutionId");

            migrationBuilder.CreateIndex(
                name: "IX_CoopDistributionRuns_TenantPeriod",
                table: "CoopDistributionRuns",
                columns: new[] { "TenantId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_CoopPositions_TenantMember",
                table: "CoopGovernancePositions",
                columns: new[] { "TenantId", "MemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_CoopPositions_TermId",
                table: "CoopGovernancePositions",
                column: "TermId");

            migrationBuilder.CreateIndex(
                name: "IX_CoopGovernanceTerms_TenantId",
                table: "CoopGovernanceTerms",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_CoopRevenueEntries_TenantPeriod",
                table: "CoopRevenueEntries",
                columns: new[] { "TenantId", "Period" });

            migrationBuilder.CreateIndex(
                name: "UX_CoopRevenueEntries_TenantSourceRef",
                table: "CoopRevenueEntries",
                columns: new[] { "TenantId", "Source", "SourceRef" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DistributionResolutions_TenantPeriod",
                table: "DistributionResolutions",
                columns: new[] { "TenantId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_FundEntries_FundId",
                table: "FundEntries",
                column: "FundId");

            migrationBuilder.CreateIndex(
                name: "IX_FundEntries_Period",
                table: "FundEntries",
                column: "Period");

            migrationBuilder.CreateIndex(
                name: "IX_FundEntries_TenantId",
                table: "FundEntries",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "UX_HtxCommonFunds_TenantId",
                table: "HtxCommonFunds",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HtxDistributionConfigs_TenantEffective",
                table: "HtxDistributionConfigs",
                columns: new[] { "TenantId", "EffectiveFrom" });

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
                name: "CollaboratorJoinRequests");

            migrationBuilder.DropTable(
                name: "CoopCapitalEntries");

            migrationBuilder.DropTable(
                name: "CoopCostEntries");

            migrationBuilder.DropTable(
                name: "CoopDistributionDetails");

            migrationBuilder.DropTable(
                name: "CoopGovernancePositions");

            migrationBuilder.DropTable(
                name: "CoopRevenueEntries");

            migrationBuilder.DropTable(
                name: "FundEntries");

            migrationBuilder.DropTable(
                name: "HtxDistributionConfigs");

            migrationBuilder.DropTable(
                name: "TransactionClassifications");

            migrationBuilder.DropTable(
                name: "CoopDistributionRuns");

            migrationBuilder.DropTable(
                name: "CoopGovernanceTerms");

            migrationBuilder.DropTable(
                name: "HtxCommonFunds");

            migrationBuilder.DropTable(
                name: "DistributionResolutions");

            migrationBuilder.DropColumn(
                name: "TaxCode",
                table: "Customers");
        }
    }
}
