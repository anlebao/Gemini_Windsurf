# Task I4.5 — Intent Routing: phân luồng nhu cầu → order flow vs booking flow

> Created: 2026-11-29 · Status: **DONE 2026-11-29 — RV 15/15 PASS prod** (`033bbb76` + fix `3c2ba416`) · Master plan §3 row I4 (phần routing tách ra sau quyết định phương án B 2026-11-29) · Phụ thuộc: I3 concierge (shipped) + I4 attribution link (shipped)

## 0. Bối cảnh — vấn đề thật

Thực tế **1 tenant hybrid** bán cả hai loại: hàng hóa qua **order flow** (`FeaturedProducts`/cart/checkout) và dịch vụ qua **booking flow** (`AppointmentOffering` → slot → `Booking`). Card I4 chỉ giải quyết *attribution* (ghi link sau khi action xảy ra) — chưa giải quyết *routing*: làm sao concierge/search biết khách muốn "đặt lịch" hay "mua hàng" để điều hướng đúng flow.

**Key discovery (đã verify trên code):**
- `AppointmentOffering` + `BookingTenantConfig` + `QRChannel` nằm trong **Gateway PG** (`VanAnDbContext` L263-266) → **cross-tenant query được**, giống `FeaturedProducts` — không bị giới hạn per-tenant SQLite như product catalog đầy đủ.
- Booking entry đã có public endpoint: `GET /api/public/booking/entry?tenantId=` → `BookingEntryResponse { Enabled, BookingLink (KL /booking/{QrToken}), QrCodePngBase64 }` (PublicBookingController.cs ~L62-89) — **chip "Đặt lịch" chỉ cần gọi endpoint này, không cần route mới**.
- Concierge `stores[]` hiện chỉ trả `{tenantId, name, slug, address, logoUrl}` — chưa có capability nào.
- `TenantSearchService.GetStoreInfoMapAsync` (batch, no N+1) là chỗ tự nhiên để enrich capability flags.

**Nguyên tắc thiết kế:** classify nhu cầu → chọn catalog → chip điều hướng vào flow có sẵn. **3 tầng, deterministic hết — không dùng LLM để classify** (đúng quyết định I3 deterministic-only; LLM chỉ viết câu trả lời quanh candidates).

---

## 1. Quyết định cần duyệt (6 câu)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q-I4.5-1 | Capability flags thêm vào `TenantStoreDto` hay DTO riêng? | **Thêm fields** `HasBooking`, `HasOfferings` vào `TenantStoreDto` (DTO-only, không đụng Domain — KHÔNG cần Gate 5). `HasProducts` **bỏ** — products sống ở ShopERP SQLite, cross-tenant check không khả thi; featured-count là proxy quá nhiễu. |
| Q-I4.5-2 | Intent classify đặt ở đâu? | **Gateway, deterministic** — `ConversationIntentClassifier` (pure static class, test được 100%) trong `2_Gateway/Services/`. vanan-ai giữ nguyên deterministic-only pipeline. |
| Q-I4.5-3 | Offering search: endpoint mới hay extend cũ? | **Mới**: `GET /api/public/search/offerings?q=` trong `PublicSearchController` (hoặc thêm method vào `PublicBookingController`) — PG query `AppointmentOffering` `IsActive && !NeedsReview` join `BookingTenantConfig.IsEnabled` → `{offeringId, tenantId, tenantSlug, tenantName, displayName, price, durationMinutes}`. Rate-limit chung `concierge-public`/`realtime-public`. |
| Q-I4.5-4 | Tenant-scoped AI biết offerings (widget trong storefront trả lời được "đặt lịch") — làm trong I4.5 không? | **Defer** — đòi hỏi mở rộng retrieval knowledge trong vanan-ai (`ProductKnowledge` → thêm offerings context). Scope riêng, ghép vào I5 hoặc card phụ. I4.5 chỉ routing ở platform level (concierge + search). |
| Q-I4.5-5 | Tab "Dịch vụ" trên unified search UI (`/products`, `/stores`)? | **Defer** — offering search endpoint ship trước (data sẵn), UI tab thêm sau khi thấy usage. Giảm scope creep. |
| Q-I4.5-6 | KPI intent — metering gì? | `concierge.intent` MeterOnly event `{intent: booking\|order\|store\|ambiguous, queryHash}` — đo tỉ lệ demand để quyết định UX-C + có nên đầu tư tầng 2 (tenant AI offerings). |

---

## 2. Scope

### I4.5a — Capability flags (tầng 0)

- `TenantStoreDto` += `bool HasBooking` (`BookingTenantConfigs.Any(t => t.IsEnabled)`) + `bool HasOfferings` (`AppointmentOfferings.Any(o => o.IsActive && !o.NeedsReview)`) — **batch query cho candidate set** trong `GetStoreInfoMapAsync`, 2 PG queries tổng, không N+1.
- Concierge `stores[]` response += `hasBooking`, `hasOfferings`.
- KL `ConciergeHttpService` + Directory `ConciergeService` map fields mới vào `AiStoreCardItem` (+= `HasBooking`).

### I4.5b — Intent classifier (tầng 1)

`2_Gateway/Services/ConversationIntentClassifier.cs` — pure static:

```csharp
public enum ConversationIntent { Store, Order, Booking, Ambiguous }
public static ConversationIntent Classify(string query)
```

