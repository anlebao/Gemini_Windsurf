using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Aggregates.ProductCostPriceAggregate;
using VanAn.Shared.Domain.Aggregates.CommunityFundAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserTenant = VanAn.Shared.Domain.Aggregates.UserAggregate.UserTenant;
using PermissionGroup = VanAn.Shared.Domain.Aggregates.UserAggregate.PermissionGroup;
using UserPermissionGroup = VanAn.Shared.Domain.Aggregates.UserAggregate.UserPermissionGroup;

namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// Abstraction for DbContext to allow different implementations (PostgreSQL vs SQLite)
    /// This enables Offline-First architecture without tight coupling to specific database provider
    /// </summary>
    public interface IVanAnDbContext : IDisposable
    {
        DbSet<Order> Orders { get; }
        DbSet<OrderItem> OrderItems { get; }
        DbSet<Customer> Customers { get; }
        DbSet<Product> Products { get; }
        DbSet<Inventory> Inventories { get; }
        DbSet<Ingredient> Ingredients { get; }
        DbSet<Recipe> Recipes { get; }

        // VA-IIE Sprint B (2026-10-03): Shift Report + Variance + Alert Engine — ShopERP SQLite (operational data).
        // PG tables exist but stay empty (user OK — SRS §6.4 keeps VA-IIE data per-tenant SQLite only).
        DbSet<RecipeLine> RecipeLines { get; }
        DbSet<Shift> Shifts { get; }
        DbSet<InventoryCount> InventoryCounts { get; }
        DbSet<ShiftAlert> ShiftAlerts { get; }
        DbSet<TheoreticalConsumption> TheoreticalConsumptions { get; }
        // VA-IIE Phase 3-4 (2026-10-05): per-tenant config forecast + bot alert (ShopERP SQLite; PG empty).
        DbSet<VaIIeTenantConfig> VaIIeTenantConfigs { get; }
        DbSet<LoyaltyRewards> LoyaltyRewards { get; }
        DbSet<LoyaltyIssuanceRecord> LoyaltyIssuanceRecords { get; }  // VALCN v2.0 Phase 1 — per-order loyalty tracking
        DbSet<SocialCampaign> SocialCampaigns { get; }
        DbSet<OutboxMessage> OutboxMessages { get; }
        DbSet<ProcessedSyncEvent> ProcessedSyncEvents { get; }
        DbSet<CellReceipt> CellReceipts { get; } // PA-10 — central PG mirror; Ignored in ShopERP SQLite model

        // Wave 0: Demo users for BCrypt authentication
        DbSet<DemoUser> Users { get; }

        // Wave 5: Rich Domain Tenant aggregate
        DbSet<Tenant> Tenants { get; }

        // Wave 1 Phase 2: User-Tenant mapping for multi-tenancy
        DbSet<UserTenant> UserTenants { get; }

        // Wave 6: Permission groups for bundle-based RBAC
        DbSet<PermissionGroup> PermissionGroups { get; }
        DbSet<UserPermissionGroup> UserPermissionGroups { get; }

        // Wave 14: API Keys for HMAC request signing
        DbSet<ApiKey> ApiKeys { get; }

        // Wave 9: Push Subscriptions for Web Push notifications
        DbSet<PushSubscription> PushSubscriptions { get; }

        // W3: VAS Account Chart reference data (NOT tenant-scoped) — moved to IAccountingDbContext

        // W5: Period closing status persistence (tenant-scoped) — moved to IAccountingDbContext

        // Platform SystemAdmin: Platform-level users (cross-tenant, NOT tenant-scoped)
        DbSet<VanAn.CoreHub.Infrastructure.Entities.PlatformUser> PlatformUsers { get; }

        // KhachLink Full Flow W0: Shop feature toggle settings (tenant-scoped)
        DbSet<VanAn.CoreHub.Infrastructure.Entities.ShopFeatureSettingsEntity> ShopFeatureSettings { get; }

        // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — counter per (tenant, day) + record gán order (PG-only)
        DbSet<VanAn.CoreHub.Infrastructure.Entities.PickupCodeCounterEntity> PickupCodeCounters { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.PickupCodeRecordEntity> PickupCodeRecords { get; }

        // LIVESTREAM (SRS FR-C1): phiên live control-plane — key lưu hash (PG-only)
        DbSet<VanAn.CoreHub.Infrastructure.Entities.LivestreamSessionEntity> LivestreamSessions { get; }

        // Phase 1 (Multi-VPS Checkout): ShopERP hosting instances (platform-level, NOT tenant-scoped)
        DbSet<ShopInstance> ShopInstances { get; }

        // Edge-Cell S2-9 (2026-12-06): cell fleet registry — PG-only (Gateway source of truth).
        // ShopERPDbContext declares the DbSet contract-only and Ignores the entity.
        DbSet<Cell> Cells { get; }

        // Phase 6 (Admin UI): Sysadmin-curated featured products (PG-only, tenant-scoped)
        DbSet<FeaturedProduct> FeaturedProducts { get; }

        // Phase 5: Campaign push jobs + delivery tracking (PG-only, tenant-scoped)
        DbSet<CampaignPushJob> CampaignPushJobs { get; }
        DbSet<PushNotificationDelivery> PushNotificationDeliveries { get; }

        // Notification Hub (2026-10-15): thông báo owner tenant (PG-only, tenant-scoped)
        DbSet<TenantNotification> TenantNotifications { get; }

        // Loyalty-B: Redemption system (ShopERP SQLite, tenant-scoped)
        DbSet<RedemptionCatalogItem> RedemptionCatalogItems { get; }
        DbSet<RedemptionRecord> RedemptionRecords { get; }
        DbSet<Voucher> Vouchers { get; }

        // Loyalty-C WS-B: Gamification framework (ShopERP SQLite, tenant-scoped)
        DbSet<Mission> Missions { get; }
        DbSet<MissionCompletion> MissionCompletions { get; }

        // WS-2: Promo campaign system (ShopERP SQLite, tenant-scoped)
        DbSet<PromoCampaign> PromoCampaigns { get; }
        DbSet<PromoCampaignRecipient> PromoCampaignRecipients { get; }

        // Community Commerce Sprint 0 (v1.2: 11 DbSet) — Gateway PG only, tenant-scoped via IMustHaveTenant
        DbSet<CommunityRole> CommunityRoles { get; }
        DbSet<DeliveryTask> DeliveryTasks { get; }
        DbSet<DeliveryTracking> DeliveryTrackings { get; }
        DbSet<Conversation> Conversations { get; }
        DbSet<ConversationParticipant> ConversationParticipants { get; } // Realtime Platform P2
        DbSet<ConversationActionLink> ConversationActionLinks { get; } // Interaction Ecosystem I4
        DbSet<Booking> Bookings { get; } // Booking scheduling (PG-only — Gateway)
        DbSet<BookingTenantConfig> BookingTenantConfigs { get; } // I4.5 — booking capability flags (PG-only)
        DbSet<AppointmentOffering> AppointmentOfferings { get; } // I4.5 — cross-tenant offering search (PG-only)
        DbSet<Message> Messages { get; }
        DbSet<SalesReferral> SalesReferrals { get; }
        DbSet<WalletTransaction> WalletTransactions { get; }
        DbSet<VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalRequest> WithdrawalRequests { get; } // Settlement Batch-3 (TC-09)
        DbSet<VanAn.Shared.Domain.Aggregates.WalletAggregate.TncnWithholding> TncnWithholdings { get; } // A1 — TNCN khấu trừ tại nguồn
        DbSet<VanAn.Shared.Domain.Aggregates.PaymentAggregate.PaymentProviderConfig> PaymentProviderConfigs { get; } // A3 — per-tenant gateway (Tingee Model D)
        DbSet<VanAn.Shared.Domain.Aggregates.PaymentAggregate.GatewayPayment> GatewayPayments { get; } // A3 — payment link lifecycle + webhook idempotency
        DbSet<VanAn.Shared.Domain.Aggregates.DocumentAggregate.DocumentTemplate> DocumentTemplates { get; } // B4 — văn bản mẫu versioned
        DbSet<VanAn.Shared.Domain.Aggregates.DocumentAggregate.GeneratedDocument> GeneratedDocuments { get; } // B4 — văn bản đã sinh (append-only)
        DbSet<ProductReferralConfig> ProductReferralConfigs { get; } // v1.1 NEW
        DbSet<AppInstallAttribution> AppInstallAttributions { get; } // v1.1 NEW
        DbSet<DeviceRegistration> DeviceRegistrations { get; } // v1.2 NEW
        DbSet<FraudFlag> FraudFlags { get; } // v1.2 NEW

        // Sprint 7 — Commerce Mode Toggle (3 new DbSets)
        DbSet<SystemSetting> SystemSettings { get; } // global config (TenantId nullable)
        DbSet<ProductCostPrice> ProductCostPrices { get; } // Q1: Vạn An's negotiated cost per product
        DbSet<CommunityFundSpendRecord> CommunityFundSpendRecords { get; } // Q3: audit trail for fund disbursement

        // Loyalty Alliance System — cross-tenant wallet (PG-only, NOT tenant-scoped except LoyaltyTenantConfig)
        DbSet<LoyaltyGlobalConfig> LoyaltyGlobalConfigs { get; } // single-row global config (TenantId = Empty)
        DbSet<PriorityPlanCatalog> PriorityPlanCatalogs { get; } // PR6A: VIP plan catalog — global, platform-owned
        DbSet<PriorityCreditAccount> PriorityCreditAccounts { get; } // PR6C: prepaid wallet — global (SRS v2.2)
        DbSet<PriorityStaffCheckinAudit> PriorityStaffCheckinAudits { get; } // PR6E: CI-D staff check-in audit
        DbSet<PriorityGiftCode> PriorityGiftCodes { get; } // PR6F: ONB-4 gift VIP
        DbSet<PriorityCreditLedger> PriorityCreditLedgerEntries { get; } // PR6C: append-only ledger
        DbSet<PriorityCreditLot> PriorityCreditLots { get; } // PR6C: credit lots FEFO
        DbSet<LoyaltyTenantConfig> LoyaltyTenantConfigs { get; } // per-tenant override (tenant-scoped)
        DbSet<AllianceWallet> AllianceWallets { get; } // cross-tenant wallet (TenantId = Empty)
        DbSet<AllianceTransaction> AllianceTransactions { get; } // append-only transaction log (TenantId = Empty)
        DbSet<LoyaltyReconcileCase> LoyaltyReconcileCases { get; } // P0.2 — unreconciled Alliance deductions (tenant-scoped)

        // #100: KhachLink home page section toggles — GLOBAL (not tenant-scoped, single row)
        DbSet<KhachLinkHomeSettings> KhachLinkHomeSettings { get; } // single-row global config (TenantId = Empty)

        // #126: Guard QR Verification — vehicle session tracking + scan logs (PG-only, tenant-scoped)
        DbSet<VehicleSession> VehicleSessions { get; }
        DbSet<GuardScanLog> GuardScanLogs { get; }

        // Guard Offline-First (2026-12-03): device pairing + reserved QR tokens (PG-only, tenant-scoped)
        DbSet<GuardDevice> GuardDevices { get; }
        DbSet<GuardToken> GuardTokens { get; }
        DbSet<ParkingCamera> ParkingCameras { get; }
        DbSet<ParkingEdgeAgent> ParkingEdgeAgents { get; }
        DbSet<DeliveryEvidence> DeliveryEvidences { get; }

        // KhachLink Multi-Profile R1: KhachLink instances (platform-level, NOT tenant-scoped — TenantId = Guid.Empty sentinel)
        DbSet<VanAn.Shared.Domain.Aggregates.KhachLinkAggregate.KhachLinkInstance> KhachLinkInstances { get; }

        // Domain Reseller R1: Tenant-owned domains registered via Vạn An reseller platform
        // Platform-level (TenantId = Guid.Empty sentinel) — tracks OwnerTenantId separately
        DbSet<VanAn.Shared.Domain.Aggregates.DomainResellerAggregate.TenantDomain> TenantDomains { get; }

        // VA-FI-MVP2 (2026-08-21): Tenant business profile for Financial Intelligence (PG-only, tenant-scoped, 1 row per tenant).
        DbSet<BusinessProfile> BusinessProfiles { get; }

        // Crawl-to-Onboard Pipeline (2026-08-25): Claim requests from business owners for Pending tenants.
        // PG-only (Gateway source of truth per Option C). NOT mirrored to ShopERP SQLite.
        // SysAdmin queue — reviewed + approved/rejected via TenantClaimController.
        DbSet<TenantClaimRequest> TenantClaimRequests { get; }

        // PR2D (VanAn Priority service fee): per-tenant fee config — APPEND-ONLY versioned.
        // Canonical trên ShopERP SQLite (owner writes, SRS §5.4); replica trên PG cho
        // Gateway checkout resolve (up-sync "vanan.shoperp.priority.config.changed").
        DbSet<TenantPriorityConfig> TenantPriorityConfigs { get; }

        // PR2E (VanAn Priority VIP profile): thin rank snapshot per (tenant, customer).
        // Canonical trên ShopERP SQLite (loyalty Silo); PG mirror for schema parity.
        DbSet<TenantVIPProfile> TenantVIPProfiles { get; }

        // PR3B (VanAn Priority membership/subscription): customer GLOBAL identity level
        // (TenantId.Empty — SRS §4.2); source of truth ở Gateway PG. Mọi query dùng
        // IgnoreQueryFilters() + filter CustomerId (just-in-code comment, master plan §2.7).
        DbSet<PriorityMembership> PriorityMemberships { get; }
        DbSet<PrioritySubscription> PrioritySubscriptions { get; }

        // PR4A (VanAn Priority concierge call): grant authorization artifacts — PG-only.
        // TenantId = session/conversation tenant (NOT TenantId.Empty) — caller passes explicit
        // tenant scope hoặc IgnoreQueryFilters() cho system lookups.
        DbSet<PriorityConciergeCallGrant> PriorityConciergeCallGrants { get; }

        // Business Registration Automation (BR-1): case hồ sơ ĐKDN/HKD/HTX — sysadmin console.
        // PG-only (Gateway). NOT mirrored to ShopERP SQLite.
        DbSet<BusinessRegistrationCase> BusinessRegistrationCases { get; }
        DbSet<CaseMember> BusinessRegistrationCaseMembers { get; }
        DbSet<CaseDocument> BusinessRegistrationCaseDocuments { get; }
        DbSet<CaseStatusHistory> BusinessRegistrationCaseStatusHistories { get; }
        DbSet<RegistrationMail> BusinessRegistrationMails { get; }

        // Crawl-to-Onboard Pipeline (2026-08-25): Audit trail of crawled business listings (provenance).
        // PG-only. Cascade delete with Tenant (audit meaningless without tenant).
        DbSet<CrawlSource> CrawlSources { get; }

        // GTM Drill Machine W2 (2026-09-08, D3): Registration records for merchant mới chưa có tenant.
        // PG-only (Gateway source of truth). NOT tenant-scoped (TenantId = Guid.Empty sentinel).
        // SysAdmin queue — reviewed + contacted/onboarded/rejected via TenantRegistrationController.
        DbSet<TenantRegistration> TenantRegistrations { get; }

        // Membership Infrastructure (2026-09-29): Hồ sơ xin gia nhập HTX (PG-only, htx_id = TenantId).
        DbSet<MembershipApplication> MembershipApplications { get; }

        // Membership Infrastructure (2026-09-29): Thành viên HTX — registry (PG-only, polymorphic party + CHECK).
        DbSet<Member> Members { get; }

        // Membership Infrastructure (2026-09-29): Bản ghi consent (PG-only, append-only).
        DbSet<ConsentRecord> ConsentRecords { get; }

        // Membership Infrastructure (2026-09-29): Hồ sơ HTX — đánh dấu tenant + phiên bản Điều lệ (PG-only).
        DbSet<HtxProfile> HtxProfiles { get; }
        DbSet<HtxAdmissionRuleSet> HtxAdmissionRuleSets { get; }

        // Membership Infrastructure (2026-09-29): Tài liệu đính kèm hồ sơ (PG-only, append-only evidence).
        DbSet<MembershipDocument> MembershipDocuments { get; }

        // DV-1 (2026-12-10): Customer Document Vault — giấy tờ gắn NGƯỜI (CustomerId network ID),
        // tái sử dụng cross-flow. PG-only, TenantId = PlatformIds.PlatformTenant (pseudo).
        DbSet<VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate.CustomerIdentityDocument> CustomerIdentityDocuments { get; }

        // PR1A (VanAn Priority): consent engine — PG-only/platform-level. DbSet contract only
        // in ShopERPDbContext; entities are Ignored there because consent must never replicate to SQLite.
        DbSet<ConsentPurpose> ConsentPurposes { get; }
        DbSet<CustomerConsent> CustomerConsents { get; }
        DbSet<SharingGrant> SharingGrants { get; }

        // PR1C (VanAn Priority): privacy rights + access audit — PG-only/platform-level.
        // DbSet contract only in ShopERPDbContext; entities are Ignored there because
        // privacy data must never replicate to SQLite.
        DbSet<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.PrivacyRequest> PrivacyRequests { get; }
        DbSet<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.DataAccessAudit> DataAccessAudits { get; }
        DbSet<VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate.CustomerPrivacySetting> CustomerPrivacySettings { get; }

        // Issue #195 (2026-10-19): Order flow profiles — cấu hình trạng thái/hành động đơn.
        // PG-only (Gateway source of truth — ShopERP đọc qua Gateway tenant API).
        DbSet<OrderFlowProfile> OrderFlowProfiles { get; }
        DbSet<OrderFlowStep> OrderFlowSteps { get; }

        // Issue #195 (2026-10-19): Lịch sử chuyển trạng thái đơn (append-only).
        // CẢ PG và ShopERP SQLite — ghi ở scope thực thi transition.
        DbSet<OrderStatusHistory> OrderStatusHistories { get; }

        // VOICE SERVICE C3 (2026-11-11): cấu hình voice per-tenant (kill-switch + open calling).
        // PG-only (Gateway source of truth — voice service đọc read-only).
        DbSet<VoiceTenantConfig> VoiceTenantConfigs { get; }

        // UNIVERSAL AI ASSISTANT W1 (2026-11-22): hosted AI Link per tenant (slug → tenant
        // resolution cho public assistant page). PG-only (Gateway source of truth).
        DbSet<AssistantLink> AssistantLinks { get; }

        // TRACK A T2 (2026-12-02 — spec §16.10): Outlet điểm bán/chi nhánh per tenant —
        // prerequisite báo cáo thuế đa-tỉnh. PG-only (control-plane, không replicate POS).
        DbSet<Outlet> Outlets { get; }

        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

        /// <summary>EF Core provider name (e.g. "Microsoft.EntityFrameworkCore.Sqlite", "Npgsql"). Used for provider-specific query logic.</summary>
        string ProviderName { get; }
    }
}
