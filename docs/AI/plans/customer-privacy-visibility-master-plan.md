# MASTER PLAN — CUSTOMER PRIVACY VISIBILITY & PER-TENANT CONTROL (PV)

> Ngày tạo: 2027-01-01 · Mode: ANALYZE → IMPLEMENT (newfeaturebuild.md)
> Phạm vi: KhachLink `/privacy` — khách hàng thấy **tenant nào xem được gì**, điều khiển
> per-tenant × per-category, và lịch sử truy cập có **ai — shop nào — xem gì — khi nào**.
> Task cards: `docs/AI/tasks/customer_privacy/task_pv0..pv2_*.md`

---

## 0. ĐỊNH NGHĨA "HOÀN THÀNH 100%" (chốt theo yêu cầu user)

User bình thường (không phải dev/owner) mở app:

1. **Menu có link "Quyền riêng tư"** trong NavMenu — mọi user đăng nhập thấy, không gate
   theo `_priorityEligible` (quyền riêng tư là quyền phổ quát, không phải đặc quyền Priority).
2. Trang `/privacy` hiển thị **tên shop thật** (không còn GUID cắt ngắn).
3. **Ma trận per-tenant:** mỗi shop một card, mỗi data category một toggle; bật/tắt có
   hiệu lực thật trong enforcement chain (consent + grant), persist sau reload.
4. **Lịch sử truy cập** mỗi dòng đọc được: `Ai (Bạn / Chủ shop / Nhân viên / Hệ thống) —
   Tên shop — xem [nhóm dữ liệu tiếng Việt] — giờ ngày — Được phép/Đã chặn/Một phần`.
5. Toggle OFF → shop đó thực sự bị deny ở `shared-profile` ngay lần gọi kế tiếp
   (verify bằng test integration + RV).
6. Tests xanh + guard-check pass + build 0 error. E2E spec theo Gate 4 (UI layout change).

---

## 1. CODE AUDIT — VERIFIED FACTS (đã audit 2027-01-01, Gate 1)

| # | Fact | Evidence |
|---|---|---|
| A1 | `DataAccessAudits.ActorUserId` column **đã tồn tại** trong PG — KHÔNG cần migration | `20261215165549_AddPriorityPrivacyRights.Designer.cs`; entity field `DataAccessAudit.cs:20` |
| A2 | `ActorUserId` **chưa bao giờ được ghi** — audit shared-profile hardcode `ActorType.Staff`, không truyền actor | `PriorityConsentEnforcementService.cs:170-181` |
| A3 | Internal endpoint `/api/internal/priority/shared-profile` chỉ `[InternalApiKey]` — không nhận ai đang xem | `PrioritySharedProfileController.cs:28-35` |
| A4 | `staffUserId` **đã có sẵn** tại call site ShopERP — chỉ cần forward | `PriorityMiniProfileService.BuildAsync(tenantId, sessionId, staffUserId, ct)` signature |
| A5 | `PriorityProfileViewed` outbox event (có staffUserId) được emit nhưng **không có consumer** — dead event | `PriorityMiniProfileService.cs:172-186`; `DataSyncSubscriber.cs` không có case |
| A6 | `UserTenants` DbSet (PG) map UserId+TenantId→Role string ("Owner"/"Staff"/...) | `IVanAnDbContext.cs:57`; `Domain.cs:3326` |
| A7 | `Tenant` aggregate có `Name`; `Tenants` DbSet trong PG | `TenantAggregate/Tenant.cs:14`; `IVanAnDbContext.cs:54` |
| A8 | Enforcement chain: global hide-flag → consent(purpose×scopeTenant) → grant(category×tenant) — fail-closed | `PriorityConsentEnforcementService.cs:84-110` |
| A9 | Consent customer endpoints đã đủ: POST/GET/POST-revoke `/api/v1/priority/consents*` (purpose + tenantScopeId) | `PriorityConsentsController.cs` |
| A10 | Sharing grant endpoints đã đủ: POST/GET/DELETE `/api/v1/priority/sharing/*` | `PrioritySharingController.cs` |
| A11 | KhachLink client `PriorityPrivacyHttpService` **thiếu**: grant create/revoke, consent grant, tenant-matrix | `PriorityPrivacyHttpService.cs` (chỉ có reads + revokeConsent + settings + requests) |
| A12 | UI hiện GUID cắt 8 ký tự thay tên shop; history chỉ render enum raw | `PriorityPrivacySection.razor:164,194-205` |
| A13 | `/privacy` chỉ reachable qua nút "Quản lý" trong compact card ở `/profile` — NavMenu chưa có link | `PriorityPrivacySection.razor:61-62`; `NavMenu.razor` |
| A14 | DTO `DataAccessAuditDto` có `AccessorTenantId` nhưng không tên; cố tình không expose `ActorUserId` (privacy) | `IPrivacyRightsService.cs:84-98` |
| A15 | Category→purpose map: BasicProfile/ContactInfo/LoyaltySummary→ProfileSharing; Preferences→PreferenceSharing; Credentials*→CredentialSharing; VisitHistory→Presence/ProfileSharing | `PriorityConsentEnforcementService.cs:283-296` |
| A16 | Audit hiện chỉ phủ: shared-profile build + credential presentation + self-service actions. Đọc local ShopERP POS (SQLite) KHÔNG ghi audit PG | `RecordSharedProfileAuditAsync`; `CredentialPresentationService` |

## 2. GAP → DESIGN DECISIONS (đã chốt, không tranh luận lại)

