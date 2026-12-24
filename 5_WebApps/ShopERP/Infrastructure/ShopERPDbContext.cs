using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Aggregates.ProductCostPriceAggregate;
using VanAn.Shared.Domain.Aggregates.CommunityFundAggregate;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserTenant = VanAn.Shared.Domain.Aggregates.UserAggregate.UserTenant;
using PermissionGroup = VanAn.Shared.Domain.Aggregates.UserAggregate.PermissionGroup;
using UserPermissionGroup = VanAn.Shared.Domain.Aggregates.UserAggregate.UserPermissionGroup;
using VanAn.CoreHub.Infrastructure.Configurations;
using VanAn.CoreHub.Infrastructure.DataProtection;
using VanAn.CoreHub.Infrastructure.ValueConverters;
using CoreOutboxMessage = VanAn.CoreHub.Infrastructure.OutboxMessage;

namespace VanAn.ShopERP.Infrastructure
{
    /// <summary>
    /// ShopERP-specific DbContext for SQLite database
    /// Handles orders, outbox messages, and local business data
    /// Implements IVanAnDbContext for decoupling from VanAnDbContext
    /// </summary>
    public class ShopERPDbContext(DbContextOptions<ShopERPDbContext> options) : DbContext(options), IVanAnDbContext
    {

        // Order-related tables
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }

        // Shop entity removed 2026-07-21 — Tenant is the single identity.

        // Outbox pattern tables
        public DbSet<CoreOutboxMessage> OutboxMessages { get; set; }
        // PR6A: interface contract only — Ignored in SQLite model (PG platform-owned, SRS v2.1 §5.1).
        public DbSet<PriorityPlanCatalog> PriorityPlanCatalogs { get; set; }
        public DbSet<PriorityCreditAccount> PriorityCreditAccounts { get; set; } // PR6C — PG-only, Ignored below
        public DbSet<PriorityStaffCheckinAudit> PriorityStaffCheckinAudits { get; set; } // PR6E — PG-only, Ignored below
        public DbSet<PriorityGiftCode> PriorityGiftCodes { get; set; } // PR6F — PG-only, Ignored below
        public DbSet<PriorityCreditLedger> PriorityCreditLedgerEntries { get; set; } // PR6C — PG-only
        public DbSet<PriorityCreditLot> PriorityCreditLots { get; set; } // PR6C — PG-only
        // PA-7: interface contract only — Ignored in SQLite model below (central PG-only).
        public DbSet<VanAn.CoreHub.Infrastructure.ProcessedSyncEvent> ProcessedSyncEvents { get; set; }
        // PA-10: interface contract only — Ignored in SQLite model (central PG-only mirror).
        public DbSet<VanAn.CoreHub.Infrastructure.CellReceipt> CellReceipts { get; set; }
        // PA-10: SQLITE-ONLY — per-cell receipt counter (config inline trong OnModelCreating).
        public DbSet<VanAn.CoreHub.Infrastructure.CellReceiptSequence> CellReceiptSequences { get; set; }

        // Local business tables
        public DbSet<Customer> Customers { get; set; }
        public DbSet<Product> Products { get; set; }
        public DbSet<Inventory> Inventories { get; set; }
        public DbSet<Ingredient> Ingredients { get; set; }
        public DbSet<Recipe> Recipes { get; set; }

        // VA-IIE Sprint B (2026-10-03): Shift Report + Variance + Alert Engine — ShopERP SQLite (per-tenant operational data).
        public DbSet<RecipeLine> RecipeLines { get; set; }
        public DbSet<Shift> Shifts { get; set; }
        public DbSet<InventoryCount> InventoryCounts { get; set; }
        public DbSet<ShiftAlert> ShiftAlerts { get; set; }
        public DbSet<TheoreticalConsumption> TheoreticalConsumptions { get; set; }
        // VA-IIE Phase 3-4 (2026-10-05): per-tenant config forecast + bot alert — ShopERP SQLite.
        public DbSet<VaIIeTenantConfig> VaIIeTenantConfigs { get; set; }

        // SRS v1.2 W6 tiếp (GĐ2, 2026-10-31): StockMovements — nguồn audit tồn kho.
        // SQLITE-ONLY: config inline trong OnModelCreating (KHÔNG qua shared IEntityConfiguration
        // — VanAnDbContext PG cũng scan assembly đó và sẽ tạo bảng thừa ở PG).
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.StockMovementEntity> StockMovements { get; set; }

        // Additional tables required by IVanAnDbContext (for Offline Mode)
        // NOTE: Accounting DbSets (AccountingEntries, JournalEntries, AuditLogs,
        // PendingInvoiceQueues, AccountCharts, PeriodClosingStatuses) removed —
        // accounting is always-online on PostgreSQL via IAccountingDbContext (ADR-001).
        // HKDBook removed (abstract base, ignored in OnModelCreating — never persisted).
        public DbSet<LoyaltyRewards> LoyaltyRewards { get; set; }
        public DbSet<LoyaltyIssuanceRecord> LoyaltyIssuanceRecords { get; set; }  // VALCN v2.0 Phase 1
        public DbSet<SocialCampaign> SocialCampaigns { get; set; }

        // Wave 5: Tenant management (required by IVanAnDbContext)
        public DbSet<Tenant> Tenants { get; set; }

        // Wave 0: DemoUser for BCrypt authentication
        public DbSet<DemoUser> Users { get; set; }

        // Wave 1 Phase 2: User-Tenant mapping for multi-tenancy
        public DbSet<UserTenant> UserTenants { get; set; }

        // Wave 6: Permission groups for bundle-based RBAC
        public DbSet<PermissionGroup> PermissionGroups { get; set; }
        public DbSet<UserPermissionGroup> UserPermissionGroups { get; set; }

        // Wave 14: API Keys for HMAC request signing
        public DbSet<ApiKey> ApiKeys { get; set; }

        // Wave 9: Push Subscriptions for Web Push notifications
        public DbSet<PushSubscription> PushSubscriptions { get; set; }

        // W3: VAS Account Chart reference data — moved to IAccountingDbContext (ADR-001)

        // W5: Period closing status persistence — moved to IAccountingDbContext (ADR-001)

        // Platform SystemAdmin: Platform-level users (cross-tenant, NOT tenant-scoped)
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.PlatformUser> PlatformUsers { get; set; }

        // KhachLink Full Flow W0: Shop feature toggle settings (tenant-scoped)
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.ShopFeatureSettingsEntity> ShopFeatureSettings { get; set; }

        // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — PG-only (Gateway). DbSet contract-only;
        // entities Ignored trong OnModelCreating (không bao giờ query từ ShopERP SQLite).
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.PickupCodeCounterEntity> PickupCodeCounters { get; set; }
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.PickupCodeRecordEntity> PickupCodeRecords { get; set; }

        // LIVESTREAM (SRS G3): phiên live — PG-only (Gateway). DbSet contract-only;
        // entity Ignored trong OnModelCreating (không query từ ShopERP SQLite).
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.LivestreamSessionEntity> LivestreamSessions { get; set; }

        // Phase 1 (Multi-VPS Checkout): ShopERP hosting instances (platform-level, NOT tenant-scoped)
        public DbSet<ShopInstance> ShopInstances { get; set; }

        // Edge-Cell S2-9 (2026-12-06): Cell fleet registry — PG-only (Gateway source of truth).
        // DbSet contract-only cho IVanAnDbContext; entity Ignored trong OnModelCreating
        // (cell CHẠY ShopERP — registry sống ở control plane, không replicate xuống cell).
        public DbSet<Cell> Cells { get; set; }

        // Phase 6: FeaturedProduct is PG-only — ShopERP SQLite ignores this entity (see OnModelCreating).
        // DbSet exists to satisfy IVanAnDbContext interface contract; never queried from ShopERP.
        public DbSet<FeaturedProduct> FeaturedProducts { get; set; }

        // Phase 5: CampaignPushJob + PushNotificationDelivery are PG-only (Gateway).
        // DbSet exists to satisfy IVanAnDbContext interface contract; never queried from ShopERP.
        public DbSet<CampaignPushJob> CampaignPushJobs { get; set; }
        public DbSet<PushNotificationDelivery> PushNotificationDeliveries { get; set; }

        // Notification Hub (2026-10-15): TenantNotification PG-only (Gateway).
        // DbSet exists to satisfy IVanAnDbContext interface contract; ShopERP đọc qua Gateway API.
        public DbSet<TenantNotification> TenantNotifications { get; set; }

        // Issue #195 (2026-10-19): Order flow profiles PG-only (Gateway — ShopERP đọc qua
        // Gateway tenant API). DbSet contract-only; entities Ignored in OnModelCreating.
        public DbSet<OrderFlowProfile> OrderFlowProfiles { get; set; }
        public DbSet<OrderFlowStep> OrderFlowSteps { get; set; }

        // VOICE SERVICE C3 (2026-11-11): VoiceTenantConfig PG-only (Gateway source of truth —
        // /admin/voice đọc/ghi qua Gateway admin API). DbSet contract-only; Ignored bên dưới.
        public DbSet<VoiceTenantConfig> VoiceTenantConfigs { get; set; }

        // UNIVERSAL AI ASSISTANT W1 (2026-11-22): AssistantLink PG-only (Gateway source of
        // truth — slug resolution + owner management qua Gateway API). DbSet contract-only.
        public DbSet<AssistantLink> AssistantLinks { get; set; }

        // TRACK A T2 (2026-12-02): Outlet PG-only (control-plane — tax reporting). DbSet
        // contract-only cho IVanAnDbContext; Ignored bên dưới — không replicate POS/kitchen.
        public DbSet<Outlet> Outlets { get; set; }

        // Issue #195: lịch sử trạng thái đơn — bảng THẬT trong SQLite (ghi tại
        // OrderWorkflowService khi transition ở ShopERP; timeline UI đọc local).
        public DbSet<OrderStatusHistory> OrderStatusHistories { get; set; }

        // Loyalty-B: Redemption system — ShopERP SQLite (tenant-scoped business data).
        public DbSet<RedemptionCatalogItem> RedemptionCatalogItems { get; set; }
        public DbSet<RedemptionRecord> RedemptionRecords { get; set; }
        public DbSet<Voucher> Vouchers { get; set; }
        // Loyalty-C WS-B: Gamification framework
        public DbSet<Mission> Missions { get; set; }
        public DbSet<MissionCompletion> MissionCompletions { get; set; }
        // WS-2: Promo campaign system — bulk marketing push with per-recipient tracking
        public DbSet<PromoCampaign> PromoCampaigns { get; set; }
        public DbSet<PromoCampaignRecipient> PromoCampaignRecipients { get; set; }

