# TASK CARD PR1D — VANAN PRIORITY: OPT-IN FLAGS + FEATURE FLAG + ONBOARDING INTRO

> Status: ✅ **RV PRODUCTION PASSED 16/12/2026** — pushed `d6d804c2` + docs `c0a73899`, CD deploy SUCCESS. RV evidence: L1 PG có đủ 3 cột `Customers` + `Priority_Enabled` + 9 purposes seeded v1 active · L2 flag OFF → `/me` featureEnabled=false (full 9 purposes vi-VN), opt-in 403 `priority_feature_disabled` · L3 flag ON tenant `a5b6c7d8` → opt-in → `priorityEnabled/priorityMode=true`, ledger 3 grants `{key}:{purpose}` + flags=t trong PG · L4 mode toggle 200 both directions + opt-out → revoke chỉ Presence+ProfileSharing (append-only 3 grant + 2 revoke, `RevokedConsentId` đúng) — **IdentityProcessing giữ nguyên** · L5 minor (<16) → 409 `minor_restricted`, flag MinorRestricted persist true (fail-closed by design) · N1 422 `missing_required_consents` với missingPurposes đúng · N2 no-token 401 · N3 tenant-isolation: tenant flag NULL → 403. Flags không down-sync SQLite — đúng spec §line 12 (PG source of truth, cột SQLite chỉ parity; đã verify cột tồn tại trong `/app/keys/vanan_shoperp.db` qua WAL). Notes: test customer `AA260799` left opt-out; tenant `a5b6c7d8` flag giữ ON làm pilot; CI `c0a73899` fail = AM-S24 pre-existing deterministic bug (fail cả `d110b510` — out of scope, cần card riêng); guest-stub `391e01b9` tạo trong shop-a SQLite khi probe by-device (harmless).
> SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.1/§7.1/§7.2/§8.5/D-LEGAL.3 · Plan `docs/AI/plans/vanan-priority-master-plan.md` Phase 1/PR1D/anti-regression §2 · Depends: **PR1A**
> Phạm vi: `Customer.PriorityEnabled/PriorityMode/MinorRestricted` additive migration cả PG/SQLite, `ShopFeatureSettingsEntity.Priority_Enabled` pattern `AIChat_Enabled`, consent purpose seeding, opt-in/opt-out/mode API, intro/opt-in flow trong KhachLink Profile, owner toggle trong ShopERP `/settings/shop-features`, regression flag-OFF. KHÔNG enforcement cache (PR1B), KHÔNG privacy dashboard (PR1C), KHÔNG Priority Hub/theme (PR2C).
>
> **TDD bắt buộc:** viết test T1–T46 (§10) TRƯỚC, xem fail, mới implement. Không implement migration/endpoint/component chưa có test. Test DB dùng SQLite thật `DataSource=test_{guid};Mode=Memory;Cache=Shared` theo `6_Tests/VanAn.Core.Tests/TestInfrastructure/VanAnDbContextTestFactory.cs:35` — CẤM EF InMemory.
>
> **Quyết định đã chốt (không tranh luận lại):**
> - **Feature flag OFF = behavior y hệt hiện tại.** `Priority_Enabled` default false/null-as-false. Khi OFF: KhachLink không hiện intro, opt-in API reject không ghi state, legacy Profile/store/checkout không đổi.
> - **Migration additive-only nghiêm ngặt:** cột mới là `bool?` nullable; null nghĩa false. Không alter/drop/rename cột cũ. Lý do nullable: tuân thủ master-plan anti-regression “ADD COLUMN nullable”.
> - **PG là source of truth cho priority flags.** SQLite có cột vì `Customer` là shared schema và để giữ parity, nhưng PR1D KHÔNG tạo replication channel mới cho flags. Enforcement/priority behavior server-side đọc canonical PG. Customer replication hiện tại chỉ stub/order/loyalty-driven — không được assume là full profile sync.
> - **`PriorityEnabled` ≠ `PriorityMode`:**
>   - `PriorityEnabled`: customer đã opt-in chương trình/network.
>   - `PriorityMode`: customer đang bật chế độ Priority hiện tại; có thể tạm tắt mà không rút consent.
> - **Opt-in không phải một checkbox tổng.** UI phải có toggle riêng cho từng purpose, copy rõ ràng. Required purposes chưa đủ thì không bật `PriorityEnabled`.
> - **Opt-out là privacy-protective:** tắt cả `PriorityEnabled` và `PriorityMode` ngay, sau đó revoke priority-purpose consents và sharing grants một cách idempotent. Tạm tắt mode chỉ set `PriorityMode=false`, không revoke consent.
> - **Minor protection:** `MinorRestricted=true` cấm opt-in/mode ON và force flags false. Không có public endpoint để clear minor flag trong Phase 1.
> - **Consent purpose seeding ownership:** PR1A tạo schema/catalog entity; PR1D sở hữu seed 9 purpose v1 + legal copy baseline trong migration PG. Không seed trùng ở PR1A.
> - **Không tạo app/csproj/service host mới.** Domain trong `1_Shared`, service trong `3_CoreHub`, API trong `2_Gateway`, UI trong KhachLink/ShopERP hiện có.

---

## 1. MỤC TIÊU / NON-GOALS

### 1.1. Mục tiêu backend/data
1. Thêm nullable flags trên `Customer`:
   - `PriorityEnabled`
   - `PriorityMode`
   - `MinorRestricted`