- **D1 — Tenant name resolve server-side.** `SharingGrantDto` + `DataAccessAuditDto` thêm
  `TenantName`/`AccessorTenantName`; service batch-join `Tenants` (`.IgnoreQueryFilters()`,
  platform-level). Client KHÔNG gọi tenant directory riêng.
- **D2 — Actor attribution qua contract mở rộng, KHÔNG qua outbox event.** Thêm optional
  `actorUserId` query param vào `GET /api/internal/priority/shared-profile` (additive,
  backward compat) → enforcement ghi vào `DataAccessAuditEntry.ActorUserId` (column sẵn).
  ShopERP `PrioritySharedProfileClient` forward `staffUserId`. Event `PriorityProfileViewed`
  giữ nguyên cho consumer tương lai — PV không tạo consumer (tránh double audit rows).
- **D3 — Customer-facing actor = label, KHÔNG raw id.** `GetAccessHistoryAsync` resolve
  `ActorUserId` + `AccessorTenantId` → `UserTenants.Role` → `ActorLabel`:
  "Owner"→"Chủ shop" · "Staff"/khác→"Nhân viên" · null+Staff→"Nhân viên cửa hàng" ·
  Customer→"Bạn" · System/SystemAdmin→"Hệ thống"/"Quản trị hệ thống". Không lộ userId.
- **D4 — Toggle semantics per-tenant:**
  - OFF → `DELETE /sharing/grants/{id}` (revoke grant). **KHÔNG revoke consent** — một
    purpose (vd ProfileSharing) phủ 3 category; revoke consent sẽ over-deny.
  - ON → `POST /consents` (purpose tương ứng, scopeTenantId=tenant) → `POST /sharing/grants`.
    Consent trước, grant sau; lỗi giữa chừng → inline error, state server làm chuẩn.
- **D5 — Tenant discovery cho matrix** = union `Consent.ScopeTenantId` ∪ `SharingGrant.GrantTenantId`
  ∪ `DataAccessAudit.AccessorTenantId` của customer (IgnoreQueryFilters, explicit CustomerId).
  Tenant bị xóa/unknown → hiển thị "Cửa hàng không xác định" + vẫn cho revoke.
- **D6 — KHÔNG đụng Domain entity, KHÔNG migration.** Mọi field cần thiết đã có (A1).
  Chỉ DTO/contract/service/UI. Gate 5 không trigger.
- **D7 — Global hide-flags giữ nguyên vai trò "khóa tổng".** Matrix hiển thị category bị
  global-hide ở trạng thái disabled + note "Đang ẩn với mọi cửa hàng (cài đặt chung)".
- **D8 — Consent purpose orchestration nằm trong service mới** `ITenantPrivacyViewService`
  (hoặc mở rộng `PrivacyRightsService`): endpoint matrix tổng hợp + effective state
  (granted/denied/hidden) — controller thin như hiện tại.
- **D9 — Categories customer-facing = 6 nhóm** map 1:1 với hide flags: BasicProfile,
  ContactInfo, Preferences, Credentials (gom CredentialIdentity/Business/Membership vào
  "Credentials" cho UX đơn giản), LoyaltySummary, VisitHistory. Category lẻ Credential*
  trong grant DB vẫn đọc được nhưng UI group về "Định danh/Chứng nhận".

## 3. PHẦN VIỆC & TASK CARDS

| Card | Nội dung | Đụng Domain? | Migration? |
|---|---|---|---|
| **PV0** `task_pv0_code_audit.md` | Re-verify facts A1–A16 trong session implement; confirm contract shapes; lock DTO field names | — | — |
| **PV1** `task_pv1_audit_visibility.md` | TenantName + ActorLabel + actorUserId contract + ShopERP forward + history UI vi | Không | Không |
| **PV2** `task_pv2_tenant_matrix.md` | `GET /privacy/tenants` matrix + toggles orchestration + grants card tên shop + NavMenu link | Không | Không |

Thứ tự: PV0 → PV1 → PV2 (mỗi card 1 PR, pattern cloud `feat/customer-privacy-pv*`).
PV2 phụ thuộc PV1 (dùng TenantName trong grants UI). Có thể gom PV1+PV2 một PR nếu session gộp.

## 4. HẠN CHẾ ĐÃ BIẾT (nói thẳng với user)

- Audit không phủ đọc local trong POS ShopERP (SQLite replica) — A16. Muốn "mọi lần staff
  mở khách trong POS" cần phase sau (emit audit qua NATS từ ShopERP → Gateway). PV chỉ
  audit các lần truy cập qua `shared-profile` + credential + self-service.
- `PriorityProfileViewed` event (staffUserId) vẫn dead — PV2c/future có thể consume để ghi
  audit chi tiết hơn (vd sessionId, thời điểm xem trong inbox). Out of scope PV.
- Tên shop lấy từ `Tenants.Name` (PG source of truth) — shop chưa đặt tên → fallback
  `Cửa hàng {8 ký tự}`.

## 5. RỦI RO

- `actorUserId` param có thể bị caller nội bộ lạm dụng forge → chỉ dùng cho label hiển thị,
  không dùng cho security decision; ghi `ReasonCode="actor_unverified"` khi param có nhưng
  không resolve được trong UserTenants.
- Matrix endpoint N+1 → bắt buộc batch query (3 query max: tenants, grants, consents).
- Tenant count lớn → paging ma trận theo tenant (mặc định hiện tất cả — số tenant/customer thực tế nhỏ).

## 6. LIÊN KẾT

- Cards PR1A/PR1B/PR1C gốc: `docs/AI/tasks/vanan_priority/task_pr1{a,b,c}_*.md`
- SRS Priority: `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.1/§5.1/§8.4