        // Community Commerce Sprint 0 (v1.2: 11 DbSet) — PG-only on Gateway.
        // DbSet exists to satisfy IVanAnDbContext interface contract; never queried from ShopERP SQLite.
        // v1.3: Community entities are PG-only (cross-tenant nature, avoid 300K SQLite files migration).
        public DbSet<CommunityRole> CommunityRoles { get; set; }
        public DbSet<DeliveryTask> DeliveryTasks { get; set; }
        public DbSet<DeliveryTracking> DeliveryTrackings { get; set; }
        public DbSet<Conversation> Conversations { get; set; }
        public DbSet<ConversationParticipant> ConversationParticipants { get; set; } // Realtime Platform P2 (PG-only)
        public DbSet<ConversationActionLink> ConversationActionLinks { get; set; } // I4 (PG-only — ignored below)
        public DbSet<Booking> Bookings { get; set; } // Booking scheduling (PG-only — ignored below)
        public DbSet<BookingTenantConfig> BookingTenantConfigs { get; set; } // I4.5 (PG-only — ignored below)
        public DbSet<AppointmentOffering> AppointmentOfferings { get; set; } // I4.5 (PG-only — ignored below)
        public DbSet<Message> Messages { get; set; }
        public DbSet<SalesReferral> SalesReferrals { get; set; }
        public DbSet<WalletTransaction> WalletTransactions { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalRequest> WithdrawalRequests { get; set; } // Settlement Batch-3 (TC-09) — PG-only, Ignored below
        public DbSet<VanAn.Shared.Domain.Aggregates.WalletAggregate.TncnWithholding> TncnWithholdings { get; set; } // A1 TNCN — PG-only, Ignored below
        public DbSet<VanAn.Shared.Domain.Aggregates.PaymentAggregate.PaymentProviderConfig> PaymentProviderConfigs { get; set; } // A3 — PG-only, Ignored below
        public DbSet<VanAn.Shared.Domain.Aggregates.PaymentAggregate.GatewayPayment> GatewayPayments { get; set; } // A3 — PG-only, Ignored below
        public DbSet<PriorityMembership> PriorityMemberships { get; set; } // PR3B — PG-only (customer-global), Ignored below
        public DbSet<PrioritySubscription> PrioritySubscriptions { get; set; } // PR3B — PG-only, Ignored below
        public DbSet<PriorityConciergeCallGrant> PriorityConciergeCallGrants { get; set; } // PR4A — PG-only, Ignored below
        public DbSet<VanAn.Shared.Domain.Aggregates.DocumentAggregate.DocumentTemplate> DocumentTemplates { get; set; } // B4 — PG-only, Ignored below
        public DbSet<VanAn.Shared.Domain.Aggregates.DocumentAggregate.GeneratedDocument> GeneratedDocuments { get; set; } // B4 — PG-only, Ignored below
        public DbSet<ProductReferralConfig> ProductReferralConfigs { get; set; }
        public DbSet<AppInstallAttribution> AppInstallAttributions { get; set; }
        public DbSet<DeviceRegistration> DeviceRegistrations { get; set; }
        public DbSet<FraudFlag> FraudFlags { get; set; }

        // Sprint 7 — Commerce Mode Toggle (3 new DbSets — IVanAnDbContext interface)
        public DbSet<SystemSetting> SystemSettings { get; set; }
        public DbSet<ProductCostPrice> ProductCostPrices { get; set; }
        public DbSet<CommunityFundSpendRecord> CommunityFundSpendRecords { get; set; }

        // Loyalty Alliance System — PG-only (Gateway VanAnDbContext). ShopERP SQLite ignores these entities.
        // DbSet declarations remain for IVanAnDbContext interface contract; entities are Ignored in OnModelCreating.
        public DbSet<LoyaltyGlobalConfig> LoyaltyGlobalConfigs { get; set; }
        public DbSet<LoyaltyTenantConfig> LoyaltyTenantConfigs { get; set; }
        public DbSet<AllianceWallet> AllianceWallets { get; set; }
        public DbSet<AllianceTransaction> AllianceTransactions { get; set; }
        // Loyalty Alliance Phase 5 (P0.2): MAPPED in ShopERP SQLite (unlike the Alliance
        // siblings above) — RedemptionService writes reconcile cases here via IVanAnDbContext
        // when an Alliance deduction can't be compensated. Tenant-scoped; surfaced at
        // /admin/loyalty-reconcile.
        public DbSet<LoyaltyReconcileCase> LoyaltyReconcileCases { get; set; }

        // KhachLink Profile Contextual UX v2: customer context-card dismissals — SQLite-mapped
        // (per-tenant, customer-facing). Config via CustomerContextDismissalConfiguration.
        public DbSet<VanAn.CoreHub.Infrastructure.Entities.CustomerContextDismissalEntity> CustomerContextDismissals { get; set; }

        // #100: KhachLink home page section toggles — GLOBAL (PG-only, ignored in ShopERP SQLite)
        public DbSet<KhachLinkHomeSettings> KhachLinkHomeSettings { get; set; }

        // #126: Guard QR Verification — PG-only (Gateway), ignored in ShopERP SQLite
        public DbSet<VehicleSession> VehicleSessions { get; set; }
        public DbSet<GuardScanLog> GuardScanLogs { get; set; }

        // Guard Offline-First (2026-12-03): PG-only (Gateway), ignored in ShopERP SQLite
        public DbSet<GuardDevice> GuardDevices { get; set; }
        public DbSet<GuardToken> GuardTokens { get; set; }
        public DbSet<ParkingCamera> ParkingCameras { get; set; }
        public DbSet<ParkingEdgeAgent> ParkingEdgeAgents { get; set; }
        public DbSet<DeliveryEvidence> DeliveryEvidences { get; set; }

        // Customer Context CC-W2 (2026-12-02): visit log — LOCAL ShopERP SQLite (D9).
        // Không sync sang PG; "lần thứ N" đếm tại chỗ.
        public DbSet<StoreVisitEvent> StoreVisitEvents { get; set; }

        // VS2 (venue-slots): registry bàn/phòng/ghế — LOCAL ShopERP SQLite (D1).
        // Trạng thái không lưu; derive từ Orders.SlotCode + Status/PaymentStatus.
        public DbSet<VenueSlot> VenueSlots { get; set; }
        public DbSet<VipStaffAssignment> VipStaffAssignments { get; set; } // PR-D: nhân viên phục vụ VIP — SQLite-only
        public DbSet<PriorityBootstrapToken> PriorityBootstrapTokens { get; set; } // PR-B: magic QR onboarding bootstrap — SQLite-only

        // PR2A (VanAn Priority, A1): visit session canonical — LOCAL ShopERP SQLite.
        // PG VanAnDbContext Ignore whole entity; no Customer FK (A13 logical reference).
        public DbSet<PriorityVisitSession> PriorityVisitSessions { get; set; }

        // PR2B (task card §3.2): staff Web Push subscriptions — LOCAL ShopERP SQLite.
        // Owner = DemoUser.Id (logical, no FK); payload+UA encrypted at rest.
        public DbSet<StaffPushSubscription> StaffPushSubscriptions { get; set; }

        // CC-W4-V6-3: personel profil bilgisi (doğum yılı + ghi chü) — SQLite-only.
        public DbSet<CustomerStaffProfile> CustomerStaffProfiles { get; set; }

        // Customer Context CC-W3 (2026-12-02): nhãn gu + sự cố (nội bộ) — SQLite-only.
        public DbSet<CustomerPreferenceLabel> CustomerPreferenceLabels { get; set; }
        public DbSet<CustomerIncident> CustomerIncidents { get; set; }

        // BREAKFAST COMBO MVP — BC1 (SRS_Breakfast_Combo_MVP_v1.0): ledger gói suất
        // trả trước — SQLite-only, ownership ShopERP (D2). PG: Ignored trong VanAnDbContext.
        public DbSet<ComboTemplate> ComboTemplates { get; set; }
        public DbSet<CustomerCombo> CustomerCombos { get; set; }
        public DbSet<ComboRedemption> ComboRedemptions { get; set; }

        // KhachLink Multi-Profile R1: PG-only (Gateway), ignored in ShopERP SQLite
        public DbSet<VanAn.Shared.Domain.Aggregates.KhachLinkAggregate.KhachLinkInstance> KhachLinkInstances { get; set; }

        // Domain Reseller R1: PG-only (Gateway), ignored in ShopERP SQLite
        public DbSet<VanAn.Shared.Domain.Aggregates.DomainResellerAggregate.TenantDomain> TenantDomains { get; set; }

        // VA-FI-MVP2 (2026-08-21): BusinessProfile is PG-only (Gateway source of truth for accounting config).
        // DbSet exists to satisfy IVanAnDbContext interface contract; entity is Ignored in OnModelCreating.
        // ShopERP accesses BusinessProfile via HTTP proxy to FinancialIntelligenceController (no direct DbContext).
        public DbSet<BusinessProfile> BusinessProfiles { get; set; }

        // Crawl-to-Onboard Pipeline (2026-08-25): TenantClaimRequest + CrawlSource are PG-only
        // (Gateway source of truth per Option C). DbSets exist for IVanAnDbContext interface contract;
        // entities are Ignored in OnModelCreating (never queried from ShopERP SQLite).
        public DbSet<TenantClaimRequest> TenantClaimRequests { get; set; }
        public DbSet<CrawlSource> CrawlSources { get; set; }

        // PR2D (VanAn Priority service fee): CANONICAL store (owner writes qua
        // /settings/priority). PG replica syncs up via "vanan.shoperp.priority.config.changed".
        public DbSet<TenantPriorityConfig> TenantPriorityConfigs { get; set; }

        // PR2E (VanAn Priority VIP profile): CANONICAL store — thin rank snapshot over
        // loyalty (Silo per-tenant). 1 row per (TenantId, CustomerId).
        public DbSet<TenantVIPProfile> TenantVIPProfiles { get; set; }

        // Business Registration Automation (BR-1): PG-only (Gateway source of truth).
        // DbSets exist for IVanAnDbContext interface contract; entities are Ignored in OnModelCreating.
        public DbSet<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase> BusinessRegistrationCases { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.CaseMember> BusinessRegistrationCaseMembers { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.CaseDocument> BusinessRegistrationCaseDocuments { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.CaseStatusHistory> BusinessRegistrationCaseStatusHistories { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.RegistrationMail> BusinessRegistrationMails { get; set; }

        // GTM Drill Machine W2 (2026-09-08, D3): TenantRegistration is PG-only
        // (Gateway source of truth per Option C). DbSet exists for IVanAnDbContext interface contract;
        // entity is Ignored in OnModelCreating (never queried from ShopERP SQLite).
        public DbSet<TenantRegistration> TenantRegistrations { get; set; }

        // Membership Infrastructure (2026-09-29): Membership tables are PG-only (Gateway source of truth — A3).
        // DbSets exist for IVanAnDbContext interface contract; entities are Ignored in OnModelCreating
        // (never queried from ShopERP SQLite). ShopERP truy cập qua MembershipApiClient (Owner JWT).
        public DbSet<MembershipApplication> MembershipApplications { get; set; }
        public DbSet<Member> Members { get; set; }
        public DbSet<ConsentRecord> ConsentRecords { get; set; }
        public DbSet<HtxProfile> HtxProfiles { get; set; }
        public DbSet<MembershipDocument> MembershipDocuments { get; set; }
        public DbSet<HtxAdmissionRuleSet> HtxAdmissionRuleSets { get; set; }
        // DV-1 (2026-12-10): PG-only vault — DbSet để satisfy IVanAnDbContext, Ignored trong model.
        public DbSet<VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate.CustomerIdentityDocument> CustomerIdentityDocuments { get; set; }

        // PR1A (VanAn Priority): PG-only consent engine — DbSets satisfy IVanAnDbContext,
        // entities are Ignored in OnModelCreating; consent/sharing must never replicate to SQLite.
        public DbSet<ConsentPurpose> ConsentPurposes { get; set; }
        public DbSet<CustomerConsent> CustomerConsents { get; set; }
        public DbSet<SharingGrant> SharingGrants { get; set; }

        // PR1C (VanAn Priority): PG-only privacy rights + access audit — DbSets satisfy
        // IVanAnDbContext, entities are Ignored in OnModelCreating; privacy data must
        // never replicate to SQLite.
        public DbSet<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.PrivacyRequest> PrivacyRequests { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.DataAccessAudit> DataAccessAudits { get; set; }
        public DbSet<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.CustomerPrivacySetting> CustomerPrivacySettings { get; set; }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            // Global convention for all ValueObject<T> types - EF Core 8 proper 2-way converters
            // All converters now use separate classes for consistency
            // MUST match VanAnDbContext conventions for Strongly Typed IDs

            _ = configurationBuilder.Properties<AccountingEntryId>()
                .HaveConversion<AccountingEntryIdConverter>();

            _ = configurationBuilder.Properties<TenantId>()
                .HaveConversion<TenantIdConverter>();

            _ = configurationBuilder.Properties<Money>()
                .HaveConversion<MoneyConverter>();

            _ = configurationBuilder.Properties<AccountingPeriod>()
                .HaveConversion<AccountingPeriodConverter>();

            _ = configurationBuilder.Properties<AccountingBookType>()
                .HaveConversion<AccountingBookTypeConverter>();

            _ = configurationBuilder.Properties<LeadId>()
                .HaveConversion<LeadIdConverter>();

            _ = configurationBuilder.Properties<CustomerId>()
                .HaveConversion<CustomerIdConverter>();

            _ = configurationBuilder.Properties<ProductId>()
                .HaveConversion<ProductIdConverter>();

            _ = configurationBuilder.Properties<IngredientId>()
                .HaveConversion<IngredientIdConverter>();

            _ = configurationBuilder.Properties<RecipeId>()
                .HaveConversion<RecipeIdConverter>();

            _ = configurationBuilder.Properties<InventoryId>()
                .HaveConversion<InventoryIdConverter>();

            _ = configurationBuilder.Properties<OrderId>()
                .HaveConversion<OrderIdConverter>();

            _ = configurationBuilder.Properties<OrderStatusId>()
                .HaveConversion<OrderStatusIdConverter>();

            _ = configurationBuilder.Properties<OrderItemId>()
                .HaveConversion<OrderItemIdConverter>();

            _ = configurationBuilder.Properties<JournalEntryId>()
                .HaveConversion<JournalEntryIdConverter>();

            _ = configurationBuilder.Properties<ElectronicInvoiceId>()
                .HaveConversion<ElectronicInvoiceIdConverter>();

            _ = configurationBuilder.Properties<InvoiceItemId>()
                .HaveConversion<InvoiceItemIdConverter>();
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // === GLOBAL IGNORES ===
            // AccountingPeriod is a value object (record) used as computed property
            // It should never be mapped as a separate entity
            _ = modelBuilder.Ignore<AccountingPeriod>();

            // HKDBook is an abstract base class for dynamic report generation
            // It's not meant to be persisted as an entity
            _ = modelBuilder.Ignore<HKDBook>();
            _ = modelBuilder.Ignore<GenericHKDBook>();

            // Phase 6: FeaturedProductId is a value object — never mapped as a separate entity
            _ = modelBuilder.Ignore<FeaturedProductId>();

            // Apply configurations from CoreHub assembly via assembly scanning
            // This avoids direct reference to CoreHub.Infrastructure.Configurations
            System.Reflection.Assembly coreHubAssembly = typeof(CoreOutboxMessage).Assembly;
            _ = modelBuilder.ApplyConfigurationsFromAssembly(coreHubAssembly,
                t => t.Name.EndsWith("Configuration") && t.GetInterface(nameof(IEntityConfiguration)) != null);

            // Customer Context CC-W2 (2026-12-02): StoreVisitEvent — SQLite-only entity.
            // Configured explicitly here (not via assembly scan) because the entity lives in the
            // ShopERP SQLite model and is Ignored in the Gateway PG model.
            _ = modelBuilder.Entity<StoreVisitEvent>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Property(e => e.Source).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.Confidence).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.DeviceId).HasMaxLength(64);
                _ = b.Property(e => e.PlateNormalized).HasMaxLength(20);
                _ = b.Property(e => e.DedupeKey).HasMaxLength(160).IsRequired();
                _ = b.Property(e => e.ArrivalNote).HasMaxLength(500);
                _ = b.HasIndex(e => e.DedupeKey).IsUnique();
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId, e.OccurredAt });
                _ = b.HasIndex(e => new { e.TenantId, e.PlateNormalized, e.OccurredAt });
                // PR2A (A7): nullable logical link → PriorityVisitSession (không FK cross-db).
                _ = b.HasIndex(e => e.PrioritySessionId);
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("StoreVisitEvents");
            });