- **Booking-signals** (vi): `đặt lịch, hẹn, massage, cắt tóc, spa, đặt bàn, sửa, khám, dọn nhà, gội đầu, nail, làm móng, tư vấn, bảo trì, vệ sinh máy lạnh, phun xăm, xăm, triệt, waxing, tập gym, yoga, thuê, đặt phòng, giặt, may đo`
- **Order-signals** (vi): `mua, giao, ship, đặt đồ ăn, đặt hàng, đặt món, món, trà sữa, cafe, cà phê, bánh, quần áo, giày, thuốc, thực phẩm, menu, giá bao nhiêu, còn hàng`
- Normalize: lowercase + strip dấu (reuse `SearchTextNormalizer` nếu phù hợp).
- Rule: chỉ booking-signal → `Booking`; chỉ order-signal → `Order`; cả hai hoặc không signal → `Ambiguous` (không signal = mặc định `Ambiguous`, KHÔNG silent chọn sai — T-I8).

### I4.5c — Cross-tenant offering search (tầng 2)

- `GET /api/public/search/offerings?q=&limit=10` → PG query: `AppointmentOfferings.Where(o => o.IsActive && !o.NeedsReview && EF.Functions.ILike(o.DisplayName, $"%{q}%") )` join tenant có `BookingTenantConfig.IsEnabled` → project `{offeringId, tenantId, tenantSlug, tenantName, displayName, price, durationMinutes}`.
- Search qua `ITenantSearchService` normalize nếu có sẵn helper; không tự viết fuzzy mới (public search rule).
- Response DTO `PublicOfferingHitDto`.

### I4.5d — Concierge pipeline tích hợp intent

`ConciergeController.PostChat`:

1. `var intent = ConversationIntentClassifier.Classify(query)` → fire `concierge.intent` MeterOnly (hashed query).
2. `Booking`/`Ambiguous` → query `SearchOfferingsAsync` (I4.5c service) → offerings hits → owner tenants boost vào candidates + offerings hiển thị dưới store card (tên dịch vụ + giá khớp query).
3. `Order`/`Ambiguous` → featured-products path hiện tại.
4. `stores[]` items += `hasBooking` flag; offerings hits trả group riêng `offerings[]` trong response (shape: `{offeringId, tenantSlug, displayName, price, durationMinutes}`).

### I4.5e — Dual-flow chips trên cards

- **`AiStoreCardItem`** (widget) += `HasBooking` + `BookingEntryUrl`? → render chip "📅 Đặt lịch" cạnh "Chat AI"/"Nhắn shop". Chip gọi `GET /api/public/booking/entry?tenantId=` → `BookingLink` → navigate (KL internal hoặc `StoreLinkBaseUrl` cross-domain Directory→KL). **Fail-open**: entry `Enabled=false` → ẩn chip.
- Concierge `offerings[]` group → click → `entry` endpoint → booking flow với `?offering=` preselect nếu booking flow hỗ trợ param (check BookingOffering page — nếu không có thì link thẳng catalog tenant).
- **Defer**: chips trên `/stores` listing + `/products` cards (v1 chỉ concierge widget — surface có LLM context; listing tabs là I4.5-Q5 defer).

### I4.5f — Tests + build + deploy + RV

- `ConversationIntentClassifierTests` — keyword matrix vi (booking/order/ambiguous/store, dấu/không dấu, mixed).
- `OfferingsSearchTests` — PG query shape (tenant-disabled excluded, NeedsReview excluded, empty-q → 400).
- `ConciergeIntentTests` — booking-intent query → offerings[] populated + hasBooking flag; order-intent → products path unchanged; ambiguous → cả hai.
- RV script `intent-routing-i45-rv.mjs`: query "đặt lịch massage" → offerings[] + hasBooking; "mua trà sữa" → order path; capabilities trên stores[] đúng với tenant thật.

---

## 3. OUT of scope (ghi rõ)

- Tenant-scoped AI offerings knowledge (Q-I4.5-4) — defer → **ghi đề vào task card I5** (community/retrieval extension context).
- "Dịch vụ" tab unified search UI (Q-I4.5-5) — defer → **ghi đề vào task card I5**.
- LLM-based intent classify — vẫn deterministic-only.
- Order-attribution link vào conversation (`actionType=order` trong I4 allowlist mở sau).
- Staff-side action creation.
- Thay đổi booking flow bên trong (add-ons, reschedule…).

## 4. Threat-model / KPI mapping

- **T-I8** (sanitize): keyword lists + offerings data public — không lộ internal fields; `NeedsReview` offerings ẩn.
- **T-I12**: Directory host vẫn không resolve tenant — chips cross-domain qua `StoreLinkBaseUrl` (pattern I3).
- **T-I7**: offering search + entry endpoint nằm trong `concierge-public`/`realtime-public` rate-limit hiện có.
- **KPI**: `concierge.intent` — input cho UX-C gate; I4 `conversation.action` đã đo conversion thật.

## 5. Acceptance criteria

- [ ] `TenantStoreDto` + concierge `stores[]` có `hasBooking`/`hasOfferings` đúng với tenant thật trên prod
- [ ] Classifier unit tests: booking-signal → Booking, order-signal → Order, mixed/none → Ambiguous
- [ ] `GET /api/public/search/offerings?q=massage` trả offerings cross-tenant (chỉ tenant booking-enabled)
- [ ] Concierge query booking-intent → `offerings[]` + `hasBooking` trong stores[]
- [ ] Chip "Đặt lịch" trên concierge store card → booking flow qua entry endpoint (fail-open khi disabled)
- [ ] `concierge.intent` MeterOnly event logged (hashed query)
- [ ] RV script PASS trên api2.khachvip.online