2. Thêm nullable toggle `Priority_Enabled` trên `ShopFeatureSettingsEntity` và DTO/service/sync hiện có.
3. Migration additive-only:
   - PG `VanAnDbContext`: `3_CoreHub/Infrastructure/Migrations/<timestamp>_AddPriorityOptInFlags.cs`
   - SQLite `ShopERPDbContext`: `5_WebApps/ShopERP/Migrations/<timestamp>_AddPriorityOptInFlags.cs`
   - PG seed purposes: `3_CoreHub/Infrastructure/Migrations/<timestamp>_SeedPriorityConsentPurposes.cs`
4. `IPriorityOnboardingService` trong CoreHub:
   - status, opt-in, opt-out, set mode;
   - validate feature flag + minor restriction + required consents;
   - idempotent/convergent khi retry sau partial failure.
5. Gateway API customer-facing:
   - `GET /api/v1/priority/me?tenantId=...`
   - `POST /api/v1/priority/opt-in`
   - `POST /api/v1/priority/opt-out`
   - `POST /api/v1/priority/mode`

### 1.2. Mục tiêu UI
1. ShopERP `/settings/shop-features`: owner toggle `Priority_Enabled` với copy cảnh báo pilot/consent.
2. KhachLink Profile: `PriorityOptInSection.razor`:
   - intro card khi chưa opt-in;
   - modal/expanded flow với granular consent toggles;
   - status card khi đã opt-in;
   - temporary mode toggle;
   - link tới privacy dashboard PR1C.
3. E2E `6_Testing/e2e-tests/priority-optin.spec.ts` theo Gate 4.

### 1.3. Non-goals
- Không implement enforcement/check-in/staff inbox.
- Không đổi theme premium hay route `/priority`.
- Không build guardian consent workflow; chỉ restricted flag/protection.
- Không replicate priority flags xuống SQLite bằng channel mới; nếu future phase cần local read, phải thiết kế sync riêng sau khi Q1 owner chốt.
- Không thêm `PriorityModeChanged` event trong card này trừ khi PR2A chứng minh cần; hiện monolith có thể xử lý trực tiếp.

---

## 2. CODE REUSE / EVIDENCE — KHÔNG VIẾT LẠI

| Nhu cầu | Precedent/file hiện có | Cách reuse |
|---|---|---|
| Customer canonical | `1_Shared/Domain.cs:877` `CustomerId`, `:892` `Customer`, constructor sync `Id = CustomerId.Value` tại `:925-933` | thêm properties/methods trong cùng entity, không tạo GlobalCustomer |
| Feature flag pattern | `3_CoreHub/Infrastructure/Entities/ShopFeatureSettingsEntity.cs` (`AIChat_Enabled` line ~79) | thêm `Priority_Enabled` nullable, default null/false |
| Feature DTO/service | `1_Shared/Services/IShopFeatureSettingsService.cs`, `3_CoreHub/Services/ShopFeatureSettingsService.cs` | thêm DTO prop, pass vào `UpdateToggles`, `ToDto`, `IsEnabledAsync` switch |
| Down-sync settings | `TenantSyncSubscriber.SyncFeatureSettingsAsync` → `UpsertSyncedSettingsAsync` | DTO additive tự round-trip; test không mất property |
| Up-sync settings | `vanan.shoperp.shop.feature.settings.changed` + Gateway `DataSyncSubscriber` | payload DTO additive; không đổi routing/subject |
| ShopERP settings UI | `5_WebApps/ShopERP/Components/Pages/Settings/ShopFeatures.razor` `/settings/shop-features` | thêm feature-row theo pattern `toggle-aichat`, update label map `_savedChanges` |
| KhachLink tenant context | `KhachLinkInstanceHttpService.GetByCurrentDomainAsync()` trả `OwnerTenantId` | intro/opt-in dùng OwnerTenantId của instance hiện tại; không tự resolve host rải rác |
| Profile component pattern | `5_WebApps/KhachLink/Pages/Profile.razor` + `MyConversationsSection` | component tự load trong `OnAfterRenderAsync`, localStorage token, fail-open hide |
| Customer auth API | `IdentityDocumentsController`/`MembershipApplicationsController` | copy `X-Customer-Token` + `CustomerTokenValidationHelper.ValidateAsync` |
| Consent writes | PR1A `IConsentService`, `ISharingGrantService` | orchestrate idempotent, không query ledger trực tiếp nếu service đủ |
| Schema parity | `6_Tests/VanAn.Integration.Tests/SharedSchemaParityTests.cs` | thêm/để test bắt 3 Customer columns + Priority_Enabled parity |
| SQLite test factory | `VanAnDbContextTestFactory.cs:35` | dùng SQLite thật cho unique/race/schema tests |

---

## 3. DOMAIN + FEATURE FLAG MODEL

### 3.1. `Customer` properties

Thêm vào `Customer` gần các preference/profile fields, không đặt trong navigation region:

```csharp
/// <summary>Priority network opt-in. Nullable DB column; null = false for legacy rows.</summary>
public bool? PriorityEnabled { get; protected set; }

/// <summary>Priority mode hiện tại. Nullable DB column; null = false.</summary>
public bool? PriorityMode { get; protected set; }

/// <summary>Restricted mode cho khách dưới 16 tuổi / cần guardian consent. Null = false legacy.</summary>
public bool? MinorRestricted { get; protected set; }
```

