# TASK CARD SF-W3 — STOREFRONT UI CONSISTENCY (đồng nhất + chuyên nghiệp)

> Status: ✅ DONE + DEPLOYED `1fe6c7ba` + spec-fix `02add9d8` (2026-12-12) — CI `48915722796` SUCCESS · CD `48915722822` SUCCESS · E2E spec PASS trên prod (firefox+webkit 12/12 sau fix wait; chromium/mobile cũng xanh).
> Phạm vi: **KhachLink only** — `Pages/Store.razor`, `Components/{StoreComboSection,VibeShowcase,GoogleMaps,SocialHub}.razor` + scoped CSS. Không đụng Domain/Gateway/ShopERP.
>
> **TDD bắt buộc (như BC2):** viết test SF3-1..SF3-8 (§4) TRƯỚC, xem fail, mới implement markup. Thay đổi CSS-thuần (không render-test được) liệt kê §3 — không cần test.
>
> **Quyết định đã chốt (không tranh luận lại):**
> - Section rỗng → **ẩn hẳn** (pattern `StoreComboSection` `@if (_templates.Count > 0)`), KHÔNG hiện "chưa có…".
> - FAB call: giữ 2 nút (audio+video), unify về accent token; note "1 lượt gọi miễn phí" **chỉ hiện với guest** (`_customerToken is null`); mobile → icon-only.
> - Không sửa data (banner/tên/offerings tiệm tóc là vấn đề seed — ops cleanup riêng).
> - UI Platform: không component HTML/CSS custom mới; chỉ scoped CSS + guard markup.

---

## 1. MỤC TIÊU
Storefront `/store/{slug}` đồng nhất: section rỗng tự ẩn, mọi card cùng ngôn ngữ thiết kế (campaign-card pattern), màu đi qua `--store-accent-*` tokens (không hardcode `#157347`/`#1e3c72`), không render phần tử rỗng (logo placeholder, dòng email rỗng), footer tiếng Việt.

## 2. MARKUP/LOGIC CHANGES (bUnit-test được — SF3-x)
| # | File | Change |
|---|---|---|
| M1 | `Store.razor` L164-173 | Bỏ `hero-logo-placeholder` — không logo thì không render gì |
| M2 | `Store.razor` L322 | `#campaigns` section → ẩn hẳn khi `!_campaignLoading && _campaigns.Count == 0` |
| M3 | `Store.razor` L463 | `#social` section → chỉ render khi `SocialLinksFb` hoặc `SocialLinksTiktok` có giá trị (mirror guard trong `SocialHub.razor` L5) |
| M4 | `Store.razor` L501 | Footer "All rights reserved." → "Đã đăng ký bản quyền" |
| M5 | `Store.razor` L524 | `store-call-fabs-note` bọc `@if (_customerToken is null)` |
| M6 | `GoogleMaps.razor` L44-46 | Guard `IsNullOrWhiteSpace` cho Address/Phone/Email rows |
| M7 | `VibeShowcase.razor` default branch L167-170 + classic branch | `ImageUrl` rỗng → render `vibe-thumb-placeholder` (icon bi-box-seam + nền nhẹ), giữ chiều cao card đều |

## 3. CSS-ONLY CHANGES (không test)
| # | Change |
|---|---|
| C1 | **`StoreComboSection.razor.css` MỚI** — `.combo-grid` (grid auto-fill minmax 240px), `.combo-card` = campaign-card pattern (radius 20px, `box-shadow 0 4px 20px rgba(0,0,0,.08)`, hover `translateY(-4px)`), `.combo-card-cta` = btn-cta accent, `.combo-card-price` to + bold accent |
| C2 | `.store-backdrop` opacity 0.14 → 0.07 + `filter: blur(3px)` — giảm noise sau text |
| C3 | `.section-title` mobile: `text-wrap: balance`, icon 48→40px @ ≤576px; `.hero-title` thêm `text-wrap: balance`, `overflow-wrap: anywhere` |
| C4 | `.store-section` margin-bottom 5rem → 3rem @ ≤576px; `.section-header` margin 3rem → 2rem |
| C5 | `.store-call-fab*` — unify về `var(--store-accent-gradient)`; @ ≤576px icon-only (ẩn `<span>` label, padding tròn); `.store-call-fabs-note` font nhỏ hơn |
| C6 | `chat-cta-card` + `.store-quicklogin-icon` + `.booking-*` — thay `#157347` hardcode bằng `var(--store-accent-color, #157347)` |
| C7 | `VibeShowcase.razor` `<style>` — `.vibe-thumb-placeholder` (height 130px, gradient nhạt, icon muted) + `.product-card .vanan-btn-primary` đổi sang accent var |

## 4. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT
Project: `VanAn.ShopERP.Tests` (đã có `StorePageTakeawayRenderTests` render full `<Store>` qua FakeHttpMessageHandler) + `VanAn.Core.Tests` (VibeShowcase/GoogleMaps tests đã có).

| # | Test | File |
|---|---|---|
| SF3-1 | Store no LogoUrl → markup KHÔNG chứa `hero-logo-placeholder` | StorePageTakeawayRenderTests |
| SF3-2 | `campaign_Section_Enabled:true` + campaigns=[] → KHÔNG chứa `id="campaigns"` | StorePageTakeawayRenderTests |
| SF3-3 | `socialHub_Section_Enabled:true` + shop-config không social links → KHÔNG chứa `id="social"`; có fb link → CHỨA | StorePageTakeawayRenderTests |
| SF3-4 | Footer chứa "Đã đăng ký bản quyền", KHÔNG chứa "All rights reserved" | StorePageTakeawayRenderTests |
| SF3-5 | `voice_Call_Enabled:true` guest → `store-call-fabs-note` present; `customer_token` có → note absent | StorePageTakeawayRenderTests |
| SF3-6 | GoogleMaps ShopConfig Email/Phone null → không chứa `bi-envelope-fill`/`bi-telephone-fill` | GoogleMapsTests |
| SF3-7 | VibeShowcase product `ImageUrl=null` → `.vibe-thumb-placeholder` present | VibeShowcaseTests |
| SF3-8 | VibeShowcase product có ImageUrl → `img.vibe-thumb` present, KHÔNG có placeholder (guard regression) | VibeShowcaseTests |

### 4.1. E2E (Gate 4 — SAU build xanh)
- Spec `6_Testing/e2e-tests/storefront-consistency.spec.ts`: render checks — không có `hero-logo-placeholder`, section rỗng ẩn, combo section styled (`.combo-card` computed `border-radius`), footer text Việt, fabs icon-only @ mobile viewport.

## 5. ACCEPTANCE
- [ ] SF3-1..SF3-8 viết trước + PASS local; build KhachLink + ShopERP.Tests + Core.Tests xanh
- [ ] Tenant không campaign/social/logo → không thấy section/header/placeholder tương ứng
- [ ] Combo section trông như campaign-card (cùng radius/shadow/accent), không còn raw link xanh
- [ ] Mọi màu accent đi qua `--store-accent-*` (không còn `#157347`/`#1e3c72` trong phần đụng tới)
- [ ] Footer tiếng Việt; fabs gọn trên mobile; note chỉ hiện guest
- [ ] E2E spec viết (Gate 4); chạy lại sau deploy
