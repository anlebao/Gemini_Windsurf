# TASK CARD PR5B — HTX + PARTNER EXPANSION (External onboarding completion + regional partner networks)

> Status: 🔵 READY (2026-12-15) — SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §13 Phase 5 · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §3 Phase 5: “HTX deployment trên Membership aggregate hiện có + external tenant onboarding + regional network config” · Depends: **PR5A đã merge** (credential issuer/presentation verification) + Membership/HTX infrastructure hiện có
> Phạm vi: reuse `TenantRegistration` intake; completion checklist cho external tenant/HTX; regional `PartnerNetwork` + tenant membership/trust policy; tích hợp acceptance metadata vào credential verification. KHÔNG xây lại membership HTX, capital/governance, tenant provisioning, hay credential core đã có.
>
> **TDD bắt buộc:** viết test T1–T32 (§8) TRƯỚC, xem fail, mới implement. Không implement entity/service/endpoint/UI chưa có test.
>
> **HARD STOP riêng card này:** không tự động activate issuer/network chỉ vì onboarding xong. HTX setup có thể tạo PendingReview; quyết định trust vẫn do SystemAdmin. Không sửa `MembershipApplicationService`/capital/governance nếu không cần cho integration glue.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| H-1 | HTX = Tenant + `HtxProfile` hiện có; membership/capital/governance tái dùng nguyên vẹn | PR5B chỉ completion checklist + issuer/network wiring. Không viết lại member registry/application/document/capital |
| H-2 | External intake vẫn là `TenantRegistration` hiện có | Chỉ additive fields cho partner type/region/desired network. Không tạo registration system song song |
| H-3 | `MarkOnboarded` hiện có giữ nguyên semantics; completion partner là bước riêng idempotent | Tránh làm hỏng onboarding tenant hiện tại khi thiếu charter/network. SysAdmin có thể retry completion an toàn |
| H-4 | HTX completion không auto-trust | Tạo/cập nhật `HtxProfile`, mark tenant HTX/TT71 qua service hiện có, tạo `CredentialIssuer` **PendingReview**. SystemAdmin phải Activate thủ công qua PR5A |
| H-5 | Partner network là cấu hình trust/commercial rollout, không phải consent boundary | Khách vẫn kiểm soát presentation. Network policy chỉ quyết định credential có được tenant chấp nhận (`acceptedByTenantPolicy`) hay không; không cấm khách chia sẻ |
| H-6 | Platform credentials là baseline trust; HTX-member credentials cần network opt-in | `IdentityVerified`/`BusinessLicenseVerified` do Platform issuer mặc định accepted; `HtxMemberActive` chỉ accepted nếu verifier chính là HTX issuer hoặc tenant thuộc active network có `TrustHtxMemberCredentials=true` |
| H-7 | Network membership lifecycle có review | Tenant add vào network mặc định `PendingApproval`; SystemAdmin approve → Active. Suspend/remove không xóa lịch sử |
| H-8 | Không tạo public issuer/region discovery trong PR5B | UI SysAdmin + thin verification metadata trước. Public regional directory là sản phẩm sau khi pilot |
| H-9 | Additive-only, platform-level PG | Không SQLite mirror cho network config trong phase này; ShopERP admin đọc qua Gateway internal/public admin APIs theo pattern hiện có |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify bằng code)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Tenant registration entity | `1_Shared/Domain/Aggregates/TenantAggregate/TenantRegistration.cs` — lifecycle Submitted→Contacted→Onboarded/Rejected, platform-level `TenantId=Guid.Empty` sentinel | Extend additive optional intake metadata; không tạo form lifecycle mới |
| Registration service/controller | `3_CoreHub/Services/Registrations/TenantRegistrationService.cs`; `2_Gateway/Controllers/TenantRegistrationController.cs` — anonymous rate-limited submit + SysAdmin queue/contact/onboard/reject | Reuse hoàn toàn; chỉ mở rộng DTO optional + admin completion endpoint mới |
| Registration admin UI | `5_WebApps/ShopERP/Components/Pages/Admin/TenantRegistrations.razor` route `/admin/tenant-registrations` | Thêm hiển thị partner type/network + action “Hoàn tất partner setup” |
| HTX marker/service | `HtxProfile` entity; `HtxProfileService.GetOrCreateAsync` tạo profile + `tenant.MarkAsHtx()` + publish `vanan.cloud.tenant.type.changed` | Completion gọi service này, không tự mutate Tenant.Type |
| HTX admin capabilities | `2_Gateway/Controllers/HtxAdminController.cs` — capital, membership lookup, governance, funds, revenue/cost, patronage, documents | Out of scope duplication; chỉ validate prerequisite/link tới surfaces hiện có |
| Membership aggregate | `Member`, `MembershipApplication`, `MembershipDocument`, `ConsentRecord` + services trong `3_CoreHub/Services/Membership/` | Nguồn credential HtxMemberActive của PR5A/reconcile; không sửa lifecycle |
| Tenant type | `TenantType.HTX=5`; `AccountingStandard.TT71_2024` (`1_Shared/Domain.cs` L4957-4973) | Completion checklist assert đúng type/standard sau `GetOrCreateAsync` |
| Credential issuer/presentation | PR5A entities/services/endpoints | Completion ensure issuer PendingReview; verification thêm acceptance metadata bằng network trust |