Domain methods bắt buộc:

```csharp
public void EnablePriority(bool modeOn = true)
{
    if (MinorRestricted == true)
        throw new InvalidOperationException("Minor-restricted customers cannot enable Priority.");
    PriorityEnabled = true;
    PriorityMode = modeOn;
    UpdateAudit();
}

public void DisablePriority()
{
    PriorityEnabled = false;
    PriorityMode = false;
    UpdateAudit();
}

public void SetPriorityMode(bool enabled)
{
    if (enabled && PriorityEnabled != true)
        throw new InvalidOperationException("Priority must be enabled before Priority Mode can turn on.");
    if (enabled && MinorRestricted == true)
        throw new InvalidOperationException("Minor-restricted customers cannot turn on Priority Mode.");
    PriorityMode = enabled;
    UpdateAudit();
}

public void ApplyMinorRestriction()
{
    MinorRestricted = true;
    PriorityEnabled = false;
    PriorityMode = false;
    UpdateAudit();
}

public void ClearMinorRestriction()
{
    // Chỉ internal/support workflow tương lai; không expose public API trong PR1D.
    MinorRestricted = false;
    UpdateAudit();
}
```

### 3.2. Birthday/minor detection

- Tuổi restriction threshold: **dưới 16 tuổi** theo D-LEGAL.3.
- Thêm helper domain deterministic `IsMinorAt(DateOnly birthday, DateOnly utcDate)` hoặc service helper pure.
- `SetBirthday` sau khi set birthday phải gọi protection nếu age <16:
  - nếu minor → `ApplyMinorRestriction()`.
  - nếu không minor → KHÔNG tự clear `MinorRestricted` vì flag có thể do support/legal set thủ công.
- Migration không backfill minor từ birthday hiện có để tránh thay đổi retroactive ngoài deploy. Opt-in service phải evaluate birthday hiện tại trước khi cho opt-in. Backfill/batch nếu cần là owner decision riêng.

### 3.3. `ShopFeatureSettingsEntity.Priority_Enabled`

```csharp
/// <summary>Priority network pilot toggle. Nullable; null = OFF for legacy rows.</summary>
public bool? Priority_Enabled { get; private set; }
```

- Constructor không cần set hoặc set null; runtime coalesce false.
- `UpdateToggles` thêm optional parameter cuối cùng `bool? priorityEnabled = null` để không break call sites cũ. **Null nghĩa preserve giá trị hiện có** (`Priority_Enabled = priorityEnabled ?? Priority_Enabled`), tuyệt đối không reset flag khi caller cũ chỉ update toggle khác; service/DTO mới luôn truyền bool explicit.
- `ToDto` trả `Priority_Enabled = entity.Priority_Enabled == true` (DTO non-null bool) để UI dễ bind.
- `UpsertCoreAsync` truyền DTO value.
- `IsEnabledAsync` switch thêm `nameof(ShopFeatureSettingsDto.Priority_Enabled)`.
- Không tạo SystemSetting riêng cho flag này; đây là first-class tenant feature setting theo master plan.

---

## 4. MIGRATIONS + SCHEMA PARITY

### 4.1. PG migration `AddPriorityOptInFlags`

Chỉ các operations sau trên `Customers` + `ShopFeatureSettings`:

```csharp
migrationBuilder.AddColumn<bool?>(
    name: "PriorityEnabled", table: "Customers", type: "boolean", nullable: true);
migrationBuilder.AddColumn<bool?>(
    name: "PriorityMode", table: "Customers", type: "boolean", nullable: true);
migrationBuilder.AddColumn<bool?>(
    name: "MinorRestricted", table: "Customers", type: "boolean", nullable: true);
migrationBuilder.AddColumn<bool?>(
    name: "Priority_Enabled", table: "ShopFeatureSettings", type: "boolean", nullable: true);
```

Không `AlterColumn`, không `DropColumn`, không `RenameColumn`, không update data.

### 4.2. SQLite migration tương ứng

Cùng 4 cột với type SQLite phù hợp (`INTEGER` do EF generate). Bắt buộc vì `Customer` + `ShopFeatureSettings` là shared schema giữa PG/SQLite. `SharedSchemaParityTests` phải nhìn thấy mapping giống nhau.

### 4.3. PG-only consent purpose seed migration

`SeedPriorityConsentPurposes` insert 9 rows vào `ConsentPurposes` do PR1A tạo. Stable IDs:
`00000000-0000-0000-0000-00000000c101` … `c109` theo enum order 1–9.

Seed matrix:

| Purpose | Version | Required | Sensitive | TitleVi baseline |
|---|---:|---:|---:|---|
| IdentityProcessing | 1 | true | false | Xử lý danh tính để vận hành Priority |
| Presence | 1 | true | true | Ghi nhận hiện diện/check-in tại cửa hàng |
| ProfileSharing | 1 | true | false | Chia sẻ hồ sơ cơ bản với cửa hàng được cho phép |
| PreferenceSharing | 1 | false | true | Chia sẻ sở thích/ghi chú cá nhân để phục vụ tốt hơn |
| CredentialSharing | 1 | false | true | Chia sẻ chứng nhận/hồ sơ năng lực khi bạn cho phép |
| Personalization | 1 | false | false | Cá nhân hóa trải nghiệm Priority |
| ProactiveCommunications | 1 | false | false | Chủ động liên hệ khi có yêu cầu/ưu đãi phù hợp |
| Marketing | 1 | false | false | Nhận nội dung marketing/ưu đãi |
| Recording | 1 | false | true | Ghi âm/ghi hình trong một số tương tác dịch vụ |

