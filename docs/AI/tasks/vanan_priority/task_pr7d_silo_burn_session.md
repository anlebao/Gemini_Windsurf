# TASK CARD PR7D — VIP SILO: burn ordering + check-in resolution per tenant scope

> Status: ✅ DONE — merged develop (PR7A–F `4be414c6`…`97f56694`, docs `494302e5`) + **RV demo PASS 2026-12-27**: full lifecycle mint→opt-in→buy `rv-silo-tuan` 45k→Tingee paid→sub active+ScopedTenantId→check-in burn silo lot (45k→35k, platform untouched)→order→paid→accounting reconcile. Browser RV: CTA shop page→picker 2 nhóm ĐỀ XUẤT→Mua→Tingee checkout 45.000đ live→wallet scopedBalance đúng. Depends: PR7C (lots đã stamp `AttributedTenantId`, subs đã stamp `ScopedTenantId`).
> Phạm vi: burn service + check-in eligibility resolution trong `3_CoreHub/Services/Priority/` + `2_Gateway/Services/Priority/`. KHÔNG UI.
>
> **TDD bắt buộc:** đây là money-path — test matrix ordering là core deliverable của task này, không phải phụ.

---

## 1. SCOPE — `PriorityCheckinBurnService.BurnForCheckinAsync` (SRS v2.3 §5.2)

Hiện tại: `SelectOpenLots` FEFO toàn bộ open lots của account.

Thay ordering thành 2-tầng (D5-A):

```
lots = open lots của account, order:
  1. AttributedTenantId == sessionTenant   (silo credit của quán đang check-in)
  2. AttributedTenantId == null            (platform credit)
→ KHÔNG BAO GIỜ chọn lot AttributedTenantId == tenant khác (không trong result set)
→ FEFO (ExpiresAt asc) trong từng nhóm giữ nguyên
```

- `TenantId sessionTenant` đã có sẵn trong signature (`ProcessCheckinAsync` truyền) — chỉ đổi `SelectOpenLots` thêm filter `AttributedTenantId == null || AttributedTenantId == sessionTenant` + sắp xếp 2 nhóm
- Ledger Burn entries giữ nguyên `AttributedTenantId = session tenant` (đã đúng sẵn — attribution nghĩa "ai phục vụ")

## 2. CHECK-IN ELIGIBILITY — `IsEffectiveAt` + subscription filter

Truy `IsEffectiveAt` + nơi quyết định "customer có quyền check-in VIP tại tenant X" (PriorityVisitSessionService / CheckinAccessResult path + staff check-in service gateway):

- Active sub giờ phải thỏa: `ScopedTenantId == null || ScopedTenantId == session.TenantId`
- Silo sub của tenant B KHÔNG mở quyền VIP tại tenant A
- Membership (Free/Premium) giữ global — không đổi (D4-A): khách Premium platform check-in được mọi nơi như cũ; khách chỉ có silo sub quán X → chỉ VIP ở quán X
- Điểm đụng có thể là 1 query `.Where(s => s.Status == Active)` → thêm predicate scope — locate chính xác lúc implement (search `Status == PrioritySubscriptionStatus.Active` trong CoreHub + Gateway)

## 3. GIFT REDEEM SCOPE

- `ApplyGiftAsync` đã stamp lot theo plan (PR7C) — task này verify: gift code của silo plan redeem → lot khóa tenant → burn ordering §1 áp dụng đúng. Chỉ test, không đổi mechanics.

## 4. TESTS — ma trận bắt buộc

| # | Setup | Expect |
|---|---|---|
| T1 | silo lot A (10k) + platform lot (50k), check-in tenant A fee 10k | Trừ hết lot A, platform nguyên |
| T2 | silo lot A (5k) + platform (50k), fee 10k tại A | Trừ 5k lot A + 5k platform (FEFO qua ranh giới nhóm) |
| T3 | silo lot A + silo lot B, check-in A | Chỉ lot A bị trừ — lot B nguyên vẹn |
| T4 | Chỉ silo lot A, check-in B | Không có lot eligible → outcome như "không đủ/không có credit" hiện tại (verify outcome enum thật — NoCredit vs Partial) |
| T5 | silo sub tenant X active → check-in tenant X → eligible; check-in tenant Y → không eligible |
| T6 | Tenant tắt `VipSiloEnabled` SAU khi đã bán → check-in vẫn burn silo lot bình thường (SRS AC-5 — credit đã trả không mất) |
| T7 | Regression: chỉ platform lots → behavior y hệt trước PR7D |

T7 phải chạy trước/sau refactor không đổi — pin behavior.

## 5. ACCEPTANCE (RV trên demo)

- [ ] Seed silo lot + platform lot cho QC customer → check-in demo → ledger Burn giảm đúng nguồn (query `PriorityCreditLots.RemainingVnd` trước/sau đối chiếu)
- [ ] Check-in tenant khác (tạo bằng tenant demo thứ 2 hoặc đổi session tenant) → silo lot không động
- [ ] Staff check-in flow (inbox) vẫn hoạt động — không break PR2B
- [ ] `docker logs` không có warning mới trong burn subscriber

## 6. NON-GOALS

- KHÔNG partial-burn UX mới ("thiếu credit silo" messaging là product quyết định — hiện trả outcome hiện có)
- KHÔNG expiry-worker changes (lot expiry theo ExpiresAt giữ nguyên — silo lot hết hạn → Expiry burn như cũ, AttributedTenantId ledger = tenant phát hành để audit)
