# TASK CARD PV2 — MA TRẬN PER-TENANT + MENU LINK "QUYỀN RIÊNG TƯ"

> Status: ✅ DONE 2027-01-01 · `GET /api/v1/priority/privacy/tenants` matrix + per-category toggles + NavMenu link (`/privacy`, nav-privacy). E2E spec: `6_Testing/e2e-tests/priority-privacy-tenant-matrix.spec.ts`.
> Master plan: `docs/AI/plans/customer-privacy-visibility-master-plan.md` (D4–D9)
> Mục tiêu: khách mở NavMenu → "Quyền riêng tư" → thấy từng shop (tên thật) kèm toggle
> từng nhóm dữ liệu; bật/tắt có hiệu lực thật trong enforcement chain.
> **Gate 5: KHÔNG** — không entity/migration mới; orchestrate consent+grant endpoints sẵn có.

## 0. QUYẾT ĐỊNH ĐÃ CHỐT (plan — không tranh luận lại)

- **Toggle OFF** → chỉ `DELETE /sharing/grants/{grantId}` (D4). KHÔNG revoke consent —
  1 purpose phủ nhiều category (A15); revoke consent = over-deny.
- **Toggle ON** → `POST /consents` (purpose map theo A15, scopeTenantId=tenant) →
  `POST /sharing/grants` (category, tenantId). Consent trước grant sau; lỗi → inline
  error + reload state từ server.
- **Hidden-global**: category bị global hide-flag → toggle disabled + note
  "Đang ẩn với mọi cửa hàng — chỉnh trong Cài đặt chung" (D7).
- **Credential*** (Identity/Business/Membership) group về "Định danh/Chứng nhận" trên UI;
  toggle bật grant `Credentials` (purpose CredentialSharing) (D9).
- **Tenant discovery** = union ScopeTenantId(consents) ∪ GrantTenantId(grants) ∪
  AccessorTenantId(audits) của customer (D5). Unknown tenant → "Cửa hàng không xác định",
  vẫn cho revoke.
- **NavMenu link hiện với MỌI user đăng nhập** — không gate `_priorityEligible` (D8/§0.1).
- Controller thin; logic matrix trong CoreHub service (D8).

## 1. SCOPE

### Trong scope

**A. Service + endpoint**
1. `IPrivacyRightsService` + `GetTenantPrivacyMatrixAsync(customerId, ct)` →
   `IReadOnlyList<TenantPrivacyMatrixItem>`:
   - 3 query tối đa (consents, grants, audits) → distinct tenantIds → 1 query `Tenants`.
   - Per tenant × 6 category (D9): `granted` (grant Active+hợp lệ) / `no_grant` /
     `hidden_global` (theo `CustomerPrivacySetting.IsHiddenForCategory`).
   - `lastAccessAtUtc` = max audit AccessedAt của tenant đó (nếu có).
2. `PriorityPrivacyController`: `GET /api/v1/priority/privacy/tenants` — X-Customer-Token,
   no-store. Controller chỉ map; policy trong service.

**B. KhachLink client**
3. `PriorityPrivacyHttpService` + methods:
   - `GetTenantMatrixAsync(token)` → `List<PrivacyTenantMatrixItemModel>`
   - `GrantConsentAsync(purpose, tenantScopeId, token)` → POST /consents
   - `CreateSharingGrantAsync(tenantId, category, token)` → POST /sharing/grants (201→dto)
   - `RevokeSharingGrantAsync(grantId, token)` → DELETE /sharing/grants/{id} (204)
4. `PriorityPrivacyModels`: `PrivacyTenantMatrixItemModel`, `PrivacyCategoryStateModel`
   (category, state, grantId?).

**C. UI `PriorityPrivacySection.razor` (full mode)**
5. Card "Chia sẻ theo từng cửa hàng" — per tenant: **tên shop** + lần truy cập cuối +
   6 toggle category (vi labels D9). Toggle → orchestrate B.3 → reload.
   Disabled khi `_settings.MinorRestricted` hoặc category `hidden_global`.
6. Toggle đang `_busy` → disable toàn card tenant đó; lỗi → `_inlineError` + revert.
7. Grants card cũ: thay GUID bằng TenantName (PV1 đã làm DTO — card này chỉ render nếu
   PV1 chưa render; nếu PV1 render rồi thì bỏ item này).