- `EffectiveFrom = 2026-12-15T00:00:00Z`, `EffectiveTo=null`, `IsActive=true`.
- `DescriptionVi/LegalBasis` là baseline triển khai; legal có thể thay bằng version 2 sau. Không để string rỗng.
- Migration Down có thể delete đúng 9 IDs này nếu chưa có ledger data, nhưng rollback production vẫn theo §13 (không auto).
- Không seed SQLite vì `ConsentPurpose` PG-only.

---

## 5. FEATURE SETTINGS SERVICE + SYNC WIRING

### 5.1. Files cần sửa
1. `3_CoreHub/Infrastructure/Entities/ShopFeatureSettingsEntity.cs`
2. `1_Shared/Services/IShopFeatureSettingsService.cs` — `ShopFeatureSettingsDto.Priority_Enabled bool`
3. `3_CoreHub/Services/ShopFeatureSettingsService.cs`:
   - pass optional param ở `UpsertCoreAsync`;
   - switch `IsEnabledAsync`;
   - `ToDto`.
4. `5_WebApps/ShopERP/Components/Pages/Settings/ShopFeatures.razor` — toggle + copy + change label dictionary.
5. Tests sync hiện có: `6_Tests/VanAn.Core.Tests/Services/TenantSyncSubscriberFeatureSettingsTests.cs` và/hoặc file mới.

### 5.2. Sync behavior bắt buộc

- Up-sync ShopERP→PG qua `vanan.shoperp.shop.feature.settings.changed`: payload deserialize/serialize không mất `Priority_Enabled`.
- Down-sync PG→SQLite qua `vanan.cloud.shop.feature.settings.changed`: `UpsertSyncedSettingsAsync` apply đúng.
- Older app version nhận payload có property mới phải ignore unknown JSON như hiện trạng serializer; newer app nhận payload thiếu property coalesce false. Test compatibility cả hai chiều nếu harness cho phép.
- Không đổi subject, routing key, EventTypes hay processed-event semantics.

---

## 6. PRIORITY ONBOARDING SERVICE

### 6.1. Interface

```csharp
public interface IPriorityOnboardingService
{
    Task<PriorityStatusDto> GetStatusAsync(Guid customerId, Guid tenantId, CancellationToken ct);
    Task<PriorityStatusDto> OptInAsync(PriorityOptInCommand command, CancellationToken ct);
    Task<PriorityStatusDto> OptOutAsync(PriorityOptOutCommand command, CancellationToken ct);
    Task<PriorityStatusDto> SetModeAsync(Guid customerId, bool enabled, string? idempotencyKey, CancellationToken ct);
}
```

`PriorityStatusDto` tối thiểu:
- `customerId`, `tenantId`
- `featureEnabled`
- `priorityEnabled`, `priorityMode`, `minorRestricted`
- `requiredPurposes` với `{purpose, version, required, sensitive, granted, titleVi, descriptionVi}`
- `missingRequiredPurposes`
- `updatedAtUtc`

### 6.2. Feature flag validation

- `tenantId` required cho opt-in/status vì flag per-tenant.
- Load `IShopFeatureSettingsService.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled))`.
- Nếu false:
  - `GET status` trả `featureEnabled=false`, không throw.
  - `POST opt-in` trả 403/409 `priority_feature_disabled`, không ghi consent/flags.
  - `POST mode ON` reject khi feature tenant off.
  - `POST opt-out` vẫn cho phép để user thoát khỏi Priority ngay cả khi tenant tắt pilot.

### 6.3. Required purposes

Baseline required:
- `IdentityProcessing`
- `Presence`
- `ProfileSharing`

Optional trong UI:
- `PreferenceSharing`
- `CredentialSharing` (có thể disabled “sắp ra mắt” nếu phase 5 chưa có data)
- `Personalization`
- `ProactiveCommunications`
- `Marketing`
- `Recording` (không bật mặc định, phải explicit)

Opt-in request:
```json
{
  "tenantId": "guid",
  "grants": [
    {"purpose":"IdentityProcessing","accepted":true},
    {"purpose":"Presence","accepted":true},
    {"purpose":"ProfileSharing","accepted":true},
    {"purpose":"Personalization","accepted":false}
  ],
  "idempotencyKey":"client-generated"
}
```

Rules:
- Server không trust “accepted” cho version cũ; luôn dùng active version từ catalog như PR1A.
- Nếu purpose required thiếu/accepted=false và chưa có consent active sẵn → `422 missing_required_consents`, không bật flags.
- Optional accepted=true được grant scope global (`ScopeTenantId=null`). Tenant-specific sharing vẫn do dashboard/grants riêng.
- Không implicit grant Marketing/Recording.
- `EvidenceReference` tối thiểu `"priority-optin-ui:v1"` hoặc correlation id; không bắt buộc IP/device nếu chưa có consent capture design.

### 6.4. Opt-in convergence/idempotency

Consent writes và customer flag update có thể không cùng transaction vì orchestrate qua PR1A services. Chốt convergence thay vì distributed transaction:
1. Validate feature/minor/required input.
2. Grant từng consent accepted/missing bằng idempotency key dẫn xuất `{idempotencyKey}:{purpose}`.
3. Sau khi tất cả grant thành công và required check pass, load/update Customer flags.
4. Nếu crash giữa chừng: retry cùng idempotency key không duplicate consent và hoàn tất flags.
5. Không rollback consent đã grant nếu bước flag fail — user đã explicit accept; retry hoàn tất opt-in.