---

## 3. DATA MODEL — ADDITIVE ONLY (Gateway PG)

Đặt aggregate mới:

```
1_Shared/Domain/Aggregates/PartnerNetworkAggregate/
  PartnerNetwork.cs
  PartnerNetworkTenant.cs
  PartnerNetworkTypes.cs
```

### 3.1. Enums

```csharp
public enum PartnerNetworkStatus { Draft = 1, Active = 2, Suspended = 3, Archived = 4 }
public enum PartnerNetworkTenantStatus { PendingApproval = 1, Active = 2, Suspended = 3, Removed = 4 }
public enum PartnerNetworkTenantRole { Member = 1, Hub = 2 }
public enum RegistrationPartnerType { StandardMerchant = 1, CooperativeHtx = 2, NetworkPartner = 3 }
```

### 3.2. `PartnerNetwork`

```csharp
public class PartnerNetwork : BaseEntity
{
    public string Code { get; private set; } = "";          // unique, lowercase slug 3-64: [a-z0-9-]
    public string DisplayName { get; private set; } = "";   // 3-120
    public string RegionCode { get; private set; } = "";    // platform-defined rollout region, 2-32
    public string RegionName { get; private set; } = "";    // display, 2-120
    public Guid? ManagingHtxTenantId { get; private set; }  // logical tenant id, nullable
    public PartnerNetworkStatus Status { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTime? ActivatedAt { get; private set; }
    public string? StatusReason { get; private set; }

    public static PartnerNetwork Create(...);
    public void Activate(Guid reviewerUserId);
    public void Suspend(Guid actorUserId, string reason);
    public void Archive(Guid actorUserId, string reason);
    public void AssignManagingHtx(Guid? htxTenantId, Guid actorUserId);
}
```

Rules:
- Pseudo platform tenant như vault/registration vì network là cross-tenant.
- `Code` normalize lowercase trim; unique index.
- Archive terminal; suspended có thể activate lại nếu chưa archived.
- ManagingHtx nếu có phải tenant tồn tại, type HTX, active — service validate.

### 3.3. `PartnerNetworkTenant`

```csharp
public class PartnerNetworkTenant : BaseEntity
{
    public Guid NetworkId { get; private set; }
    public Guid TenantIdValue { get; private set; }          // logical tenant id
    public PartnerNetworkTenantRole Role { get; private set; }
    public PartnerNetworkTenantStatus Status { get; private set; }
    public bool TrustPlatformCredentials { get; private set; }   // default true
    public bool TrustHtxMemberCredentials { get; private set; }  // default false
    public bool TrustBusinessLicenseCredentials { get; private set; } // default true
    public DateTime JoinedAt { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public DateTime? RemovedAt { get; private set; }
    public string? StatusReason { get; private set; }

    public static PartnerNetworkTenant Join(...);            // default PendingApproval
    public void Approve(Guid reviewerUserId);
    public void Suspend(Guid actorUserId, string reason);
    public void Remove(Guid actorUserId, string reason);
    public void UpdateTrustPolicy(bool platform, bool htxMember, bool businessLicense, Guid actorUserId);
}
```