            // VS2 (venue-slots): registry bàn/phòng/ghế — SQLite-only (D1).
            // Code unique per tenant chỉ trong row chưa soft-delete; IsActive vẫn giữ code.
            _ = modelBuilder.Entity<VenueSlot>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Ignore(e => e.VenueSlotId);   // Single-Identity: VO — không cột DB
                _ = b.Property(e => e.Code).HasMaxLength(16).IsRequired();
                _ = b.Property(e => e.Label).HasMaxLength(64);
                _ = b.Property(e => e.Tier).HasConversion<int>();
                _ = b.HasIndex(e => new { e.TenantId, e.Code })
                    .IsUnique()
                    .HasFilter("\"IsDeleted\" = 0");
                _ = b.HasIndex(e => new { e.TenantId, e.IsActive, e.SortOrder });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("VenueSlots");
            });

            // PR-D (VIP ops flow): VipStaffAssignment — unique (tenant, staff), query filter chuẩn.
            _ = modelBuilder.Entity<VipStaffAssignment>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.HasIndex(e => new { e.TenantId, e.StaffUserId })
                    .IsUnique()
                    .HasFilter("\"IsDeleted\" = 0");
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("VipStaffAssignments");
            });

            // PR-B (magic QR onboarding): bootstrap token — hash lookup unique-when-set,
            // consume query theo hash. TTL + single-use enforce ở service layer.
            _ = modelBuilder.Entity<PriorityBootstrapToken>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Property(e => e.TokenHash).HasMaxLength(PriorityBootstrapToken.TokenHashLength);
                _ = b.Property(e => e.PlanCode).HasMaxLength(PriorityBootstrapToken.PlanCodeMaxLength);
                _ = b.HasIndex(e => e.TokenHash);
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("PriorityBootstrapTokens");
            });

            // PR2A (VanAn Priority): visit session — SQLite-only, tenant-scoped (A1/A6).
            // One open session per (tenant, customer) via unique nullable OpenSessionKey
            // (SQLite unique index allows multiple NULLs). IdempotencyKey unique-when-set.
            _ = modelBuilder.Entity<PriorityVisitSession>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Ignore(e => e.PriorityVisitSessionId);   // Single-Identity: VO — không cột DB
                _ = b.Property(e => e.CheckInMethod).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.EndReason).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.OpenSessionKey).HasMaxLength(100);
                _ = b.Property(e => e.IdempotencyKey).HasMaxLength(100);
                _ = b.Property(e => e.CheckInSource).HasMaxLength(20); // PR6B CI-B
                _ = b.HasIndex(e => e.OpenSessionKey).IsUnique();
                _ = b.HasIndex(e => e.IdempotencyKey).IsUnique();
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId, e.CheckedInAt });
                _ = b.HasIndex(e => new { e.TenantId, e.Status, e.ExpiresAt });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("PriorityVisitSessions");
            });

            // PR2B (task card §3.2): staff push subscriptions — SQLite-only, tenant-scoped.
            // EndpointHash (SHA256 endpoint) cho lookup/idempotency; SubscriptionJson +
            // UserAgent encrypted at rest (push keys là secret). Unique (Tenant,Staff,Hash).
            _ = modelBuilder.Entity<StaffPushSubscription>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Ignore(e => e.StaffPushSubscriptionId);  // Single-Identity: VO — không cột DB
                _ = b.Property(e => e.EndpointHash).HasMaxLength(64).IsRequired();
                _ = b.Property(e => e.SubscriptionJson)
                    .IsRequired()
                    .HasConversion(new EncryptedStringConverter(
                        DataProtectionProviderAccessor.CreateProtector("StaffPushSubscription.SubscriptionJson")));
                _ = b.Property(e => e.UserAgent)
                    .HasConversion(new EncryptedStringConverter(
                        DataProtectionProviderAccessor.CreateProtector("StaffPushSubscription.UserAgent")));
                _ = b.HasIndex(e => new { e.TenantId, e.StaffUserId, e.EndpointHash }).IsUnique();
                _ = b.HasIndex(e => new { e.TenantId, e.StaffUserId, e.IsActive });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("StaffPushSubscriptions");
            });

            // Customer Context CC-W3 (2026-12-02): nhãn gu + sự cố — SQLite-only.
            _ = modelBuilder.Entity<CustomerPreferenceLabel>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.ProposedBy).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.Label).HasMaxLength(100).IsRequired();
                _ = b.Property(e => e.Value).HasMaxLength(200);
                _ = b.Property(e => e.Evidence).HasMaxLength(300).IsRequired();
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId, e.Status });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("CustomerPreferenceLabels");
            });

            // CC-W4-V6-3: personel profili — müşteri başına tek satır.
            _ = modelBuilder.Entity<CustomerStaffProfile>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Property(e => e.StaffNote).HasMaxLength(500);
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId }).IsUnique();
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("CustomerStaffProfiles");
            });

            _ = modelBuilder.Entity<CustomerIncident>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Property(e => e.Category).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.Severity).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.Description).HasMaxLength(500).IsRequired();
                _ = b.Property(e => e.ResolutionNote).HasMaxLength(500);
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId, e.OpenedAt });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("CustomerIncidents");
            });

            // BREAKFAST COMBO MVP — BC1: combo ledger — SQLITE-ONLY (inline, không shared config).
            _ = modelBuilder.Entity<ComboTemplate>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Ignore(e => e.ComboTemplateId);   // Single-Identity: business key VO — không cột DB
                _ = b.Property(e => e.Name).HasMaxLength(200).IsRequired();
                _ = b.Property(e => e.Price).HasPrecision(18, 2);
                _ = b.HasIndex(e => new { e.TenantId, e.IsActive });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("ComboTemplates");
            });
            _ = modelBuilder.Entity<CustomerCombo>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Ignore(e => e.CustomerComboId);
                _ = b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
                _ = b.Property(e => e.TemplateName).HasMaxLength(200).IsRequired();
                _ = b.Property(e => e.ProductName).HasMaxLength(200);
                _ = b.Property(e => e.PaidPrice).HasPrecision(18, 2);
                _ = b.Property(e => e.AccessCode).HasMaxLength(64).IsRequired();
                _ = b.HasIndex(e => new { e.TenantId, e.AccessCode }).IsUnique();
                _ = b.HasIndex(e => new { e.TenantId, e.CustomerId });
                _ = b.HasIndex(e => e.PurchaseOrderId).IsUnique(); // activation idempotency anchor (T9/T13)
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("CustomerCombos");
            });
            _ = modelBuilder.Entity<ComboRedemption>(b =>
            {
                _ = b.HasKey(e => e.Id);
                _ = b.Ignore(e => e.ComboRedemptionId);
                _ = b.Property(e => e.IdempotencyKey).HasMaxLength(80).IsRequired();
                _ = b.HasIndex(e => new { e.TenantId, e.IdempotencyKey }).IsUnique(); // T5 — retry-safe
                _ = b.HasIndex(e => new { e.CustomerComboId, e.RedeemedAt });
                _ = b.HasQueryFilter(e => !e.IsDeleted);
                _ = b.ToTable("ComboRedemptions");
            });

            // Community Commerce Sprint 0 (F8 fix 2026-07-26): 11 community entities are PG-only (v1.3).
            // DbSet declarations remain for IVanAnDbContext interface contract, but entities are Ignored
            // in the SQLite model so EF Core does not map them to non-existent SQLite tables.
            // Any query against these DbSets from ShopERP will fail-fast with "entity not in model"
            // rather than runtime SQL error against a missing table.
            // NOTE: These Ignore() calls MUST be after ApplyConfigurationsFromAssembly — otherwise
            // the CoreHub configurations (CommunityRoleConfiguration, etc.) re-add the entities to the model.
            _ = modelBuilder.Ignore<CommunityRole>();
            _ = modelBuilder.Ignore<DeliveryTask>();
            _ = modelBuilder.Ignore<DeliveryTracking>();
            _ = modelBuilder.Ignore<DeliveryEvidence>(); // D1 — PG-only (Gateway)
            _ = modelBuilder.Ignore<ParkingEdgeAgent>(); // B1 — PG-only (Gateway edge LAN agents)
            _ = modelBuilder.Ignore<Conversation>();
            _ = modelBuilder.Ignore<ConversationParticipant>();
            _ = modelBuilder.Ignore<ConversationActionLink>(); // I4 — PG-only (Gateway)
            _ = modelBuilder.Ignore<Booking>(); // Booking scheduling — PG-only (Gateway)
            _ = modelBuilder.Ignore<BookingTenantConfig>(); // I4.5 — PG-only (Gateway)
            _ = modelBuilder.Ignore<AppointmentOffering>(); // I4.5 — PG-only (Gateway)
            _ = modelBuilder.Ignore<Cell>(); // Edge-Cell S2-9 — fleet registry is PG-only (Gateway)
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.ProcessedSyncEvent>(); // PA-7 — ingest dedup ledger is central PG-only
            _ = modelBuilder.Ignore<PriorityPlanCatalog>(); // PR6A — PG platform-owned (SRS v2.1 §5.1)
            _ = modelBuilder.Ignore<PriorityCreditAccount>(); // PR6C — PG-only (SRS v2.2)
            _ = modelBuilder.Ignore<PriorityStaffCheckinAudit>(); // PR6E — PG-only
            _ = modelBuilder.Ignore<PriorityGiftCode>(); // PR6F — PG-only
            _ = modelBuilder.Ignore<PriorityCreditLedger>(); // PR6C — PG-only
            _ = modelBuilder.Ignore<PriorityCreditLot>(); // PR6C — PG-only
            _ = modelBuilder.Ignore<PriorityPlanCatalogId>();
            // PR6A: credential + partner-network entities are Gateway PG-only (leak vào model qua
            // ApplyConfigurationsFromAssembly) — never queried from ShopERP SQLite.
            _ = modelBuilder.Ignore<CredentialIssuer>();
            _ = modelBuilder.Ignore<CredentialPresentation>();
            _ = modelBuilder.Ignore<CustomerCredential>();
            _ = modelBuilder.Ignore<CustomerCredentialEvent>();
            _ = modelBuilder.Ignore<CustomerCredentialEvidence>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate.PartnerNetwork>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate.PartnerNetworkTenant>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.CellReceipt>(); // PA-10 — receipt↔voucher mirror is central PG-only

            // PA-10: SQLITE-ONLY — per-cell receipt counter (RC-<cellcode>-<seq>).
            // Increment staged cùng change tracker với order update → atomic commit → gap-free.
            _ = modelBuilder.Entity<VanAn.CoreHub.Infrastructure.CellReceiptSequence>(entity =>
            {
                entity.ToTable("CellReceiptSequences");
                entity.HasKey(e => e.CellCode);
                entity.Property(e => e.CellCode).HasMaxLength(100).IsRequired();
                entity.Property(e => e.NextValue).IsRequired();
            });
            // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — PG-only (Gateway), không tạo bảng SQLite
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.PickupCodeCounterEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.PickupCodeRecordEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.LivestreamSessionEntity>(); // LIVESTREAM — PG-only (Gateway)
            _ = modelBuilder.Ignore<Message>();
            _ = modelBuilder.Ignore<SalesReferral>();
            _ = modelBuilder.Ignore<WalletTransaction>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalRequest>(); // TC-09 — wallet ledger is PG-only
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.WalletAggregate.TncnWithholding>(); // A1 — TNCN withholding is PG-only
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PaymentAggregate.PaymentProviderConfig>(); // A3 — gateway config is PG-only
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PaymentAggregate.GatewayPayment>(); // A3 — payment links are PG-only
            _ = modelBuilder.Ignore<PriorityMembership>(); // PR3B — membership/subscription is PG-only
            _ = modelBuilder.Ignore<PrioritySubscription>(); // PR3B — membership/subscription is PG-only
            _ = modelBuilder.Ignore<PriorityConciergeCallGrant>(); // PR4A — call grants are Gateway PG-only
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.DocumentAggregate.DocumentTemplate>(); // B4 — PG-only
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.DocumentAggregate.GeneratedDocument>(); // B4 — PG-only
            _ = modelBuilder.Ignore<ProductReferralConfig>();
            _ = modelBuilder.Ignore<AppInstallAttribution>();
            _ = modelBuilder.Ignore<DeviceRegistration>();
            _ = modelBuilder.Ignore<FraudFlag>();

            // Loyalty Alliance System: Alliance wallet entities are PG-only (Gateway VanAnDbContext).
            // ShopERP SQLite ignores these — cross-tenant wallet system lives in PG.
            // DbSet declarations remain for IVanAnDbContext interface contract.
            // NOTE: These Ignore() calls MUST be after ApplyConfigurationsFromAssembly — otherwise
            // the CoreHub configurations (AllianceWalletConfiguration, etc.) re-add the entities to the model.
            // 2026-09-25: LoyaltyGlobalConfig is NO LONGER ignored — ShopERP needs a local mirror so the
            // loyalty award path (OrderWorkflowService) reads the same global formula as the Gateway
            // estimate. Mirrored via "vanan.cloud.loyalty.config.changed" → LoyaltySyncSubscriber.
            // (LoyaltyTenantConfig/AllianceWallet/AllianceTransaction stay PG-only.)
            _ = modelBuilder.Ignore<LoyaltyTenantConfig>();
            _ = modelBuilder.Ignore<AllianceWallet>();
            _ = modelBuilder.Ignore<AllianceTransaction>();
            _ = modelBuilder.Ignore<KhachLinkHomeSettings>(); // #100: PG-only global config
            _ = modelBuilder.Ignore<VehicleSession>(); // #126: PG-only Guard QR Verify
            _ = modelBuilder.Ignore<GuardScanLog>(); // #126: PG-only Guard QR Verify
            _ = modelBuilder.Ignore<GuardDevice>(); // Guard Offline-First: PG-only
            _ = modelBuilder.Ignore<GuardToken>(); // Guard Offline-First: PG-only
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.KhachLinkAggregate.KhachLinkInstance>(); // R1: PG-only KhachLink instances
            // VA-FI-MVP2 (2026-08-21): BusinessProfile is PG-only — Gateway source of truth for accounting config.
            // ShopERP SQLite ignores this entity (accessed via HTTP proxy to FinancialIntelligenceController).
            // Ignore MUST be after ApplyConfigurationsFromAssembly (line 224) — otherwise BusinessProfileConfiguration re-adds it.
            _ = modelBuilder.Ignore<BusinessProfile>();
            _ = modelBuilder.Ignore<BusinessProfileId>(); // VO — never mapped as separate entity

            // Crawl-to-Onboard Pipeline (2026-08-25): TenantClaimRequest + CrawlSource are PG-only
            // (Gateway source of truth per Option C). ShopERP SQLite ignores these entities.
            // DbSet declarations remain for IVanAnDbContext interface contract; never queried from ShopERP.
            // Ignore MUST be after ApplyConfigurationsFromAssembly — otherwise configurations re-add them.
            // Note: TenantSettings.CrawledPhone + Tenant.PotentialDuplicateOf columns ARE mirrored to SQLite
            // (correction C2 — schema consistency for EF model snapshot, even if values not populated in SQLite).
            _ = modelBuilder.Ignore<TenantClaimRequest>();
            _ = modelBuilder.Ignore<CrawlSource>();
            _ = modelBuilder.Ignore<TenantRegistration>(); // D3: PG-only, never queried from ShopERP SQLite

            // Business Registration Automation (BR-1): PG-only — Ignore MUST be sau ApplyConfigurationsFromAssembly.
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.CaseMember>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.CaseDocument>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.CaseStatusHistory>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.RegistrationMail>();

            // Membership Infrastructure (2026-09-29): PG-only (A3 — không sync SQLite).
            // Ignore MUST be sau ApplyConfigurationsFromAssembly — nếu không config trong CoreHub re-adds chúng.
            _ = modelBuilder.Ignore<MembershipApplication>();
            _ = modelBuilder.Ignore<Member>();
            _ = modelBuilder.Ignore<ConsentRecord>();
            _ = modelBuilder.Ignore<HtxProfile>();
            _ = modelBuilder.Ignore<MembershipDocument>();
            _ = modelBuilder.Ignore<HtxAdmissionRuleSet>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate.CustomerIdentityDocument>(); // DV-1 — PG-only vault

            // PR1A (VanAn Priority): consent/sharing are PG-only legal/audit state.
            // Ignore MUST stay after ApplyConfigurationsFromAssembly because CoreHub configs re-add entities.
            _ = modelBuilder.Ignore<ConsentPurpose>();
            _ = modelBuilder.Ignore<CustomerConsent>();
            _ = modelBuilder.Ignore<SharingGrant>();

            // PR1C (VanAn Priority): privacy rights + access audit are PG-only
            // compliance state — never replicate to ShopERP SQLite.
            // Ignore MUST stay after ApplyConfigurationsFromAssembly.
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.PrivacyRequest>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.DataAccessAudit>();
            _ = modelBuilder.Ignore<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.CustomerPrivacySetting>();

            // Issue #195 (2026-10-19): OrderFlowProfile/Step PG-only (Gateway source of truth —
            // ShopERP đọc qua Gateway tenant API, không query SQLite).
            // Ignore MUST be sau ApplyConfigurationsFromAssembly — nếu không config re-adds chúng.
            _ = modelBuilder.Ignore<OrderFlowProfile>();
            _ = modelBuilder.Ignore<OrderFlowStep>();

            // VOICE SERVICE C3 (2026-11-11): VoiceTenantConfig PG-only — /admin/voice
            // đọc/ghi qua Gateway admin API, không query SQLite.
            _ = modelBuilder.Ignore<VoiceTenantConfig>();

            // TRACK A T2 (2026-12-02): Outlet PG-only (control-plane tax reporting — không
            // replicate SQLite). Ignore MUST sau ApplyConfigurationsFromAssembly.
            _ = modelBuilder.Ignore<Outlet>();

            // UNIVERSAL AI ASSISTANT W1 (2026-11-22): AssistantLink PG-only — quản lý
            // + resolve slug qua Gateway, không query SQLite.
            _ = modelBuilder.Ignore<AssistantLink>();

            // SRS v1.2 W2-W6 + W6 tiếp (2026-10-31): accounting entities PG-ONLY
            // (IAccountingDbContext — ADR-001). Được kéo vào model qua
            // ApplyConfigurationsFromAssembly (CoreHub configs) nhưng KHÔNG có bảng SQLite
            // và không bao giờ query từ ShopERP → Ignore để snapshot/migration sạch.
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.AccountChartEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.TenantAccountChartEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.AccountMappingRuleEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.AttachmentEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.BankAccountEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.BankStatementLineEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.EntryPostingStatusEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.InternalTransferEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.OrderPaymentEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.PeriodClosingStatusEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.PurchaseReceiptEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.PurchaseReceiptLineEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.ReconciliationItemEntity>();
            _ = modelBuilder.Ignore<VanAn.CoreHub.Infrastructure.Entities.VoucherSequenceEntity>();

            // === VALUE OBJECT CONFIGURATIONS ===
            // Order: Configured via OrderConfiguration from CoreHub assembly (applied above via ApplyConfigurationsFromAssembly)
            // Inline config removed to avoid duplicate OwnsOne conflict with OrderConfiguration

            // Wave 2: PII encryption for Customer inline config (ShopERP uses inline config instead of CustomerConfiguration)
            _ = modelBuilder.Entity<Customer>(entity =>
            {
                _ = entity.HasKey(e => e.Id);
                // SINGLE-IDENTITY: CustomerId synced to Id in constructor. Ignore — no DB column.
                _ = entity.Ignore(e => e.CustomerId);
                _ = entity.Property(e => e.FullName).IsRequired().HasMaxLength(200);
                _ = entity.Property(e => e.PhoneNumber)
                    .IsRequired()
                    .HasMaxLength(500)
                    .HasConversion(new EncryptedStringConverter(
                        DataProtectionProviderAccessor.CreateProtector("Customer.PhoneNumber")));
                _ = entity.Property(e => e.PhoneNumberHash).HasMaxLength(64);
                _ = entity.HasIndex(e => e.PhoneNumberHash);
                _ = entity.Property(e => e.Email)
                    .HasMaxLength(500)
                    .HasConversion(new EncryptedStringConverter(
                        DataProtectionProviderAccessor.CreateProtector("Customer.Email")));
                _ = entity.Property(e => e.CustomerTier).IsRequired().HasMaxLength(20);
                _ = entity.Property(e => e.TotalSpent).HasPrecision(18, 2);
            });

            // JournalEntry: Configured via JournalEntryConfiguration from CoreHub assembly
            // (applied above via ApplyConfigurationsFromAssembly — implements IEntityConfiguration since W5).
            // Inline config removed to avoid duplicate OwnsMany conflict + ensure Description/EntryDate/ReferenceId/IsReversal mapped.

            // JournalTemplate: OwnsMany for JournalTemplateLine + TemplateValidationRule
            _ = modelBuilder.Entity<JournalTemplate>(entity =>
            {
                _ = entity.HasKey(e => e.Id);
                // Code/Description are get-only props — convention does NOT map them.
                // Must map explicitly to match JournalTemplateConfiguration (CoreHub/PG):
                // shared SQLite schema in tests is built by VanAnDbContext.EnsureCreated.
                _ = entity.Property(e => e.Code).IsRequired().HasMaxLength(50);
                _ = entity.Property(e => e.Description).IsRequired().HasMaxLength(500);
                _ = entity.OwnsMany(e => e.Lines, lineBuilder =>
                {
                    _ = lineBuilder.Property(l => l.AccountNumber).IsRequired().HasMaxLength(50);
                    _ = lineBuilder.Property(l => l.AmountFormula).HasMaxLength(200);
                    _ = lineBuilder.Property(l => l.DescriptionTemplate).HasMaxLength(500);
                    _ = lineBuilder.Ignore(l => l.IsCredit);
                });
                _ = entity.OwnsMany(e => e.ValidationRules, ruleBuilder =>
                {
                    _ = ruleBuilder.Property(r => r.Rule).IsRequired().HasMaxLength(500);
                    _ = ruleBuilder.Property(r => r.Message).HasMaxLength(500);
                });
                _ = entity.Ignore(e => e.BusinessRules);
            });

            // SRS v1.2 W6 tiếp (GĐ2): StockMovement — SQLITE-ONLY (inline, không shared config).
            _ = modelBuilder.Entity<VanAn.CoreHub.Infrastructure.Entities.StockMovementEntity>(entity =>
            {
                _ = entity.HasKey(e => e.Id);
                _ = entity.Property(e => e.MovementType).HasConversion<int>();
                _ = entity.Property(e => e.Quantity).HasPrecision(18, 3);
                _ = entity.Property(e => e.UnitCost).HasPrecision(18, 2);
                _ = entity.Property(e => e.Note).HasMaxLength(500);
                _ = entity.Property(e => e.CreatedBy).HasMaxLength(120); // BaseEntity.CreatedBy
                _ = entity.Ignore(e => e.IsIn);            // computed — không cột DB
                _ = entity.Ignore(e => e.SignedQuantity);  // computed — không cột DB
                _ = entity.HasIndex(e => new { e.TenantId, e.IngredientId, e.MovementDate });
                _ = entity.HasIndex(e => new { e.TenantId, e.PurchaseReceiptId });
            });

            // Apply global query filters for multi-tenancy
            ApplyGlobalQueryFilters(modelBuilder);
        }

        private static void ApplyGlobalQueryFilters(ModelBuilder modelBuilder)
        {
            _ = modelBuilder.Entity<Order>().HasQueryFilter(e => !e.IsDeleted);
            _ = modelBuilder.Entity<OrderItem>().HasQueryFilter(e => !e.Order.IsDeleted);
            _ = modelBuilder.Entity<CoreOutboxMessage>().HasQueryFilter(e => e.ProcessedAt == null);
        }

        // IVanAnDbContext implementation
        public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            return await base.SaveChangesAsync(cancellationToken);
        }

        public async Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            return await Database.BeginTransactionAsync(cancellationToken);
        }

        /// <summary>EF Core provider name — used for provider-specific query logic.</summary>
        public string ProviderName => Database.ProviderName ?? string.Empty;

        // PHONE-HASH (2026-12-23): recompute PhoneNumberHash trên mọi write — shared hook
        // với VanAnDbContext (PG) để 2 stores không drift.
        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashHook.Apply(ChangeTracker);
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashHook.Apply(ChangeTracker);
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
    }
}