### 6.5. Opt-out semantics

`POST /opt-out`:
1. Load customer; nếu chưa enabled thì vẫn idempotent trả current status.
2. `DisablePriority()` ngay và save.
3. Revoke priority-purpose consents đang active:
   - revoke global rows cho `Presence`, `ProfileSharing`, `PreferenceSharing`, `CredentialSharing`, `Personalization`, `ProactiveCommunications`, `Marketing`, `Recording`.
   - chỉ append revoke cho purpose/scope đang có grant effective; không tạo ledger noise cho purpose chưa từng grant (theo semantics PR1A).
   - KHÔNG revoke `IdentityProcessing` vì có thể là legal basis vận hành tài khoản; UI copy phải nói rõ.
4. Revoke tất cả active sharing grants của customer qua PR1A service.
5. Idempotency keys dẫn xuất từ request key; retry an toàn.
6. Response `priorityEnabled=false, priorityMode=false` + trạng thái revocation hoàn tất/pending nếu partial failure.

**Lưu ý bắt buộc cho future enforcement:** mọi Priority behavior còn phải check `PriorityMode == true` ngoài consent, nên flags OFF lập tức ngừng trải nghiệm Priority ngay cả khi revocation retry chưa xong.

### 6.6. Mode semantics

`POST /mode {enabled}`:
- `enabled=true` chỉ khi feature tenant ON, `PriorityEnabled=true`, không minor, required consents còn hiệu lực.
- `enabled=false` luôn cho phép và idempotent.
- Không revoke consent khi tắt mode.
- Copy UI phải phân biệt “Tạm tắt Priority Mode” và “Rút khỏi Priority”.

---

## 7. GATEWAY API CONTRACT

Controller `PriorityOnboardingController`:
`[ApiController] [Route("api/v1/priority")]`, customer token auth như PR1A.

| Method/path | Request | Response/error |
|---|---|---|
| `GET /me?tenantId={guid}` | token | 200 `PriorityStatusDto`; tenantId missing/empty → 400 |
| `POST /opt-in` | body như §6.3 | 200 status; feature off → 403/409; minor → 409; missing required → 422; invalid token → 401 |
| `POST /opt-out` | `{tenantId?, reason?, idempotencyKey?}` | 200 status; không revoke identity processing |
| `POST /mode` | `{tenantId, enabled, idempotencyKey?}` | 200 status; invalid state → 409 |

Notes:
- `tenantId` required cho opt-in/mode vì feature flag per tenant. Opt-out optional tenant vì luôn được phép thoát.
- Controller không business logic; service CoreHub xử lý.
- Response không chứa PII mới ngoài flags/consent metadata.
- API endpoints là additive so với SRS §5.1 vì SRS không định nghĩa endpoint flags; cần sync SRS nếu owner yêu cầu strict contract.

---

## 8. SHOPERP SETTINGS UI

File: `5_WebApps/ShopERP/Components/Pages/Settings/ShopFeatures.razor`

Thêm feature-row trong card “Tính năng nghiệp vụ”, gần AIChat hoặc nhóm pilot:

```razor
<div class="feature-row" data-testid="toggle-priority">
    <div class="feature-info">
        <strong>Priority Network (pilot)</strong>
        <p class="text-muted small">
            Cho phép khách opt-in Priority tại cửa hàng này: hiện diện, chia sẻ hồ sơ theo consent,
            và trải nghiệm ưu tiên ở các phase tiếp theo. Khách vẫn dùng dịch vụ thường nếu không tham gia.
        </p>
    </div>
    <div class="form-check form-switch">
        <input class="form-check-input" type="checkbox" role="switch"
               id="priority-enabled" @bind="settings.Priority_Enabled" />
    </div>
</div>
```

- Thêm label `"Priority Network"` trong dictionary DescribeChanges.
- Không disable theo SystemAdmin; owner tenant được bật cho pilot. Nếu owner muốn platform-controlled rollout sau, thêm separate ops gate ở task khác — không scope PR1D.
- Khi save, service hiện có up-sync. Không viết logic riêng trong page.

---

## 9. KHACHLINK INTRO/OPT-IN UI

### 9.1. Component/files

1. `5_WebApps/KhachLink/Components/PriorityOptInSection.razor` hoặc `5_WebApps/KhachLink/Shared/PriorityOptInSection.razor` theo convention component hiện có — chọn đúng folder của `MyConversationsSection` khi implement.
2. Mount trong `Pages/Profile.razor` theo ordering chốt chung với PR1C: `loyalty-hero` → **`PriorityOptInSection`** → `PriorityPrivacySection` (PR1C, nếu đã merge) → Zone 2 contextual cards → các section hiện có. Nếu PR1C chưa merge, vẫn giữ nguyên anchor ngay sau loyalty hero để tránh reorder khi merge.
3. `5_WebApps/KhachLink/Services/Http/PriorityOnboardingHttpService.cs` + registration scoped trong `Program.cs`.
4. DTO client trong `5_WebApps/KhachLink/Models` hoặc cùng file service theo pattern nhỏ hiện có.

### 9.2. Tenant resolution

