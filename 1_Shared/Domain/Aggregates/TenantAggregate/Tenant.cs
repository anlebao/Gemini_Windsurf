using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.TenantAggregate
{
    /// <summary>
    /// Tenant Aggregate Root — Rich Domain Model.
    /// Replaces the anemic <see cref="VanAn.Shared.Domain.Tenant"/> record (marked [Obsolete] in Domain.cs).
    /// Wave 5: God File split + lifecycle management.
    /// </summary>
    public class Tenant : AggregateRoot
    {
        // ── Identity ──────────────────────────────────────────────────────────
        public new TenantId Id { get; private set; } = null!;
        public string Name { get; private set; } = string.Empty;
        public BusinessType BusinessType { get; private set; }
        public HKDGroup? HKDGroup { get; private set; }

        // Wave 5 (approved 2026-07-03): Default industry sector for HKD Group 2 tenants.
        // Nullable — existing tenants get NULL, must be set before generating S2a/S2b.
        // Used as fallback when Order.IndustrySector is not set.
        public IndustrySector? DefaultIndustrySector { get; private set; }

        // ── D9: HKD↔DN Conversion Link (Option B — New Tenant + Link) ─────────
        // Predecessor: Tenant cũ (HKD) mà DN này được convert từ (set on new DN tenant).
        public TenantId? PredecessorTenantId { get; private set; }
        // Successor: Tenant mới (DN) mà HKD này đã convert sang (set on old HKD tenant).
        public TenantId? SuccessorTenantId { get; private set; }
        public DateTime? ConvertedAt { get; private set; }

        /// <summary>Edge-Cell S1/T6 (D-6): the edge cell serving this tenant's shop. Nullable — cloud-only tenants have no cell.</summary>
        public Guid? CellId { get; private set; }
        // Accounting standard applies to ALL tenants (not just converted ones).
        // HKD = null (TT 152 implied by TenantType=HKD). DN = TT99/133/58.
        // Review 2026-07-04: replaced ConvertedToStandard with general AccountingStandard.
        public AccountingStandard? AccountingStandard { get; private set; }

        // C1 fix 2026-07-04: TenantType classification for feature flag routing (W8).
        // HKD tenants: Type=HKD (set via CreateHouseholdBusiness below).
        // DN tenants: Type=Enterprise_* (set via CreateFromConversion).
        // DN created directly via CreateCompany: Type=null until W8 SetTenantType() method added.
        public TenantType? Type { get; private set; }

        // Phase 1 (Multi-VPS Checkout): FK to ShopInstance — which VPS hosts this tenant's ShopERP.
        // Nullable for backward compat — existing tenants get backfilled in migration.
        public Guid? ShopInstanceId { get; private set; }

        // Crawl-to-Onboard Pipeline (2026-08-25): Flag indicating this Pending tenant
        // is a potential duplicate of another tenant (same MST). SysAdmin must resolve
        // (pick one to Verify, other → Inactive) before this tenant can be Verified.
        // Correction C1: Guid? (PK reference), NOT TenantId? value object — Single-Identity Pattern.
        // No FK constraint in DB — just a reference (avoid cascade issues).
        public Guid? PotentialDuplicateOf { get; private set; }

        // Settlement Batch-4 (TC-10 S1): the KhachLink Customer account that owns this shop.
        // Links the owner's customer identity to the tenant for wallet/admin authorization
        // (pending-advance list, confirm-advance-received, isShopOwner role flag).
        // Nullable — set lazily on first verified-owner access (phone/email matches the
        // owner-provided contact declared at Claim/Verify), or backfilled by SysAdmin.
        // Guid? (PK reference), NOT a value object — Single-Identity Pattern. No FK constraint.
        public Guid? OwnerCustomerId { get; private set; }

        // ── Lifecycle ─────────────────────────────────────────────────────────
        public TenantStatus Status { get; private set; } = TenantStatus.Active;

        // ── Settings (owned value object) ─────────────────────────────────────
        public TenantSettings Settings { get; private set; } = TenantSettings.Empty();

        // EF Core requires parameterless constructor
        private Tenant() { }

        // ── Factory methods ───────────────────────────────────────────────────

        /// <summary>Creates a new Company tenant and raises TenantCreatedEvent.</summary>
        public static Tenant CreateCompany(TenantId id, string name, TenantSettings? settings = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var tenant = new Tenant
            {
                Id = id,
                Name = name,
                BusinessType = BusinessType.Company,
                Status = TenantStatus.Active,
                Settings = settings ?? TenantSettings.Empty()
            };
            tenant.SetTenantId(id); // satisfy BaseEntity.TenantId (self-referential for Tenant)
            tenant.AddDomainEvent(new TenantCreatedEvent(id.Value, name, settings?.ContactEmail, DateTime.UtcNow));
            return tenant;
        }

        /// <summary>Creates a new Household Business tenant and raises TenantCreatedEvent.</summary>
        public static Tenant CreateHouseholdBusiness(TenantId id, string name, HKDGroup hkdGroup, TenantSettings? settings = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var tenant = new Tenant
            {
                Id = id,
                Name = name,
                BusinessType = BusinessType.HouseholdBusiness,
                HKDGroup = hkdGroup,
                Status = TenantStatus.Active,
                Settings = settings ?? TenantSettings.Empty(),
                Type = TenantType.HKD  // C1 fix: classify HKD tenants for W8 feature flag routing
            };
            tenant.SetTenantId(id);
            tenant.AddDomainEvent(new TenantCreatedEvent(id.Value, name, settings?.ContactEmail, DateTime.UtcNow));
            return tenant;
        }

        /// <summary>
        /// D9 Option B: Create a new DN tenant from HKD conversion.
        /// The new tenant links back to its HKD predecessor via PredecessorTenantId.
        /// Raises TenantCreatedEvent (standard lifecycle) — successor link set by caller via MarkConvertedTo.
        /// Note: SetTenantId sets BaseEntity.TenantId (Guid, for multi-tenancy filtering),
        ///       distinct from Tenant.Id (TenantId, strongly-typed) — NOT redundant.
        /// H3 fix: predecessorTenantId must not be empty (Guid.Empty) — would create untraceable link.
        /// </summary>
        public static Tenant CreateFromConversion(
            TenantId newId, string name, TenantType newType,
            TenantId predecessorTenantId, AccountingStandard standard,
            TenantSettings? settings = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (predecessorTenantId.IsEmpty())
                throw new ArgumentException("Predecessor tenant id cannot be empty.", nameof(predecessorTenantId));
            if (newType == TenantType.HKD)
                throw new ArgumentException("Conversion target type must be an Enterprise type, not HKD.", nameof(newType));

            var tenant = new Tenant
            {
                Id = newId,
                Name = name,
                BusinessType = BusinessType.Company,  // DN is always Company
                Status = TenantStatus.Active,
                Settings = settings ?? TenantSettings.Empty(),
                PredecessorTenantId = predecessorTenantId,
                ConvertedAt = DateTime.UtcNow,
                AccountingStandard = standard,
                Type = newType  // C1 fix: use newType parameter (was dead code before)
            };
            tenant.SetTenantId(newId); // sets BaseEntity.TenantId (multi-tenancy) — distinct from Tenant.Id
            tenant.AddDomainEvent(new TenantCreatedEvent(newId.Value, name, settings?.ContactEmail, DateTime.UtcNow));
            return tenant;
        }

        /// <summary>
        /// Crawl-to-Onboard Pipeline (2026-08-25): Create a Pending tenant from crawled business listing.
        /// Status=Pending=5 (correction H1 — not 0, avoid EF default sentinel).
        /// Raises TenantPendingEvent (NOT TenantCreatedEvent — no welcome email, tenant not yet verified).
        ///
        /// Pending scope: profile read-only public + Claim button. No login, no orders, no accounting.
        /// SĐT section HIDDEN on profile (M3 resolved — CrawledPhone stored internal, NOT displayed).
        ///
        /// pendingSlug: auto-generated by service layer as `pending-{taxCode}-{random4}`.
        /// Set directly on Settings (bypass UpdateSlug() — correction C4: UpdateSlug guard unchanged,
        /// only allows Inactive guard; Pending bypasses via this factory parameter).
        /// Slug validation inlined here (same regex as UpdateSlug) to enforce domain invariants.
        /// </summary>
        public static Tenant CreateUnverified(
            TenantId id,
            string name,
            TenantSettings? settings,
            string pendingSlug,
            BusinessType businessType = BusinessType.Company,
            HKDGroup? hkdGroup = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentException.ThrowIfNullOrWhiteSpace(pendingSlug);

            // OCR Onboarding S0 (2026-10-25, D5 approved): Case B — shop nhỏ KHÔNG GPKD cần
            // Pending tenant loại HKD (HKDGroup quyết định sổ sách TT152 + Type=HKD cho
            // feature-flag routing — đúng semantics CreateHouseholdBusiness).
            // Optional params backward-compat 100%: default Company/null = hành vi crawl cũ.
            // Consistency: HKD bắt buộc có HKDGroup; Company không được có HKDGroup.
            if (businessType == BusinessType.HouseholdBusiness && hkdGroup is null)
                throw new ArgumentException("HKDGroup is required when BusinessType is HouseholdBusiness.", nameof(hkdGroup));
            if (businessType == BusinessType.Company && hkdGroup is not null)
                throw new ArgumentException("HKDGroup must be null when BusinessType is Company.", nameof(hkdGroup));

            // Inline slug validation (same rules as UpdateSlug — DRY would be nice but
            // UpdateSlug has Status guard we want to bypass for Pending tenants)
            pendingSlug = pendingSlug.Trim().ToLowerInvariant();
            if (pendingSlug.Length > 100)
                throw new ArgumentException("Pending slug must be at most 100 characters.", nameof(pendingSlug));
            if (!System.Text.RegularExpressions.Regex.IsMatch(pendingSlug, @"^[a-z0-9]+(?:-[a-z0-9]+)*$"))
                throw new ArgumentException("Pending slug must be lowercase, alphanumeric, hyphen-separated.", nameof(pendingSlug));

            var baseSettings = settings ?? TenantSettings.Empty();
            var tenant = new Tenant
            {
                Id = id,
                Name = name,
                BusinessType = businessType,  // crawl: Company · OCR Case B: HouseholdBusiness
                HKDGroup = hkdGroup,          // null with Company · Group1/2/3 with HKD (TT152)
                Status = TenantStatus.Pending,  // H1: Pending=5
                Settings = baseSettings.WithSlug(pendingSlug),
                Type = businessType == BusinessType.HouseholdBusiness ? TenantType.HKD : null  // C1: classify HKD (như CreateHouseholdBusiness)
            };
            tenant.SetTenantId(id);
            tenant.AddDomainEvent(new TenantPendingEvent(id.Value, name, baseSettings.TaxCode, null, DateTime.UtcNow));
            return tenant;
        }

        /// <summary>
        /// Membership Infrastructure (2026-10-02, user directive): tạo tenant profile cho
        /// cộng tác viên (Salesman/Shipper) được duyệt làm thành viên HTX.
        /// - Type = null (KHÔNG loại hình — chỉ phục vụ membership, không commerce/accounting).
        /// - Status = Active ngay (identity đã xác thực qua customer OTP — auto-verified).
        /// - OwnerCustomerId được gán bởi service (SetOwnerCustomer) — collaborator sở hữu profile.
        /// - BusinessType = HouseholdBusiness (cá nhân kinh doanh).
        /// </summary>
        public static Tenant CreateMembershipProfile(TenantId id, string name, TenantSettings? settings = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            var tenant = new Tenant
            {
                Id = id,
                Name = name,
                BusinessType = BusinessType.HouseholdBusiness,
                Status = TenantStatus.Active,
                Settings = settings ?? TenantSettings.Empty()
            };
            tenant.SetTenantId(id);
            tenant.AddDomainEvent(new TenantCreatedEvent(id.Value, name, settings?.ContactEmail, DateTime.UtcNow));
            return tenant;
        }

        // ── Domain Methods ────────────────────────────────────────────────────

        /// <summary>Suspend tenant. Cannot suspend an already suspended or inactive tenant.</summary>
        public void Suspend(string reason)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot suspend an inactive tenant.");
            if (Status == TenantStatus.Suspended)
                throw new InvalidOperationException("Tenant is already suspended.");

            Status = TenantStatus.Suspended;
            UpdateAudit();
            AddDomainEvent(new TenantSuspendedEvent(Id.Value, reason, DateTime.UtcNow));
        }

        /// <summary>Reactivate a suspended tenant.</summary>
        public void Reactivate()
        {
            if (Status != TenantStatus.Suspended)
                throw new InvalidOperationException("Only suspended tenants can be reactivated.");

            Status = TenantStatus.Active;
            UpdateAudit();
        }

        /// <summary>
        /// Crawl-to-Onboard Pipeline (2026-08-25): Verify a Pending tenant → Active.
        /// Called by VerifyAsync service after owner Claim + SysAdmin Approve.
        /// Raises TenantVerifiedEvent (will trigger NATS sync sang SQLite — Option A).
        ///
        /// Guards (correction H4):
        /// - Status must be Pending (cannot verify Active/Suspended/Inactive/Converted).
        /// - PotentialDuplicateOf must be null — SysAdmin must resolve duplicate first
        ///   (via ResolveDuplicateAsync: pick one to Verify, other → Inactive).
        ///
        /// Post-Verify (service layer responsibility, NOT domain):
        /// - Create owner user + Owner role + 4 permission groups
        /// - Set ContactPhone from owner-provided Claim form (consented — M3)
        /// - Update slug to clean slug (now UpdateSlug() works — tenant is Active)
        /// - Publish OutboxMessage TenantVerifiedEvent → NATS → TenantSyncSubscriber upsert SQLite
        /// </summary>
        public void Verify()
        {
            if (Status != TenantStatus.Pending)
                throw new InvalidOperationException($"Cannot verify tenant in status {Status}. Only Pending tenants can be verified.");
            if (PotentialDuplicateOf is not null)
                throw new InvalidOperationException("Cannot verify tenant flagged as potential duplicate. SysAdmin must resolve duplicate first (pick one to Verify, other → Inactive).");

            Status = TenantStatus.Active;
            UpdateAudit();
            AddDomainEvent(new TenantVerifiedEvent(Id.Value, Guid.Empty, DateTime.UtcNow));
            // Note: ApprovedByUserId set by service layer (passes actual SysAdmin user id)
            // — domain event uses Guid.Empty as placeholder, service enriches before outbox publish.
        }

        /// <summary>
        /// Crawl-to-Onboard Pipeline (2026-08-25): Mark this Pending tenant as potential duplicate
        /// of another tenant (same MST found in existing Active/Pending tenant).
        /// Correction H5: service layer ensures first canonical tenant is kept, rest are marked
        /// duplicate of canonical (not chain of duplicates).
        /// No domain event — internal flag for SysAdmin review.
        /// </summary>
        /// <summary>Assign/clear the edge cell serving this tenant (D-6 additive).</summary>
        public void AssignCell(Guid? cellId)
        {
            CellId = cellId;
        }

        public void MarkPotentialDuplicateOf(Guid otherTenantId)
        {
            if (otherTenantId == Guid.Empty)
                throw new ArgumentException("Other tenant id cannot be empty.", nameof(otherTenantId));
            if (otherTenantId == Id.Value)
                throw new ArgumentException("Cannot mark tenant as duplicate of itself.", nameof(otherTenantId));

            PotentialDuplicateOf = otherTenantId;
            UpdateAudit();
        }

        /// <summary>
        /// Settlement Batch-4 (TC-10 S1): bind this tenant to the owner's KhachLink Customer account.
        /// Called by the service layer after verifying the customer identity matches the
        /// owner contact declared at Claim/Verify (phone or email). Re-binding is allowed
        /// only by explicit service-layer decision (e.g. SysAdmin ownership transfer).
        /// </summary>
        public void AssignOwnerCustomer(Guid customerId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("Owner customer id cannot be empty.", nameof(customerId));

            OwnerCustomerId = customerId;
            UpdateAudit();
        }

        /// <summary>Permanently deactivate tenant. Cannot deactivate an already inactive tenant.</summary>
        public void Deactivate(string reason)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Tenant is already inactive.");

            Status = TenantStatus.Inactive;
            UpdateAudit();
            AddDomainEvent(new TenantDeactivatedEvent(Id.Value, reason, DateTime.UtcNow));
        }

        /// <summary>Update tenant profile (name + settings).</summary>
        public void UpdateProfile(string name, TenantSettings settings)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update profile of an inactive tenant.");

            Name = name;
            Settings = settings;
            UpdateAudit();
        }

        /// <summary>
        /// Tenant Profile Page (2026-07-21): Update URL slug for /store/{slug} route.
        /// Slug must be lowercase, alphanumeric + hyphens, max 100 chars. Null clears the slug.
        /// Uniqueness is enforced at the infrastructure layer (unique index in TenantConfiguration).
        /// </summary>
        public void UpdateSlug(string? slug)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update slug of an inactive tenant.");

            if (!string.IsNullOrWhiteSpace(slug))
            {
                slug = slug.Trim().ToLowerInvariant();
                if (slug.Length > 100)
                    throw new ArgumentException("Slug must be at most 100 characters.", nameof(slug));
                if (!System.Text.RegularExpressions.Regex.IsMatch(slug, @"^[a-z0-9]+(?:-[a-z0-9]+)*$"))
                    throw new ArgumentException("Slug must be lowercase, alphanumeric, hyphen-separated.", nameof(slug));
            }
            else
            {
                slug = null;
            }

            Settings = Settings.WithSlug(slug);
            UpdateAudit();
        }

        /// <summary>
        /// Sprint 7 — Set commerce mode override for this tenant.
        /// Inherit = use global setting. Marketplace/Reseller = ép mode cho tenant này.
        /// Affects future orders only (past orders keep snapshot).
        /// </summary>
        public void UpdateCommerceModeOverride(CommerceMode mode)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update commerce mode override of an inactive tenant.");

            Settings = Settings.WithCommerceModeOverride(mode);
            UpdateAudit();
        }

        /// <summary>
        /// W8 (H4 deferred from W2): Set TenantType + AccountingStandard for feature flag routing.
        /// Used to classify existing tenants created via CreateCompany (which doesn't set Type).
        /// Cannot change Type of an already-classified tenant (one-way classification).
        /// </summary>
        public void SetTenantType(TenantType type, AccountingStandard? standard = null)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update tenant type of an inactive tenant.");
            if (Type is not null && Type != type)
                throw new InvalidOperationException($"Tenant is already classified as {Type}. Cannot change to {type}.");

            Type = type;
            if (standard is not null)
                AccountingStandard = standard;
            UpdateAudit();
        }

        /// <summary>
        /// TT 71/2024 (2026-10-01): Mark this tenant as an Hợp tác xã (HTX) + Chế độ kế toán HTX.
        /// HtxProfile (Membership Infrastructure) is the authoritative marker for "tenant is an HTX"
        /// (quyết định A1) — so this method ALLOWS transition from any existing Type (null/HKD/
        /// Enterprise_*) since an HtxProfile can only be created once and denotes a real legal-form
        /// change (the tenant IS the HTX that other businesses join). One-way + audited, same as
        /// SetTenantType. Used by HtxProfileService.GetOrCreateAsync + startup backfill (Q3).
        /// </summary>
        public void MarkAsHtx()
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot mark an inactive tenant as HTX.");
            if (Type == TenantType.HTX)
                return; // idempotent

            Type = TenantType.HTX;
            AccountingStandard = global::VanAn.Shared.Domain.AccountingStandard.TT71_2024;
            UpdateAudit();
        }

        /// <summary>
        /// TT 71/2024 (2026-10-15, user directive): Reverse conversion — HTX → Công ty/HKD.
        /// Mirrors MarkAsHtx (one-way audited transition) but in the opposite direction.
        /// Guard: tenant MUST currently be HTX; inactive → throw.
        /// NOTE: HtxProfile removal + member guard are enforced at service layer (HtxProfileService.RevertAsync),
        /// NOT here — Domain stays pure (no reference to membership aggregate).
        /// </summary>
        public void RevertTenantType(TenantType targetType, AccountingStandard? targetStandard)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update tenant type of an inactive tenant.");
            if (Type != TenantType.HTX)
                throw new InvalidOperationException($"Tenant is not an HTX (Type={Type}). Cannot revert to {targetType}.");
            if (targetType == TenantType.HTX)
                throw new InvalidOperationException("Cannot revert to HTX — use MarkAsHtx instead.");

            Type = targetType;
            AccountingStandard = targetStandard;
            UpdateAudit();
        }

        /// <summary>
        /// Regime-lock (2026-10-30): Bầu chọn chuẩn kế toán tự nguyện (override) — ví dụ HKD chọn
        /// áp dụng TT 58/2026 theo Điều 2.2, hoặc DN siêu nhỏ chọn TT 133. Null = bỏ override,
        /// về chuẩn mặc định của loại hình. Validation "chuẩn có hợp lệ cho Type" nằm ở service
        /// layer (AccountingStandardRules) — Domain chỉ lưu trạng thái.
        /// </summary>
        public void ElectAccountingStandard(AccountingStandard? standard)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update accounting standard of an inactive tenant.");

            AccountingStandard = standard;
            UpdateAudit();
        }

        /// <summary>
        /// Regime-lock (2026-10-30): Phương pháp nộp thuế DNSN theo TT 58/2026 (Điều 4-8) —
        /// quyết định danh mục sổ kế toán bắt buộc của DN siêu nhỏ / HKD bầu chọn TT 58.
        /// </summary>
        public void SetDnsnTaxMethod(DnsnTaxMethod? method)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update tax method of an inactive tenant.");

            Settings = Settings.WithDnsnTaxMethod(method);
            UpdateAudit();
        }

        /// <summary>
        /// Wave 5: Set default industry sector for HKD Group 2 reporting (TT 152 S2a/S2b).
        /// Only meaningful for HouseholdBusiness tenants. Used as fallback when Order.IndustrySector is NULL.
        /// </summary>
        public void SetDefaultIndustrySector(IndustrySector? sector)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot update industry sector of an inactive tenant.");
            DefaultIndustrySector = sector;
            UpdateAudit();
        }

        /// <summary>
        /// D9 Option B: Mark an HKD tenant as converted to a DN successor.
        /// Sets Status=Converted (read-only historical) + links successor + records conversion timestamp.
        /// Raises TenantConvertedEvent.
        ///
        /// Guards:
        /// - Inactive tenant cannot convert (archived, no business activity to migrate).
        /// - Already-converted tenant cannot re-convert (one-way conversion per D9).
        /// - H2 decision 2026-07-04: Suspended tenant CAN convert — business rationale:
        ///   HKD bị đình chỉ do nợ/thủ tục, chủ muốn chuyển sang DN để hoạt động lại dưới tư cách pháp nhân mới.
        ///   Conversion tạo DN mới (Active) + HKD cũ thành read-only historical. Nợ/thủ tục của HKD
        ///   không tự động chuyển sang DN — đó là quyết định của cơ quan thuế, không phải hệ thống kế toán.
        /// - H3 fix: successorTenantId must not be empty (Guid.Empty) — would create untraceable link.
        /// </summary>
        public void MarkConvertedTo(TenantId successorTenantId)
        {
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot convert an inactive tenant.");
            if (Status == TenantStatus.Converted)
                throw new InvalidOperationException("Tenant is already converted.");
            if (successorTenantId.IsEmpty())
                throw new ArgumentException("Successor tenant id cannot be empty.", nameof(successorTenantId));

            Status = TenantStatus.Converted;
            SuccessorTenantId = successorTenantId;
            ConvertedAt = DateTime.UtcNow;  // H1 fix: record conversion timestamp on HKD side (audit trail)
            UpdateAudit();
            AddDomainEvent(new TenantConvertedEvent(Id.Value, successorTenantId.Value, DateTime.UtcNow));
        }

        // ── Query helpers ─────────────────────────────────────────────────────
        public bool IsActive() => Status == TenantStatus.Active;
        public bool IsSuspended() => Status == TenantStatus.Suspended;
        public bool IsConverted() => Status == TenantStatus.Converted;
        public bool IsPending() => Status == TenantStatus.Pending;  // Crawl-to-Onboard (2026-08-25)
        public bool IsConversionOf(TenantId predecessor) => PredecessorTenantId == predecessor;
        public bool IsHouseholdBusiness() => BusinessType == BusinessType.HouseholdBusiness;
        public bool IsCompany() => BusinessType == BusinessType.Company;

        // ── Phase 1: Multi-VPS routing ────────────────────────────────────────

        /// <summary>
        /// Phase 1 (Multi-VPS Checkout): Assign this tenant to a ShopERP hosting instance.
        /// Used by Gateway router to determine which VPS to forward HTTP requests to.
        /// </summary>
        /// <param name="shopInstanceId">The ShopInstance Id (must not be Guid.Empty).</param>
        public void AssignToShopInstance(Guid shopInstanceId)
        {
            if (shopInstanceId == Guid.Empty)
                throw new ArgumentException("ShopInstanceId cannot be empty.", nameof(shopInstanceId));
            ShopInstanceId = shopInstanceId;
            UpdateAudit();
        }

        /// <summary>
        /// Bug 1 fix (approved 2026-08-03): Change BusinessType for a tenant (SystemAdmin correction).
        /// Use case: tenant created with wrong type, needs correction before any accounting data exists.
        ///
        /// Guards:
        /// - Cannot change if tenant is Inactive (archived).
        /// - Cannot change if tenant is Converted (historical record, read-only).
        /// - Cannot change to HouseholdBusiness without HKDGroup.
        /// - Cannot change to Company with HKDGroup (must be null).
        /// - Data integrity guard (enforced at service layer): block if tenant has ANY AccountingEntry.
        ///
        /// Side effects:
        /// - Syncs TenantType for feature flag routing: HKD → TenantType.HKD, Company → keep existing Type or null.
        /// - Raises TenantBusinessTypeChangedEvent for audit trail.
        /// </summary>
        public void ChangeBusinessType(BusinessType newType, HKDGroup? hkdGroup, string reason)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            if (Status == TenantStatus.Inactive)
                throw new InvalidOperationException("Cannot change business type of an inactive tenant.");
            if (Status == TenantStatus.Converted)
                throw new InvalidOperationException("Cannot change business type of a converted tenant.");
            if (newType == BusinessType.HouseholdBusiness && hkdGroup is null)
                throw new ArgumentException("HKDGroup is required when changing to HouseholdBusiness.", nameof(hkdGroup));
            if (newType == BusinessType.Company && hkdGroup is not null)
                throw new ArgumentException("HKDGroup must be null for Company tenants.", nameof(hkdGroup));

            BusinessType = newType;
            HKDGroup = hkdGroup;
            // Sync TenantType for feature flag routing (VasFeatureFlagService.CanAccessVasReportsAsync)
            if (newType == BusinessType.HouseholdBusiness)
            {
                Type = TenantType.HKD;
            }
            // For Company: keep existing Type (Enterprise_SME/Large/SuperSmall) or leave null
            // (SetTenantType can be called separately to classify Enterprise subtype)
            UpdateAudit();
            AddDomainEvent(new TenantBusinessTypeChangedEvent(Id.Value, newType, hkdGroup, reason, DateTime.UtcNow));
        }
    }
}
