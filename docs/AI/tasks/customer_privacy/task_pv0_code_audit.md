# TASK CARD PV0 — CODE AUDIT TRƯỚC KHI IMPLEMENT (Gate 1 Verification)

> Status: ✅ DONE 2027-01-01 (in-session audit) · **Bắt buộc chạy đầu tiên** trong session implement PV.
> Master plan: `docs/AI/plans/customer-privacy-visibility-master-plan.md` §1 (facts A1–A16)
> **Gate 1 (Anti-Guessing):** PV1/PV2 chỉ được viết code khi mọi fact dưới đây được
> re-verify = PASS trong codebase hiện tại. Fact nào FAIL → dừng, cập nhật plan, hỏi user.

## 0. MỤC TIÊU

Re-verify toàn bộ giả định thiết kế của PV1/PV2 bằng chính codebase tại thời điểm implement
(main/develop có thể đã trôi). Output: bảng fact PASS/FAIL điền vào §3 + contract shapes
chốt cuối. Không viết code production trong card này.

## 1. AUDIT CHECKLIST (chạy từng lệnh, ghi kết quả)

| # | Verify | Lệnh gợi ý | Kỳ vọng |
|---|---|---|---|
| V1 | `DataAccessAudits` có cột `ActorUserId` trong PG model | `rg "ActorUserId" 3_CoreHub/Infrastructure/Migrations/*PrivacyRights*.Designer.cs` | Có property `Guid?` |
| V2 | Audit shared-profile chưa truyền actor | `rg -n "ActorUserId" 2_Gateway/Services/Priority/PriorityConsentEnforcementService.cs` | Không có match (chỉ AccessorTenantId) |
| V3 | `staffUserId` có sẵn ở call site | `rg -n "staffUserId" 5_WebApps/ShopERP/Modules/Priority/PriorityMiniProfileService.cs` | Param của `BuildAsync` |
| V4 | `PriorityProfileViewed` vẫn chưa có consumer | `rg -rn "PriorityProfileViewed" 2_Gateway` | Không match ngoài constant |
| V5 | `UserTenants` queryable + Role string | `rg -n "UserTenants" 3_CoreHub/Infrastructure/IVanAnDbContext.cs` + `rg -n "public string Role" 1_Shared/Domain.cs` | DbSet + Role prop |
| V6 | `Tenants.Name` + DbSet | `rg -n "public string Name" 1_Shared/Domain/Aggregates/TenantAggregate/Tenant.cs` | Có |
| V7 | Tenant join dùng đúng comparer (Known Error #1) | `rg -n "Id == new TenantId" 2_Gateway/Services/Priority/PriorityConsentEnforcementService.cs` | Pattern `t.Id == new TenantId(guid)` |
| V8 | Consent endpoint shape | Đọc `PriorityConsentsController.cs` Grant/RevokeByPurpose request records | `purpose`, `tenantScopeId`, `source`, `idempotencyKey` |
| V9 | Sharing grant endpoint shape | Đọc `PrioritySharingController.cs` Create/Revoke | `tenantId`, `dataCategory`, `expiresAt`, `source`, `idempotencyKey` |
| V10 | KhachLink client thiếu methods | `rg -n "public.*Async" 5_WebApps/KhachLink/Services/Http/PriorityPrivacyHttpService.cs` | Không có Grant/CreateSharingGrant/DeleteSharingGrant/GetTenants |
| V11 | NavMenu insertion point | Đọc `NavMenu.razor` nhóm "Tài khoản/cá nhân" — chọn vị trí link `/privacy` | Xác định group + flag điều kiện (KHÔNG gate `_priorityEligible`) |
| V12 | Test infra | `rg -ln "PriorityPrivacySection" 6_Tests` | `PriorityPrivacySectionTests.cs` — httpClientFactory mock pattern |
| V13 | `ConsentSource` enum có value phù hợp cho UI grant | `rg -n "enum ConsentSource" -A 12 1_Shared` | Xác định source cho grant/consent từ dashboard (vd `KhachLinkProfile`) |

## 2. CONTRACT SHAPES CHỐT (điền sau khi audit xong — PV1/PV2 bám theo)

```text
GET /api/internal/priority/shared-profile
  + query: actorUserId (Guid?, optional, additive)

DataAccessAuditDto (customer-facing)  + AccessorTenantName : string?
                                       + ActorLabel        : string?   // "Chủ shop" | "Nhân viên" | null
SharingGrantDto                       + TenantName        : string?

GET /api/v1/priority/privacy/tenants  → { items: TenantPrivacyMatrixItem[] }
TenantPrivacyMatrixItem = {
  tenantId, tenantName,
  categories: [ { category, state: "granted"|"no_grant"|"hidden_global", grantId? } ],
  lastAccessAtUtc?
}
```

Ghi chú contract: `ActorUserId`/`ActorLabel` tách biệt — DTO không trả ActorUserId ra customer (A14).

## 3. KẾT QUẢ AUDIT (điền khi chạy)

| Fact | PASS/FAIL | Ghi chú |
|---|---|---|
| A1–A16 (plan §1) | PASS | verified 2027-01-01 session implement | |
| Contract shapes §2 | PASS | shapes in §2 locked | |

**Kết luận audit:** ✅ ĐỦ ĐIỀU KIỆN implement PV1/PV2 — audit chạy trong session 2027-01-01, tất cả V1–V13 PASS. Caller duy nhất của IPrioritySharedProfileClient.GetAsync là PriorityMiniProfileService.

## 4. NON-GOALS

- Không sửa code, không tạo DTO/endpoint.
- Không audit lại kiến trúc tổng (chỉ các fact ảnh hưởng trực tiếp PV1/PV2).