- Inject/use `KhachLinkInstanceHttpService.GetByCurrentDomainAsync()`.
- Nếu config null hoặc `OwnerTenantId` null/empty → hide intro (fail-open theo pattern optional section) vì không xác định tenant feature flag.
- Không tự parse hostname trong component; reuse service.

### 9.3. UI states

1. **Loading:** skeleton nhỏ hoặc không render để tránh layout jump.
2. **Feature OFF:** không render gì; mass-market Profile y hệt hiện tại.
3. **Not logged in:** không render gì.
4. **Minor restricted:** card nhẹ “Priority chưa khả dụng cho tài khoản cần giám hộ” + link privacy; không cho mở opt-in toggles.
5. **Not opted-in:** intro card:
   - title “Trải nghiệm ưu tiên, quyền riêng tư của bạn”
   - 3 bullet value: được nhận diện đúng, ưu tiên phục vụ, kiểm soát dữ liệu từng mục đích
   - CTA `Tìm hiểu & chọn quyền`
6. **Opt-in expanded/modal:** danh sách purpose toggles:
   - required group: IdentityProcessing/Presence/ProfileSharing với badge “Cần để dùng Priority”
   - optional group: Preference/Personalization/Proactive/Marketing/Recording/Credential
   - mỗi toggle có title + 1 câu mô tả + version; không checkbox tổng; required default false cho user mới
   - CTA `Bật Priority` disabled đến khi required toggles true hoặc đã granted sẵn
   - link “Xem/chỉnh chi tiết trong Quyền riêng tư”
7. **Opted-in + Mode ON:** status card compact:
   - badge “Priority Mode đang bật”
   - nút `Tạm tắt`
   - link privacy dashboard
   - danger/quiet link `Rút khỏi Priority`
8. **Opted-in + Mode OFF:** card với CTA `Bật lại Priority Mode`.
9. **Opt-out confirm modal:** copy rõ:
   - tắt Priority ngay;
   - thu hồi chia sẻ/marketing/personalization;
   - không xóa lịch sử giao dịch/kế toán;
   - identity processing cần thiết có thể được giữ theo pháp luật.

### 9.4. UI Platform + regression rules

- Dùng `VanAnCard`, `VanAnButton`, `VanAnModal` hoặc đúng UI Platform components hiện có trong KhachLink.
- Không custom CSS rời. Nếu cần spacing, dùng utility classes/tokens hiện có.
- Không làm thay đổi layout Profile khi feature OFF hoặc chưa login. Regression test phải compare DOM/visibility nhạy cảm tối thiểu (không snapshot brittle toàn trang).
- Sau opt-in thành công, component tự refresh status; không cần reload full page.
- Nếu API fail, hiển thị error inline trong card và giữ nguyên toggle state trước đó; không crash Profile.

---

## 10. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects:
- Domain/service: `6_Tests/VanAn.Core.Tests/Priority/PriorityOnboardingServiceTests.cs`, `CustomerPriorityFlagTests.cs`.
- Schema/sync: `VanAn.Core.Tests` + `VanAn.Integration.Tests/SharedSchemaParityTests.cs`.
- API: `6_Tests/VanAn.Integration.Tests/PriorityOnboardingEndpointTests.cs`.
- ShopERP UI bUnit: `6_Tests/VanAn.ShopERP.Tests/Components/ShopFeaturesPriorityToggleTests.cs`.
- KhachLink bUnit: `6_Tests/VanAn.Core.Tests/KhachLink/PriorityOptInSectionTests.cs`.
- E2E: `6_Testing/e2e-tests/priority-optin.spec.ts`.

### 10.1. Domain/migration/schema tests

| # | Test |
|---|---|
| T1 | Customer mới default `PriorityEnabled/PriorityMode/MinorRestricted` null hoặc false-equivalent |
| T2 | `EnablePriority` sets enabled true + mode true và UpdateAudit |
| T3 | `EnablePriority` khi MinorRestricted=true throw và không đổi flags |
| T4 | `SetPriorityMode(true)` khi chưa PriorityEnabled throw |
| T5 | `SetPriorityMode(false)` idempotent kể cả chưa enable |
| T6 | `DisablePriority` sets cả hai false |
| T7 | Birthday <16 ⇒ `ApplyMinorRestriction`, force flags false |
| T8 | Birthday ≥16 không tự clear MinorRestricted đang true |
| T9 | EF migration PG/SQLite model có 3 Customer columns nullable + `Priority_Enabled` nullable |
| T10 | `SharedSchemaParityTests` pass: column names/types/nullability tương đương trong cả hai contexts |
| T11 | Migration file scan: chỉ AddColumn/InsertData additive; không Alter/Drop/Rename trên bảng cũ |
| T12 | Seed migration có đúng 9 purpose, stable IDs c101-c109, version 1, active/effective |

### 10.2. Feature settings service/sync tests

| # | Test |
|---|---|
| T13 | `ShopFeatureSettingsDto` default `Priority_Enabled=false` khi entity null/legacy |
| T14 | `UpdateToggles`/upsert persist `Priority_Enabled=true` |
| T15 | `ToDto` coalesce null entity flag thành false |
| T16 | `IsEnabledAsync(...Priority_Enabled)` trả đúng true/false |
| T17 | Down-sync `vanan.cloud.shop.feature.settings.changed` với DTO Priority=true apply vào SQLite |
| T18 | Up-sync payload từ ShopERP không mất Priority=true khi Gateway upsert PG |
| T19 | Payload cũ thiếu property vẫn deserialize/upsert không lỗi và flag=false |
| T20 | Save settings các toggle khác không reset Priority_Enabled (round-trip preservation giống livestream pattern) |