Rules:
- Unique filtered active membership per `(NetworkId,TenantIdValue)` where status in Pending/Active/Suspended. Removed có thể join lại bằng row mới hoặc reactivate theo implementation chọn một chuẩn; card chọn **row mới**, giữ lịch sử row cũ Removed.
- `Hub` chỉ cho tenant type HTX; validate service.
- Trust flags không ảnh hưởng consent; chỉ acceptance metadata.
- Không xóa vật lý membership.

### 3.4. Extend `TenantRegistration` additive columns

Thêm vào entity hiện có, không child table:

```csharp
public RegistrationPartnerType PartnerType { get; private set; } = RegistrationPartnerType.StandardMerchant;
public string? RegionCode { get; private set; }
public string? DesiredNetworkCode { get; private set; }
```

- Factory optional params default null ⇒ existing callers compile/behavior không đổi.
- Validate `DesiredNetworkCode` normalize lowercase; required nếu PartnerType=NetworkPartner; optional cho CooperativeHtx (HTX có thể là hub của network).
- `RegionCode` tối đa 32; không validate hành chính thật vì đây là rollout code platform-defined.
- Migration ADD columns nullable/default; không backfill phức tạp.

---

## 4. BACKEND SERVICES

### 4.1. `3_CoreHub/Services/PartnerNetworks/IPartnerNetworkService.cs` + implementation

```csharp
Task<Guid> CreateNetworkAsync(CreatePartnerNetworkRequest request, Guid actorUserId, CancellationToken ct);
Task ActivateNetworkAsync(Guid networkId, Guid reviewerUserId, CancellationToken ct);
Task SuspendNetworkAsync(Guid networkId, Guid actorUserId, string reason, CancellationToken ct);
Task ArchiveNetworkAsync(Guid networkId, Guid actorUserId, string reason, CancellationToken ct);
Task AssignManagingHtxAsync(Guid networkId, Guid? htxTenantId, Guid actorUserId, CancellationToken ct);

Task<Guid> AddTenantAsync(Guid networkId, Guid tenantId, PartnerNetworkTenantRole role, Guid actorUserId, CancellationToken ct);
Task ApproveTenantAsync(Guid networkId, Guid tenantId, Guid reviewerUserId, CancellationToken ct);
Task SuspendTenantAsync(Guid networkId, Guid tenantId, Guid actorUserId, string reason, CancellationToken ct);
Task RemoveTenantAsync(Guid networkId, Guid tenantId, Guid actorUserId, string reason, CancellationToken ct);
Task UpdateTrustPolicyAsync(Guid networkId, Guid tenantId, UpdateNetworkTrustPolicyRequest request, Guid actorUserId, CancellationToken ct);

Task<IReadOnlyList<PartnerNetworkDto>> ListNetworksAsync(bool includeArchived, CancellationToken ct);
Task<PartnerNetworkDetailDto?> GetNetworkAsync(Guid networkId, CancellationToken ct);
```

Validation:
- Network chỉ tenant operations khi network Active; có thể add tenant vào Draft để chuẩn bị nhưng không approve được cho tới khi Active — chọn rõ trong test.
- Tenant phải tồn tại, không deleted, status Active/Pending theo rollout policy. Không cho tenant suspended/inactive join Active.
- Role Hub ⇒ tenant type HTX.
- Duplicate active/pending membership → trả membership hiện có hoặc conflict deterministic; idempotent nếu cùng actor/retry.

### 4.2. `PartnerNetworkTrustService`

```csharp
public interface IPartnerNetworkTrustService
{
    Task<CredentialAcceptanceDecision> ResolveAsync(
        Guid verifierTenantId, CustomerCredentialType credentialType, Guid issuerTenantIdOrPlatform, CancellationToken ct);
}

public sealed record CredentialAcceptanceDecision(
    bool Accepted,
    string Reason,                    // platform_baseline | issuer_self | network_opt_in | network_opt_out | no_network_trust | issuer_suspended | policy_unavailable
    IReadOnlyList<string> NetworkCodes);
```

