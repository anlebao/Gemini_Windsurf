# TASK CARD PV1 — ACCESS HISTORY "AI — SHOP NÀO — XEM GÌ — KHI NÀO"

> Status: ✅ DONE 2027-01-01 · actorUserId contract (Gateway → audit) + TenantName/ActorLabel resolution + vi history UI. Build green, tests pass.
> Master plan: `docs/AI/plans/customer-privacy-visibility-master-plan.md` (D1–D3)
> Mục tiêu: dòng "Lịch sử truy cập dữ liệu" trên `/privacy` đọc được đầy đủ —
> `Nhân viên — Van An Trading xem Hồ sơ cơ bản, Liên hệ — 14:20 01/01 · Được phép`.
> **Gate 5: KHÔNG** (không đụng entity, không migration — ActorUserId column sẵn, A1).

## 0. QUYẾT ĐỊNH ĐÃ CHỐT (từ plan — không tranh luận lại)

- Tenant name resolve **server-side** trong service (D1); client không gọi tenant directory.
- Actor attribution qua `actorUserId` param additive trên internal contract (D2);
  ShopERP forward `staffUserId` đã có sẵn.
- Customer-facing actor = `ActorLabel` (role-derived), KHÔNG trả raw userId (D3, A14).
- `actorUserId` không resolve được trong UserTenants → vẫn ghi audit, `ActorLabel=null`,
  UI fallback theo ActorType. Không dùng actorUserId cho security decision.
- `PriorityProfileViewed` event giữ nguyên — không tạo consumer trong card này (A5).

## 1. SCOPE

### Trong scope

**A. Contract + enforcement (Gateway)**
1. `GET /api/internal/priority/shared-profile` nhận optional `actorUserId` (Guid?) →
   forward vào `BuildSharedProfileAsync`.
2. `IPriorityConsentEnforcementService.BuildSharedProfileAsync` + `RecordSharedProfileAuditAsync`
   nhận/truyền `actorUserId` → `DataAccessAuditEntry(ActorUserId: actorUserId)`.
3. `ActorType` khi actorUserId!=null vẫn `Staff` (role chi tiết resolve lúc đọc, D3).

**B. Service (CoreHub)**
4. `DataAccessAuditDto` + `AccessorTenantName : string?` + `ActorLabel : string?`.
5. `GetAccessHistoryAsync`: sau khi page rows → 1 batch query `Tenants`
   (IgnoreQueryFilters) theo distinct AccessorTenantId → map name; 1 batch query
   `UserTenants` theo distinct (ActorUserId,AccessorTenantId) → map ActorLabel
   ("Owner"→"Chủ shop", else "Nhân viên"). Tenant mất tích → null (UI fallback).
6. `SharingGrantDto` + `TenantName : string?`; `ListForCustomerAsync` batch-join tương tự.

**C. ShopERP**
7. `IPrioritySharedProfileClient.GetAsync(customerId, accessorTenantId, actorUserId, ct)` —
   additive optional param cuối; append `&actorUserId=` khi != null.
8. `PriorityMiniProfileService.BuildAsync` truyền `staffUserId` vào call.
9. Caller khác của `sharedProfileClient.GetAsync` (nếu có — verify PV0 V3) cũng forward
   user id khi có; không có → null.

**D. KhachLink UI**
10. `PriorityPrivacyModels`: `PrivacyAccessAuditItemModel` + `AccessorTenantName`, `ActorLabel`;
    `PrivacySharingGrantModel` + `TenantName`.
11. `PriorityPrivacySection.razor`:
    - Grants card: `cửa hàng <code>GUID</code>` → **tên shop** (fallback `Cửa hàng {guid8}`).
    - History row: `{ActorLabel|ActorType vi} — {TenantName|fallback} {action vi} {categories vi}
      — {HH:mm dd/MM} · {Outcome vi}`. Denied → badge đỏ "Đã chặn".
    - Vi-label maps: ActorType (Bạn/Nhân viên/Chủ shop/Quản trị/Hệ thống), Action
      (Xem hồ sơ/Xuất dữ liệu/Gửi yêu cầu/Đổi cài đặt/Thu hồi đồng ý/Thu hồi chia sẻ/Xóa/Hạn chế),
      Category (Hồ sơ cơ bản/Liên hệ/Sở thích/Lịch sử ghé thăm/Định danh/Tích điểm),
      Outcome (Được phép/Đã chặn/Một phần/Lỗi). `FieldsAccessed` CSV → join vi labels.