### 10.3. Onboarding service tests

| # | Test |
|---|---|
| T21 | Feature OFF opt-in → reject, không row consent mới, flags vẫn false/null |
| T22 | Feature ON + đủ required toggles → opt-in success, consent rows grant đúng purposes, flags true |
| T23 | Required consent đã tồn tại trước → không duplicate row khi opt-in |
| T24 | Thiếu một required toggle ⇒ 422 trước khi ghi; không consent row mới, không flags, không outbox event |
| T25 | Marketing/Recording không được grant nếu request không include accepted=true |
| T26 | MinorRestricted=true opt-in/mode ON reject |
| T27 | Birthday <16 được evaluate lúc opt-in ngay cả legacy row chưa backfill flag |
| T28 | Retry opt-in sau simulated partial failure cùng idempotency key → converge success, không duplicate consent |
| T29 | Mode OFF → ON requires PriorityEnabled + required consents còn active |
| T30 | Mode ON sau khi revoke required consent → reject |
| T31 | Opt-out disable flags ngay, revoke sharing grants active, append revoke cho non-identity priority purposes |
| T32 | Opt-out không revoke `IdentityProcessing` |
| T33 | Opt-out idempotent khi gọi 2 lần cùng key |
| T34 | Feature tenant OFF vẫn cho phép opt-out/mode OFF |

### 10.4. API/security tests

| # | Test |
|---|---|
| T35 | Thiếu/sai `X-Customer-Token` trên 4 endpoints ⇒ 401 |
| T36 | Customer A không thể thao tác customer B qua body/path; customerId chỉ từ token |
| T37 | tenantId missing/malformed opt-in/status/mode ⇒ 400 |
| T38 | Response `GET /me` có featureEnabled + missingRequiredPurposes positive data, không PII thừa |

### 10.5. UI tests

| # | Test |
|---|---|
| T39 | ShopERP settings render toggle `toggle-priority`, bind save đúng DTO, label changes có Priority Network |
| T40 | KhachLink feature OFF → `PriorityOptInSection` không render; Profile baseline vẫn render |
| T41 | Not logged in → section không render/không gọi API |
| T42 | Not opted-in → intro visible; required toggles riêng, không checkbox tổng; CTA disabled cho tới khi đủ required |
| T43 | Opt-in success → status card “đang bật”, API gọi đúng payload/idempotency |
| T44 | Mode toggle OFF/ON gọi đúng endpoint và refresh state |
| T45 | Opt-out mở confirm modal copy legal-retention rõ; confirm gọi endpoint và status OFF |
| T46 | API failure inline error, không crash Profile/hang loading |

### 10.6. E2E bắt buộc theo Gate 4

`6_Testing/e2e-tests/priority-optin.spec.ts` tối thiểu:
1. Tenant feature OFF → `/profile` không có Priority intro; baseline profile interactions vẫn pass.
2. Bật tenant feature ON qua settings/API seed → intro xuất hiện.
3. Customer login test mở intro, bật từng required toggle, optional marketing để OFF → opt-in thành công.
4. API/DB positive assert: `PriorityEnabled=true`, `PriorityMode=true`, consent có 3 required nhưng không marketing.
5. Tạm tắt mode → reload persist OFF.
6. Opt-out → flags false + sharing/consent priority revoked.
7. Minor-restricted seeded customer không thấy CTA opt-in hoặc thấy blocked state.

**TDD order:** T1–T12 trước Domain/migration/seed; T13–T20 trước feature settings sync; T21–T34 trước onboarding service; T35–T38 trước controller; T39–T46 trước UI. E2E viết cùng commit UI, chạy sau deploy/RV.

---

## 11. SECURITY / MULTI-TENANCY / ANTI-REGRESSION

- CustomerId luôn lấy từ `X-Customer-Token`; không trust body.
- Feature flag là tenant-scoped; không cho một tenant bật flag của tenant khác. ShopERP settings service hiện có phải dùng tenant hiện tại/impersonation authorization đúng pattern.
- Priority intro không được xuất hiện trên tenant chưa bật.
- Mass-market regression: no new API calls blocking critical Profile render; component load async fail-open.
- Không log consent evidence/token/full customer PII.
- Null-as-false phải consistent khắp backend/UI; không có nơi interpret null=true.

---

## 12. DEPLOYMENT NOTES

1. Deploy order an toàn:
   - migration PG+SQLite additive trước/cùng app;
   - backend API/service;
   - KhachLink/ShopERP UI.
2. App cũ ignore JSON property mới; cột nullable không ảnh hưởng reads/writes cũ.
3. Feature default OFF: deploy code production không thay đổi behavior.
4. Pilot rollout: bật `Priority_Enabled` cho đúng 1 test tenant tại `/settings/shop-features`, sau đó RV 5 layers.
5. Nếu SQLite tenants chưa nhận migration trước khi app mới chạy, startup migration hiện có phải apply; không manual patch từng cell ngoài quy trình hiện có.

---

## 13. RUNTIME VERIFICATION (RV) — 5 LAYERS, POSITIVE-DATA ASSERT

**Điều kiện:** PR1A deployed + migration/seed applied; có test tenant và test customer thật. Không dùng empty response làm PASS.