Rules:
1. `IdentityVerified` và `BusinessLicenseVerified` do Platform issuer ⇒ baseline accepted=true nếu issuer Platform Active.
2. `HtxMemberActive`:
   - verifierTenantId == issuer tenant ⇒ accepted (`issuer_self`).
   - else accepted nếu tenant có ít nhất một membership Active trong network Active có `TrustHtxMemberCredentials=true`.
   - otherwise false (`no_network_trust`).
3. Nếu tenant-specific network row sets platform/business false, union logic: false không override baseline platform? **Quyết định:** platform/business flags cho phép tenant opt-out. Nếu tenant thuộc ít nhất một active network thì evaluate flags union; nếu không thuộc network nào dùng baseline true. Nếu tất cả networks đều false → accepted=false reason `network_opt_out`.
4. Return network codes đã match để audit/debug nhưng không hiển thị cho staff nếu không cần; response API chỉ cần boolean/reason machine-readable.

### 4.3. Tích hợp PR5A verification

Mở rộng response `VerifyCredentialPresentationResult` trong PR5A additive:

```csharp
public sealed record VerifiedCredentialSummary(
    string CredentialType,
    string IssuerDisplayName,
    string Status,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    bool AcceptedByTenantPolicy,
    string AcceptanceReason);
```

- Trường mới additive/optional cho backward compatibility nếu client cũ.
- Acceptance metadata KHÔNG quyết định credential cryptographic/business validity; chỉ là tenant policy.
- Không chặn consumption nếu `accepted=false` — khách đã chủ động present. Staff thấy badge “Không nằm trong network trust”.
- Nếu tenant policy service lỗi → fail-safe cho display: `accepted=false`, reason `policy_unavailable`, nhưng credential validity vẫn trả. Ghi warning. Không làm verification outage vì network config phụ.

### 4.4. Partner onboarding completion service — `3_CoreHub/Services/Registrations/PartnerOnboardingCompletionService.cs`

```csharp
public interface IPartnerOnboardingCompletionService
{
    Task<PartnerOnboardingCompletionResult> CompleteAsync(
        Guid registrationId, CompletePartnerOnboardingRequest request, Guid sysAdminUserId, CancellationToken ct);
}

public sealed record CompletePartnerOnboardingRequest(
    string? CharterVersion,
    string? TermsVersion,
    string? NetworkCodeOverride,
    bool CreateNetworkMembership = true);

public sealed record PartnerOnboardingCompletionResult(
    bool HtxProfileReady,
    bool TenantTypeReady,
    bool CredentialIssuerPendingOrActive,
    Guid? CredentialIssuerId,
    bool NetworkMembershipPendingOrActive,
    Guid? NetworkId,
    IReadOnlyList<string> Warnings);
```

Flow:
1. Load registration; phải status Onboarded và có `OnboardedTenantId`.
2. Validate tenant tồn tại Active/Pending, không deleted.
3. Nếu `PartnerType=CooperativeHtx`:
   - Nếu chưa HtxProfile: bắt buộc `CharterVersion` + `TermsVersion` trong request; nếu thiếu → 400/409 rõ.
   - Gọi `IHtxProfileService.GetOrCreateAsync` — không tự mutate tenant type.
   - Reload tenant assert Type=HTX + AccountingStandard=TT71_2024.
   - Ensure `CredentialIssuer` type Htx cho tenant: nếu chưa có → tạo PendingReview; nếu Pending/Active → reuse; nếu Suspended/Revoked → không tự revive, thêm warning/admin phải xử lý.
   - Network membership role `Hub` nếu desired network.
4. Nếu `PartnerType=NetworkPartner`: role `Member`; không tạo HtxProfile/issuer.
5. Nếu `StandardMerchant`: không network/issuer trừ khi DesiredNetworkCode có giá trị — xử lý như NetworkPartner nhưng giữ partner type nguyên.
6. Network lookup by normalized code; phải Active. Nếu không tồn tại/không active → warning và không fail toàn bộ completion (HTX issuer vẫn setup).
7. Membership join idempotent: nếu đã Pending/Active/Suspended → reuse/warn; nếu Removed → tạo row mới PendingApproval.
8. Không auto-approve network và không auto-activate issuer.
9. Retry endpoint phải cho cùng kết quả, không duplicate issuer/membership.

---

## 5. API CONTRACT

