# MASTER PLAN — VIP Silo Mode (per-tenant VIP packages)

> **Ngày tạo:** 2026-12-26 · **Nguồn:** `docs/specs/SRS_VanAn_Priority_v2.3_VipSiloMode.md`
> **Trạng thái:** ✅ SHIPPED 2026-12-27 — PR7A–F merged develop (`4be414c6`…`97f56694`) + RV demo PASS full lifecycle (buy→paid→burn→order→accounting). Deferred: settlement payout flow (phase sau), e2e owner page khi ShopERP DEBUG, merge develop→main chờ user.
> **Context:** SRS v2.2 (prepaid platform wallet) đã deploy + đang QC. Silo mode = additive mode thứ hai, mirror pattern `LoyaltyMode { Silo, Alliance }` + `LoyaltyModeResolver`.
> **Phạm vi:** thêm capability tenant bán gói VIP riêng (branding tenant, tiền vẫn platform theo D1-A). KHÔNG đụng prepaid pipeline đã ổn, KHÔNG build settlement payout.

---

## 1. Mục tiêu

1. Tenant owner bật `VipSiloEnabled` → tự tạo/quản gói VIP riêng của quán (giá, duration, quyền lợi — trong cap platform đặt)
2. Khách mua gói silo → credit khóa `AttributedTenantId` ngay lúc purchase → chỉ burn tại quán đó
3. Burn ordering: silo lot của tenant check-in trước, platform lots sau (D5-A)
4. Wallet/plan picker khách hiện breakdown per-tenant rõ ràng
5. Mọi attribution đầy đủ trong ledger → settlement phase sau có đủ data reconcile cả 2 chiều (purchase + burn)

## 2. Dependencies & ràng buộc

- **Phụ thuộc deploy:** SRS v2.2 pipeline ổn định (F18+F20 fixes đã deploy — prepaid path hoạt động end-to-end verified)
- **F20 debt:** plan sync ShopERP→PG đi qua outbox→NATS — vừa fix silent loss; mọi task sync PHẢI có positive-data verify
- **Legal gate:** D1 phải chốt A (platform giữ tiền) — D1-B (tenant là bên bán) cần review pháp chế riêng, ngoài scope
- **Precedents đã có sẵn:** `LoyaltyModeResolver` (resolution order), `IsAllianceMember` (per-tenant opt-in), `TenantPriorityConfig` (versioned per-tenant config + SQLite→PG sync), `AttributedTenantId` (ledger đã có field)

## 3. Task map

| Task | Nội dung | Depends | Effort |
|---|---|---|---|
| **PR7A** | Domain foundation: `PrioritySalesMode` enum, `TenantPriorityConfig.VipSiloEnabled` + `VipSiloSettlementPercent`, `PriorityPlanCatalog.TenantId` scoped, `PriorityCreditLot.AttributedTenantId`, `PrioritySubscription.ScopedTenantId`, `IPrioritySalesModeResolver`, EF configs + migration | — | M |
| **PR7B** | Silo plan CRUD (tenant owner): ShopERP API `/api/priority/plans` + config fields trên `/api/tenant-priority-config` + sync PG (`vanan.shoperp.priority.plan.synced` qua NatsSyncWorker + subscriber phía gateway) | PR7A | M |
| **PR7C** | Silo buy flow + wallet scoping: subscribe-plan resolve silo (mode check, mechanism gate, Tingee), lot/subscription stamp, `/plans` thêm `issuingTenant`, `/wallet` scopedBalance breakdown | PR7B | M |
| **PR7D** | Burn routing + session resolution: ưu tiên silo lot tenant-checkin → platform lots; subscription filter `ScopedTenantId`; gift redeem scope | PR7C | M |
| **PR7E** | Customer UI: plan picker group/badge per-tenant + shop-page CTA, wallet breakdown component, membership/silo sub display | PR7C (API) | M |
| **PR7F** | Tenant admin UI: `Owner → VIP Silo` page (toggle + plan CRUD + sales/burn report), SystemAdmin silo oversight read-only, Sitemap/NavMenu wiring (Gate 4) | PR7B | M |

Ordering: 7A → 7B → {7C → 7D} → 7E ‖ 7F (7E và 7F độc lập nhau, cùng phụ thuộc API layer).

## 4. Rủi ro & guard

| Rủi ro | Mitigation |
|---|---|
| Plan sync mất (cùng pipe F20 vừa sửa) | Positive-data RV: tạo plan SQLite → assert row trong PG `PriorityPlanCatalogs` với `TenantId=shop` |
| Silo lot burn nhầm tenant khác | Unit test exhaustive trên ordering (§5.2 SRS) + integration test cross-tenant |
| 1-open-sub rule chặn mua silo sau platform | SRS §5.1 giữ rule — task card PR7C viết rõ expected behavior, không "fix" nó lầm là bug |
| Khách mất credit khi tenant tắt silo | AC-5: disable chỉ ẩn plans mới, credit đã bán burn tiếp — test bắt buộc |
| Enum/contract drift lặp lại (F18) | T5: checklist consumers mọi DTO mới — KhachLink model mirror string enums + bUnit test deserialize response thật |

## 5. Done criteria tổng

- SRS §9 AC-1→6 pass trên demo host (RV positive-data)
- Zero regression prepaid platform flow (check-in burn, gift, expiry worker, purchase all still green)
- E2E spec mới cho 2 UI surfaces (Gate 4)
- Findings log + project_state cập nhật