### Layer 1 — schema/API
- PG `Customers` có 3 nullable columns; `ShopFeatureSettings` có `Priority_Enabled`.
- SQLite test tenant có cùng columns; parity positive query được.
- `ConsentPurposes` có đúng 9 rows active, không chỉ table exists.

### Layer 2 — feature flag regression
- Với tenant flag OFF: `GET /api/v1/priority/me` trả `featureEnabled=false`; opt-in reject; `/profile` không có intro.
- Positive regression: Profile vẫn hiển thị loyalty/orders hiện có như trước.

### Layer 3 — opt-in positive flow
- Bật `Priority_Enabled` cho test tenant trong ShopERP UI; reload thấy toggle persist.
- KhachLink intro xuất hiện; opt-in qua UI thật.
- API `GET /me` trả `priorityEnabled=true`, `priorityMode=true`, required purposes granted.
- PG ledger có consent rows positive; không có Marketing nếu user không bật.

### Layer 4 — mode/opt-out + sync
- Down-sync feature settings: sau khi toggle PG/off-on, SQLite row có Priority_Enabled đúng trong thời gian sync SLA hiện có.
- Tạm tắt mode trong UI → API/DB mode false; bật lại pass.
- Opt-out → flags false; sharing grants active trước đó chuyển revoked; IdentityProcessing vẫn không bị revoke nếu có.

### Layer 5 — minor + manual browser
- Seed customer có birthday <16 hoặc MinorRestricted true: không opt-in được, UI blocked.
- Không lỗi console blocking; layout non-priority không thay đổi.
- Không echo token/secret vào RV report.

---

## 14. ROLLBACK PLAN

### App rollback
1. Revert KhachLink/Gateway/CoreHub/ShopERP deploy về version trước.
2. Cột nullable mới không ảnh hưởng app cũ.
3. Nếu UI intro gây lỗi nhưng backend ổn: rollback KhachLink hoặc tắt `Priority_Enabled` tenant — không cần rollback DB.

### Operational rollback
- Tắt `Priority_Enabled` cho tenant trong `/settings/shop-features` hoặc trực tiếp PG nếu UI không khả dụng.
- Flag OFF chặn opt-in mới và hide intro; customers đã opt-in vẫn giữ flags nhưng future priority behavior phải gate feature OFF.
- Nếu cần thu hồi toàn bộ opt-in pilot: không mass-update trong migration; chạy operational script/flow có audit sau owner approval.

### DB rollback
- Không auto rollback migration trong pipeline.
- Nếu chưa có production data và owner yêu cầu, Down migration có thể drop đúng các cột mới/seed rows. Nếu đã có consent/flags production, giữ evidence và chỉ rollback app/flags.

---

## 15. ACCEPTANCE CRITERIA / DEPENDENCIES / OPEN QUESTIONS

### Acceptance
- T1–T46 green, build các project bị đụng pass.
- Additive migration PG+SQLite + parity guard pass.
- `Priority_Enabled` sync up/down không mất property.
- Opt-in granular per-purpose, không single checkbox; required consent enforced server-side.
- Flag OFF behavior regression pass ở API + UI.
- Minor restricted cannot opt-in/mode ON.
- E2E `priority-optin.spec.ts` tồn tại theo Gate 4.

### Dependencies
- **PR1A bắt buộc:** consent entities/services/outbox events + sharing grant service.
- PR1C không bắt buộc để implement PR1D, nhưng privacy dashboard link có thể render fallback/hidden nếu PR1C chưa merge. Gate P1 cần cả hai.
- PR1B không bắt buộc trong card này; enforcement phase sau phải check `PriorityMode` + feature flag ngoài consent.

### Open questions cần owner xác nhận
1. SRS không định nghĩa `/priority/me`, `/opt-in`, `/opt-out`, `/mode`; card thêm như additive API contract. Cần owner/legal confirm và cập nhật SRS v2.1.
2. Nullable bool null-as-false được chọn để tuân thủ “ADD COLUMN nullable”. Nếu owner chấp nhận non-null default false, có thể simplify model nhưng phải update migration review rule.
3. Backfill `MinorRestricted` cho customers hiện có theo birthday chưa thuộc scope vì có thể thay đổi trạng thái retroactive; cần legal/product quyết định.
4. Required purposes baseline là IdentityProcessing + Presence + ProfileSharing. Nếu legal xác định IdentityProcessing là contract necessity không cần consent, UI/copy và required logic phải đổi trước production pilot.
5. Q1 replication: priority flags hiện không có full down-sync PG→SQLite. Card chốt PG là source của truth; nếu PR2 cần đọc local SQLite real-time, phải thiết kế sync event/endpoint riêng trước khi implement.
6. SRS không liệt kê `PriorityModeChanged` event. PR1D không thêm; nếu PR2A cần đóng session realtime khi tắt mode, phải bổ sung event contract lúc đó.
7. Customer token portability multi-VPS chưa được chứng minh: token hiện mint/validate bằng ShopERP DataProtection key cục bộ qua `/api/customer-identity/me`. Priority flags canonical PG có thể đọc đúng sau khi có `customerId`, nhưng bước validate token vẫn có thể sai/ không portable khi tenant nằm trên ShopERP instance khác. Cần owner/architect chốt centralized validation/shared keyring hoặc giới hạn pilot same-instance trước multi-VPS pilot; xem PR2A OQ-5.