### 5.1. Extend registration intake (backward compatible)

`POST /api/v1/tenant-registrations` request thêm optional:

```json
{
  "partnerType": "standardMerchant|cooperativeHtx|networkPartner",
  "regionCode": "mekong-west",
  "desiredNetworkCode": "htx-an-giang"
}
```

- Omit/null → `StandardMerchant` — existing forms không đổi.
- Turnstile/rate-limit/honeypot giữ nguyên.
- Không collect charter/terms public; SysAdmin nhập lúc completion.
- RegistrationDto trả thêm 3 fields cho admin queue.

### 5.2. Completion endpoint — có thể đặt `PartnerOnboardingAdminController.cs`

`POST /api/v1/admin/partner-onboarding/registrations/{registrationId:guid}/complete` — SystemAdmin.

Response 200 `PartnerOnboardingCompletionResult`; errors:
- 404 registration/tenant không tồn tại
- 409 registration chưa Onboarded hoặc issuer suspended/revoked cần manual (nhưng vẫn có thể trả result với warning — chọn một contract và test; card chọn **200 + warnings** cho partial completion, 409 chỉ khi không thể tiếp tục như thiếu tenant/registration state)
- 400 thiếu charter/terms cho HTX mới

### 5.3. Network admin — `PartnerNetworksAdminController.cs`

| Endpoint | Auth | Mục đích |
|---|---|---|
| `POST /api/v1/admin/partner-networks` | SystemAdmin | create Draft |
| `GET /api/v1/admin/partner-networks?includeArchived=false` | SystemAdmin | list |
| `GET /api/v1/admin/partner-networks/{id}` | SystemAdmin | detail + tenant memberships |
| `POST /api/v1/admin/partner-networks/{id}/activate` | SystemAdmin | activate |
| `POST /api/v1/admin/partner-networks/{id}/suspend` | SystemAdmin | suspend reason |
| `POST /api/v1/admin/partner-networks/{id}/archive` | SystemAdmin | archive terminal reason |
| `POST /api/v1/admin/partner-networks/{id}/managing-htx` | SystemAdmin | assign/clear managing HTX |
| `POST /api/v1/admin/partner-networks/{id}/tenants` | SystemAdmin | add tenant → PendingApproval |
| `POST /api/v1/admin/partner-networks/{id}/tenants/{tenantId}/approve` | SystemAdmin | approve |
| `POST .../suspend` / `POST .../remove` | SystemAdmin | lifecycle |
| `PUT /api/v1/admin/partner-networks/{id}/tenants/{tenantId}/trust-policy` | SystemAdmin | update 3 trust flags |

Validation/error semantics giống các admin controller hiện có; thin controller.

---

## 6. IMPLEMENTATION — UI

### 6.1. Extend `/admin/tenant-registrations`
- Hiển thị columns/badges: partner type, region, desired network.
- Khi registration Onboarded: action “Hoàn tất partner setup”.
- Nếu CooperativeHtx: modal/form nhập `CharterVersion` + `TermsVersion` (prefill nếu profile đã có thì không cần), optional network override.
- Hiển thị checklist kết quả: HtxProfile, Tenant type/standard, issuer pending, network membership pending. Warnings dùng VanAnAlert.
- Không cho admin chỉnh sửa registration public fields sau submit trong scope này.

### 6.2. New `/admin/partner-networks`
- Page mới trong ShopERP Admin, UI Platform components; thêm NavMenu/Sitemap + E2E (Gate 4).
- List network: code, name, region, status, managing HTX, active tenant count.
- Detail: tenant memberships + approve/suspend/remove + trust flags checkboxes.
- Chỉ SystemAdmin. Không expose cho tenant owner trong phase này.

### 6.3. Verification UI metadata
- ShopERP partner verify surface từ PR5A hiển thị thêm badge:
  - accepted=true: “Được network chấp nhận”
  - false: “Không nằm trong network trust — kiểm tra thủ công”
- Không hiển thị network codes nội bộ cho staff thường trừ khi cần debug admin.

---

## 7. REGRESSION GUARDS