8. Compact teaser `/profile`: câu summary đổi thành "Đang chia sẻ với {n} cửa hàng:
   {tên shop đầu}..." — optional, chỉ khi dễ.

**D. NavMenu**
9. `NavMenu.razor`: NavLink `/privacy` label "Quyền riêng tư" icon `bi-shield-lock` —
   trong nhóm tài khoản/cá nhân, condition = user đăng nhập (theo flag hiện có của nhóm
   chứa `/profile` — verify PV0 V11; KHÔNG dùng `_priorityEligible`).

### Ngoài scope
- Per-tenant hide override entity (L3 full — hiện grant revoke đã đủ nghĩa "chặn shop này
  xem mục này"); grant expires UI; consumer cho `PriorityProfileViewed`.

## 2. FILES DỰ KIẾN

| Layer | File | Thay đổi |
|---|---|---|
| Service | `3_CoreHub/Services/Privacy/IPrivacyRightsService.cs` | +method +2 DTO records |
| Service | `3_CoreHub/Services/Privacy/PrivacyRightsService.cs` | matrix builder |
| Gateway | `2_Gateway/Controllers/PriorityPrivacyController.cs` | +GET tenants |
| KhachLink | `Services/Http/PriorityPrivacyHttpService.cs` | +4 methods |
| KhachLink | `Models/PriorityPrivacyModels.cs` | +2 models |
| KhachLink | `Components/PriorityPrivacySection.razor` | matrix card + toggles |
| KhachLink | `Components/Layout/NavMenu.razor` | +NavLink |
| Tests | `6_Tests/**` | theo §3 |

## 3. TESTS (TDD — viết trước, xem fail)

| # | Test | Assert |
|---|---|---|
| T1 | Matrix: tenant có grant Active category X → state "granted" + grantId | — |
| T2 | Tenant chỉ có consent/audit, không grant → "no_grant" | — |
| T3 | Global hide ON → category "hidden_global" dù có grant | — |
| T4 | TenantId không còn trong Tenants → tenantName null, vẫn có row | — |
| T5 | Matrix discovery union đủ 3 nguồn (grant-only, consent-only, audit-only tenant) | — |
| T6 | Endpoint GET tenants: no token → 401; customer A không thấy tenant của B | — |
| T7 | ON flow: POST consents + POST grants đúng purpose map (A15) + order | mock http calls |
| T8 | OFF flow: chỉ DELETE grant, KHÔNG gọi consents/revoke | mock http calls |
| T9 | bUnit: matrix card render tên shop + 6 toggles; hidden_global disabled | — |
| T10 | bUnit: NavMenu có link `/privacy` khi logged in (và không cần priorityEligible) | — |
| T11 | Integration: toggle OFF → `BuildSharedProfileAsync` deny category đó cho tenant đó (round-trip enforcement) | — |

## 4. DEFINITION OF DONE (= "100%" theo plan §0)

- [ ] NavMenu hiện "Quyền riêng tư" cho user đăng nhập thường → click vào `/privacy`.
- [ ] `/privacy` full mode: card per shop = tên thật + toggle per category; ON/OFF persist
      sau reload (state từ server, không optimistic-keep).
- [ ] Toggle OFF → shared-profile cho tenant đó trả redacted/not_shared category đó
      (T11 + RV L3).
- [ ] T1–T11 xanh; `guard-check.ps1` + build 0 error.
- [ ] E2E spec `6_Testing/e2e-tests/privacy-tenant-matrix.spec.ts` (Gate 4 — UI layout):
      nav link visible, matrix render, toggle off→on flow.
- [ ] UI Platform components only (VanAnCard/VanAnButton/switch pattern hiện có).

## 5. RV (sau deploy — 5-layer protocol)

1. L1/L2: `GET /api/v1/priority/privacy/tenants` với token thật → items có tenantName
   (positive-data assert, T4 rule — `200 []` không tính PASS).
2. L3 Playwright: nav link → matrix render tên shop; toggle OFF một category.
3. L4 flow: staff ShopERP mở mini-profile → category đó redacted; history khách có dòng Denied mới.
4. Toggle ON lại → consents+grants 201 → staff xem được trở lại; history có dòng Allowed.