### Ngoài scope
- Tenant matrix + toggles (PV2) · NavMenu link (PV2) · audit cho đọc local POS (plan §4).

## 2. FILES DỰ KIẾN

| Layer | File | Thay đổi |
|---|---|---|
| Contract | `2_Gateway/Controllers/PrioritySharedProfileController.cs` | +actorUserId param |
| Service | `2_Gateway/Services/Priority/PriorityConsentEnforcementService.cs` | signature + audit entry |
| Service | `3_CoreHub/Services/Privacy/IPrivacyRightsService.cs` | DTO +2 fields |
| Service | `3_CoreHub/Services/Privacy/PrivacyRightsService.cs` | batch resolve name+label |
| Service | `3_CoreHub/Services/Priority/ISharingGrantService.cs` | DTO +TenantName |
| Service | `3_CoreHub/Services/Priority/SharingGrantService.cs` | join Tenants |
| ShopERP | `5_WebApps/ShopERP/Modules/Priority/PrioritySharedProfileClient.cs` | +actorUserId |
| ShopERP | `5_WebApps/ShopERP/Modules/Priority/PriorityMiniProfileService.cs` | forward staffUserId |
| KhachLink | `5_WebApps/KhachLink/Models/PriorityPrivacyModels.cs` | models +3 fields |
| KhachLink | `5_WebApps/KhachLink/Components/PriorityPrivacySection.razor` | render name+label+vi |
| Tests | `6_Tests/VanAn.Core.Tests/**` | theo §3 |

## 3. TESTS (TDD — viết trước, xem fail)

| # | Test | Assert |
|---|---|---|
| T1 | Enforcement audit ghi ActorUserId khi param có | row.ActorUserId == staffId |
| T2 | actorUserId null → row.ActorUserId null (backward compat) | — |
| T3 | Controller chấp nhận `?actorUserId=` hợp lệ; bỏ qua rỗng | 200 + audit đúng |
| T4 | GetAccessHistory: AccessorTenantId → TenantName đúng | name match |
| T5 | Tenant không tồn tại → TenantName null | không throw |
| T6 | ActorUserId+tenant resolve Role="Owner" → ActorLabel "Chủ shop" | — |
| T7 | Role khác / không có row UserTenants → "Nhân viên"/null | — |
| T8 | ListForCustomer → TenantName map đúng per grant | — |
| T9 | bUnit: history row render tên shop + actor label + vi text | markup chứa "Chủ shop", tên shop, "Được phép" |
| T10 | bUnit: grant row hiện TenantName không GUID | — |
| T11 | ShopERP client append actorUserId vào query khi !=null | URL chứa param |

Test DB: SQLite thật `DataSource=test_{guid};Mode=Memory;Cache=Shared` theo
`VanAnDbContextTestFactory.cs`. bUnit: mở rộng mock trong `PriorityPrivacySectionTests.cs`.

## 4. DEFINITION OF DONE

- [ ] T1–T11 xanh (viết fail trước).
- [ ] `guard-check.ps1` + build Gateway/CoreHub/ShopERP/KhachLink 0 error.
- [ ] History row mẫu render: `Chủ shop — {Tên shop} xem Hồ sơ cơ bản — HH:mm dd/MM · Được phép`.
- [ ] Không field nào trả raw ActorUserId ra customer response (grep DTO serialize).
- [ ] Backward compat: caller cũ không gửi actorUserId vẫn 200.

## 5. RV (sau deploy)

1. Staff đăng nhập ShopERP → mở Priority Inbox mini-profile của customer X.
2. Khách X mở `/privacy` trên KhachLink → history có dòng `Nhân viên — {Tên shop thật}
   xem ... — vừa xong · Được phép` (positive-data assert, T4 rule).
3. Revoke grant → staff gọi lại → history có dòng `Đã chặn` (tenant + category đúng).