1. Merchant registration hiện tại omit partner fields → vẫn submit/list/onboard như cũ.
2. `MarkOnboarded` hiện tại không tự tạo network/issuer; chỉ completion endpoint mới làm.
3. HTX membership application/capital/governance tests hiện có không đổi.
4. Tenant không HTX không thể role Hub/managing HTX/issuer Htx.
5. Network suspended/archived không được dùng cho trust acceptance.
6. Membership Removed không còn ảnh hưởng trust; rejoin tạo Pending mới.
7. Credential verification PR5A vẫn consume/validate như cũ; acceptance fields additive, không làm vỡ client cũ.
8. SystemAdmin-only endpoints thật sự reject tenant owner/staff thường.

---

## 8. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

### 8.1. Domain tests

| # | Test |
|---|---|
| T1 | `PartnerNetwork.Create` normalize/validate code slug, display/region length, status Draft |
| T2 | Network transitions Draft→Active→Suspended→Active; Archived terminal; invalid transitions throw |
| T3 | `PartnerNetworkTenant.Join` default PendingApproval, trust defaults platform/business true, htx false |
| T4 | Approve/Suspend/Remove guards; Removed không approve lại; trust update validate actor non-empty |
| T5 | `TenantRegistration.Create` optional partner fields backward compatible; NetworkPartner thiếu DesiredNetworkCode → invalid |

### 8.2. Network service tests

| # | Test |
|---|---|
| T6 | Create duplicate network code different case → conflict/idempotent deterministic; no duplicate row |
| T7 | Assign managing HTX valid type HTX active → success; tenant thường/nonexistent → reject |
| T8 | Add tenant member/hub validate tenant exists + Hub chỉ HTX |
| T9 | Duplicate pending/active membership không duplicate; Removed có thể rejoin row mới |
| T10 | Approve tenant chỉ khi network Active; tenant suspended platform-wide không active approve |
| T11 | Suspend/remove membership loại khỏi trust resolution ngay |
| T12 | Trust policy update persist đúng 3 flags + audit actor/time |

### 8.3. Trust resolution tests

| # | Test |
|---|---|
| T13 | Platform Identity/Business credential + tenant không thuộc network → accepted baseline true |
| T14 | Tenant thuộc network opt-out business → BusinessLicense accepted=false reason network_opt_out |
| T15 | HtxMember verifier chính issuer tenant → accepted issuer_self |
| T16 | HtxMember verifier tenant trong active network trustHtx=true → accepted network_opt_in |
| T17 | Network suspended/archived hoặc membership pending/suspended/removed → không tính trust |
| T18 | HtxMember tenant không network/trust false → accepted=false no_network_trust |
| T19 | Nhiều networks: một network true → union accepted true; network codes deterministic order |

### 8.4. Completion tests

| # | Test |
|---|---|
| T20 | Registration chưa Onboarded hoặc thiếu OnboardedTenantId → 409, không side effect |
| T21 | CooperativeHtx thiếu charter/terms khi chưa profile → 400; không mutate tenant type |
| T22 | CooperativeHtx happy path: HtxProfile created qua service, tenant Type=HTX + TT71, issuer PendingReview, no auto Active |
| T23 | Completion retry 2 lần idempotent: không duplicate HtxProfile/issuer/membership |
| T24 | Issuer hiện Suspended/Revoked → completion trả warning, không reactivate |
| T25 | Desired network valid Active → membership role Hub/Member đúng và PendingApproval; invalid network → warning nhưng HTX setup vẫn hoàn tất |
| T26 | NetworkPartner chỉ tạo membership Member; không tạo HtxProfile/issuer |
| T27 | StandardMerchant omit fields → result no-op success; registration flow cũ regression |

### 8.5. API/UI/security tests

| # | Test |
|---|---|
| T28 | Public submit registration backward compatible + optional partner fields persist; invalid enum/network format 400; rate-limit/honeypot giữ nguyên |
| T29 | Network admin endpoints reject non-SystemAdmin 401/403; validation errors không 500 |
| T30 | Verify presentation response có `acceptedByTenantPolicy` + reason; policy service lỗi → false/policy_unavailable nhưng credential vẫn trả |
| T31 | bUnit TenantRegistrations: hiển thị partner badges; HTX completion yêu cầu charter/terms; warnings render đúng |
| T32 | bUnit PartnerNetworks: create/approve/trust update flows render qua UI Platform; removed tenant không còn active count |

