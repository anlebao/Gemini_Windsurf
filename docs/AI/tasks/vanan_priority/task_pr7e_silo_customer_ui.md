# TASK CARD PR7E — VIP SILO: KhachLink customer UI (tenant-scoped picker, wallet breakdown, shop CTA)

> Status: ✅ DONE — merged develop (PR7A–F `4be414c6`…`97f56694`, docs `494302e5`) + **RV demo PASS 2026-12-27**: full lifecycle mint→opt-in→buy `rv-silo-tuan` 45k→Tingee paid→sub active+ScopedTenantId→check-in burn silo lot (45k→35k, platform untouched)→order→paid→accounting reconcile. Browser RV: CTA shop page→picker 2 nhóm ĐỀ XUẤT→Mua→Tingee checkout 45.000đ live→wallet scopedBalance đúng. Depends: PR7C (API `/plans` có `issuingTenant`, `/wallet` có `scopedBalance`).
> Phạm vi: `5_WebApps/KhachLink` only. UI Platform components bắt buộc. Không đụng check-in theater (đã per-tenant sẵn).
>
> **TDD:** bUnit tests cho từng component/state mới trước khi implement.
> **Gate 4:** layout changes → E2E spec tại `6_Testing/e2e-tests/`.
> **F18 lesson — HARD RULE:** mọi DTO mới phải có test deserialize payload thật (enum string format) — KHÔNG fail-open che giấu. Xem `PriorityMembershipHttpService` + bUnit tests đã viết cho F18 làm pattern.

---

## 1. MODELS (KhachLink/Services/Http hoặc Models — mirror file F18 đã sửa)

- `PriorityPlanInfo` thêm `IssuingTenant { Id, Name }?`
- `PriorityWalletInfo` thêm `ScopedBalance { Platform, ByTenant[] { TenantId, TenantName, BalanceVnd } }`
- Mirror enum string đúng như F18 — thêm `[JsonStringEnumConverter]` awareness vào contract test

## 2. PLAN PICKER — group theo tenant (`PriorityPlanPicker.razor` + css)

- Group render: nhóm "Vạn An Priority" (issuingTenant=null) trước, sau đó mỗi tenant 1 nhóm có header tên quán + badge "Dành riêng cho quán này" trên silo plan card
- Silo card visual: reuse card structure + thêm tenant badge (Platform `VanAnChip`/`VanAnBadge` component — check component thật trong UI Platform trước khi viết, KHÔNG tự viết span)
- Silo plan card hiện rõ scope: dòng phụ "Chỉ dùng tại {tenantName}" dưới benefits (SRS §3.2 — copy phải mang nghĩa "gói dành riêng cho quán", KHÔNG "quán bán" — legal D1-A)
- Buy button silo plan → cùng `SubscribePlan` flow — server đã route
- Nhóm tenant chỉ hiện khi tenant đó có ≥1 active silo plan (server đã filter)

## 3. SHOP PAGE CTA (điểm entry mới)

- Trên trang shop/store detail (tenant context): nếu tenant có active silo plans → CTA section "Gói VIP dành riêng cho {tenantName}" → scroll/deep-link tới picker với `?tenant={id}` filter preselect nhóm đó
- Locate shop page component thật trong KhachLink (store profile / tenant detail route) — đọc route hiện có trước khi quyết entry point chính xác; nếu không có shop page phù hợp → STOP, báo lại (SRS §7 giả định có)
- CTA cần tenant context → `PriorityPlanPicker` nhận optional `[Parameter] TenantId? ContextTenant` → sort nhóm đó lên đầu + highlight

## 4. WALLET CARD — breakdown (`PriorityWalletCard`/`PriorityWalletSection` component thật — locate tên đúng)

- Giữ balance tổng làm hero như hiện tại
- Thêm breakdown block khi `scopedBalance.byTenant` non-empty: mỗi dòng `{tenantName}: {balance}đ` + label "Dùng chung mọi quán" cho platform
- Empty state (chỉ platform credit): không render breakdown block — UI giữ y như hiện tại (zero regression cho khách không-silo)

## 5. MEMBERSHIP DISPLAY — silo subs

- Membership card giữ global (D4-A) — không đổi
- Nếu customer có active silo subscription: thêm entry nhỏ "Gói {tenantName} — còn {days} ngày" trong section gói — reuse component hiển thị sub hiện tại + tenant label

## 6. TESTS

- bUnit: picker render 2 nhóm (platform 2 plans + tenant A 1 plan) — assert headers + badge text "Dành riêng cho quán này"
- bUnit: wallet breakdown visible khi byTenant non-empty, hidden khi empty (positive + negative)
- bUnit: silo card buy → gọi SubscribePlan đúng planCode
- Contract tests: deserialize payload `/plans` + `/wallet` thật (string enums) — theo đúng pattern test F18
- E2E spec (Gate 4): flow shop page → CTA → picker mở đúng nhóm tenant

## 7. ACCEPTANCE (RV trên demo — sau deploy)

- [ ] `/priority` hiện nhóm "Cafe X" với badge khi tenant X bật silo + có plan — visual verify + DOM testid
- [ ] Wallet card breakdown đúng số (đối chiếu DB lots)
- [ ] Shop page CTA → picker preselect nhóm tenant
- [ ] Zero regression: customer chỉ có platform credit → UI pixel-identical hiện tại
- [ ] Contrast premium theme giữ đúng (F21 `::deep` không bị phá — mọi rule mới cho silo đi qua `::deep` nếu target child component)

## 8. NON-GOALS

- KHÔNG đổi check-in theater, QR pass, staff inbox
- KHÔNG multi-currency/format mới — reuse fmt tiền hiện có
- KHÔNG filter/discover phức tạp (search tenant plans) — group đơn giản là đủ cho pilot
