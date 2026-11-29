# TASK CARD: W1 — Buyer Fast Path (takeaway storefront layout)

> Created: 2026-11-29 · Status: **APPROVED 2026-11-29 — ready to implement** · Master plan `docs/AI/plans/cafe-takeaway-master-plan.md` §3-W1 · SRS `docs/specs/SRS_Cafe_Takeaway_Layout_v1.0.md` §4
> Pilot tenant: **Vạn An Cafe (HKD Group 1)** — canary flag ON
> FR coverage: **FR-B1, B2, B3, B4, B5, B6, B11, B12** · KPI chủ: O1 (reorder ≤3 chạm), O2 (đặt món mới ≤60s)

---

## 1. Objective

Layout lại storefront `/store/{slug}` theo takeaway mode cho tenant bật `Takeaway_Mode_Enabled`: menu trong viewport đầu, 1-chạm-add, quick sheet tuỳ chọn, bottom order bar cố định. **Tenant flag OFF hoặc không có flag → pixel-identical với production hiện tại** (bảo hiểm merge sớm).

## 2. Baseline sweep (chạy TRƯỚC khi đụng file — sweep-first)

```
1. dotnet build VanAn.sln → 0 errors
2. ./scripts/guard-check.ps1 → ALL PASSED
3. Playwright spec hiện có chạm storefront/cart (mobile-layout, ux-fixes-wave, storefront specs nếu có) → PASS trên main
4. Ghi SHA + kết quả vào maintenance log khi done
```

Nếu baseline không xanh → STOP, báo user (không fix lạc scope).

## 3. Composition pattern quyết định (không fork)

- `Store.razor` thêm branch: `if (_store.TakeawayMode) → render <TakeawayStoreLayout .../>` (component mới trong `5_WebApps/KhachLink/Components/Takeaway/`), else giữ nguyên markup hiện tại **verbatim**.
- Toggle nguồn: `ShopFeatureSettingsDto.Takeaway_Mode_Enabled` (thêm cột SQLite ShopERP migration + expose qua API storefront config Store.razor đang đọc — follow pattern toggle hiện có như `QR_TableNumber_Enabled`).
- Admin checkbox trong trang settings hiện có (`/settings/shop-features`).

## 4. Tasks

| # | Task | FR | Acceptance criteria |
|---|---|---|---|
| W1-1 | Compact header ≤140px + mode switcher Mang đi/Tại bàn — **tenant hybrid hiển thị cả 2 đồng thời** (REVISED: pilot Vạn An Cafe vừa take-away vừa tại bàn, không either/or). Entry quyết default: QR tại bàn → khóa "Tại bàn + số bàn"; link/QR quầy → default "Mang đi". Tại bàn chỉ hiện khi `QR_TableNumber_Enabled` + section ordering: products/menu đầu, booking/campaigns/social xuống sau, voice/AI FABs giữ nhưng sau menu | FR-B1, B2, B12 | Viewport 360px: menu item đầu tiên visible không cần scroll; switcher 2 tab cùng hiện với tenant hybrid; QR-table deep-link khóa mode; flag OFF không render switcher |
| W1-2 | Sticky category bar cuộn ngang, neo section khi scroll | FR-B3 | Scroll menu → bar stick dưới header; tap category → scroll tới section; không tràn ngang 320px |
| W1-3 | Menu row: ảnh 56px trái, tên+giá 1 dòng, nút **[+] 48px** phải — 1 chạm add với customization mặc định; tap row mở Quick Sheet | FR-B4 | 1 tap [+] → cart +1 + pulse animation (reuse `vananCartPulse`); hit-target ≥48px |
| W1-4 | Quick Sheet bottom-sheet: preset chips size/đường/đá/topping (defaults per Fnb, constant JSON v1) + quick-note chips + live total + nút "Thêm — xx.xxxđ" trong thumb zone. **Chips compose thành note string** — zero schema change | FR-B5 | Sheet mở <200ms; chọn chip cập nhật giá live; Add → note text vào cart item (vd "Size L, ít đường, ít đá") |
| W1-5 | Bottom Order Bar cố định: "🛒 N món · tổng · [ĐẶT ▶]" — hiện khi giỏ >0; ẩn khi CartDrawer mở (không duplicate); reuse `OnCartChanged` state hiện có | FR-B6 | Bar luôn trong viewport khi scroll; tap ĐẶT → `/checkout`; drawer mở → bar ẩn |
| W1-6 | Perf: skeleton menu, lazy ảnh placeholder | FR-B11, NFR-3 | TTI menu ≤2.5s 4G throttled; ảnh không layout-shift |

## 5. TDD plan (failing test trước)

1. **E2E trước (Gate 4):** viết `6_Testing/e2e-tests/takeaway-storefront.spec.ts` với fixture tenant flag ON/OFF — spec FAIL trên main trước implement. Cases:
   - flag ON: viewport 360px menu-visible-no-scroll, [+] 1-tap add, sheet chips compose note vào cart item, bottom bar count/total đúng, ĐẶT navigate checkout
   - flag OFF: layout y hệt production (regression asserts hero + section order cũ)
   - responsive 320/360/430 không tràn ngang
2. **Unit/composition tests:** note-composer function (chips → note string) — `KhachLink` hoặc shared model tests; toggle DTO parse.
3. Implement cho tới khi spec xanh.

## 6. Files dự kiến đụng (đối chiếu master plan CB8 — màu chỉ qua CSS variables)

- `5_WebApps/KhachLink/Pages/Store.razor` + `.razor.css` — branch + ordering (else-branch verbatim)
- `5_WebApps/KhachLink/Components/Takeaway/` — `TakeawayStoreLayout.razor`, `QuickSheet.razor`, `BottomOrderBar.razor`, `TakeawayMenuRow.razor` + css (mới — không đụng component cũ)
- `5_WebApps/KhachLink/Layout/KhachLinkLayout.razor` — chỉ coordination ẩn bar khi drawer mở (tối thiểu)
- `5_WebApps/ShopERP` — migration cột toggle + DTO + admin checkbox
- `6_Testing/e2e-tests/takeaway-storefront.spec.ts` (mới)

**Cấm:** hardcode màu ngoài CSS variables `theme-fnb` (NFR-4); search riêng trong menu (NFR-6 anti-drift); đụng `CartDrawer`/checkout logic.

## 7. RV plan (sau deploy — 5-layer protocol)

- L1 API: storefront config endpoint trả `takeawayMode` đúng theo flag
- L3 Playwright: spec takeaway-storefront PASS chromium + Mobile Chrome
- L4 flow: đặt 1 món end-to-end trên tenant pilot flag ON + regression flag OFF tenant khác
- L5 manual: thao tác 1 tay trên điện thoại thật (O5)

## 8. KPI hook (W6 đo, W1 chỉ instrument)

- Tap count path reorder vs new-order — MeterOnly events khi add-to-cart từ quick path (nếu wiring nhẹ, không bắt buộc wave này)

## 9. Definition of Done

build 0 err · guard-check PASSED · spec xanh cả 2 mode · regression spec cũ PASS · CD SUCCESS · RV L1/L3/L4 PASS trên pilot tenant · project_state cập nhật.