### 8.6. E2E (Gate 4 — sau implement + build xanh)
Spec `6_Testing/e2e-tests/priority-partner-networks.spec.ts`:
1. SysAdmin tạo network Draft → Activate → add tenant → Approve → trust flags đúng.
2. Submit registration `networkPartner` → onboard tenant → complete → membership PendingApproval.
3. Submit HTX → complete với charter/terms → HtxProfile/tenant type/issuer Pending; activate issuer thủ công qua PR5A.
4. Customer presentation HtxMemberActive verify ở tenant trong network trust → accepted badge true; tenant ngoài network → accepted=false nhưng credential vẫn valid.

---

## 9. ACCEPTANCE

- [ ] External tenant onboarding vẫn dùng `TenantRegistration`; optional partner metadata không phá flow merchant hiện có.
- [ ] Completion HTX tạo/validate HtxProfile + tenant Type HTX/TT71 qua service hiện có, tạo issuer chỉ PendingReview, retry idempotent.
- [ ] HTX membership/capital/governance hiện có không bị duplicate hoặc thay đổi behavior.
- [ ] Regional partner network có lifecycle rõ ràng, membership review, trust policy per tenant; không auto-trust.
- [ ] `HtxMemberActive` chỉ accepted khi issuer-self hoặc active network opt-in; platform credential baseline rõ ràng.
- [ ] Network policy không thay thế consent/presentation; khách vẫn kiểm soát chia sẻ.
- [ ] SysAdmin UI quản trị network + completion checklist hoạt động bằng UI Platform; page mới có NavMenu/Sitemap/E2E.
- [ ] T1–T32 viết trước + PASS local/CI; guard-check PASS; additive migration; E2E PASS sau deploy.

---

## 10. RV 5-LAYER (sau deploy — positive-data assert, rule T4)

1. **API:** tạo network test thật + tenant pilot → GET detail assert tenant membership Pending/Active cụ thể, không `200 []`.
2. **Static assets:** `/admin/partner-networks` bundle load không 404.
3. **Playwright runtime:** network detail không console error; approve click cập nhật trạng thái thật.
4. **UI flow:** registration HTX → onboard tenant thật → complete → checklist có issuer Pending; activate issuer → HtxMember credential verify accepted theo network trust.
5. **Manual browser:** suspend network/membership → verify mới hiển thị `accepted=false`; tenant registration merchant cũ regression pass.

STOP at first failure. Rollback: giữ schema additive, disable completion/network admin UI và set trust resolution degraded false; không xoá network/membership history.

---

## 11. DEPENDENCIES & OPEN QUESTIONS

**Depends cứng:** PR5A credential issuer/presentation; Membership/HTX hiện có; TenantRegistration hiện có. Đọc trước khi implement: `TenantRegistration.cs`, `TenantRegistrationService`, `TenantRegistrations.razor`, `HtxProfileService`, `HtxAdminController`, PR5A services/DTO thật.

| # | Open question — STOP hỏi owner nếu chưa rõ |
|---|---|
| OQ-1 | `RegionCode` là mã hành chính chuẩn (tỉnh/thành) hay rollout code nội bộ? Card chọn rollout code nội bộ để tránh phụ thuộc thay đổi hành chính; cần owner xác nhận danh mục ban đầu. |
| OQ-2 | NetworkPartner có cần hợp đồng/điều khoản đối tác riêng trước khi Active không? Card chỉ làm kỹ thuật PendingApproval; legal checklist vận hành cần owner/SysAdmin xác nhận ngoài hệ thống. |
| OQ-3 | Platform credentials baseline accepted cho mọi tenant có đúng mong muốn không? Nếu không, network config phải opt-in cả platform credentials và default verification sẽ chặt hơn. |
| OQ-4 | HTX hub có được quyền quản trị member tenants trong network không? Card v1 chỉ SystemAdmin quản trị để tránh cross-tenant authority chưa rõ. |
| OQ-5 | External tenant có cần đạt identity verification/business license trước khi join network Active không? Card không bắt buộc trong v1; nếu cần, thêm prerequisite vào `ApproveTenantAsync` trước khi implement. |
