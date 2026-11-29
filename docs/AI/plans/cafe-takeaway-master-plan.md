# MASTER PLAN — Cafe Take-Away: Fast-Track Execution
## SRS: `docs/specs/SRS_Cafe_Takeaway_Layout_v1.0.md` · Decisions D1–D11 APPROVED 2026-11-29

- **Created:** 2026-11-29 · **Status:** APPROVED 2026-11-29 — Full SRS scope (A) · pilot Vạn An Cafe (HKD Group 1)
- **Chiến lược:** vừa nhanh vừa không bỏ sót — **tối đa tái dùng code có sẵn, tối thiểu domain/schema change, mọi requirement có coverage trace**
- **Workflow:** mỗi wave chạy theo `newfeaturebuild.md` ANALYZE→IMPLEMENT; Gate 4 (E2E cho mọi layout change); RV 5-layer sau mỗi deploy

---

## 1. Phát hiện đối chiếu codebase — thay đổi chiến lược

| # | Phát hiện (verified) | Evidence | Hệ quả execution |
|---|---|---|---|
| CB1 | **Kitchen Display ĐÃ là lane-board realtime SignalR**: columns confirmed/preparing, card có món + `CustomerNotes` + voice-note display + TTS "Đọc đơn" + actions | `5_WebApps/ShopERP/Components/Pages/Kitchen/Display.razor` L51-120 | FR-S1/S2/S4 là **adapt**, không build mới → seller wave rẻ hơn SRS ước lượng ~40% |
| CB2 | **`OrderStatusHistory` tồn tại CẢ PG lẫn ShopERP SQLite** — ghi ở scope thực thi transition | `1_Shared/Domain.cs` L2768, L2873 | Aging (FR-S5), ETA accuracy KPI, pickup wait time — query trực tiếp, không cần instrumentation mới |
| CB3 | **`Order.SourceType` đã có** (null = mọi nguồn; "booking"…) | `Domain.cs` L2780 | FR-S8 badge nguồn đơn (POS/online) gần như free — chỉ render |
| CB4 | **Không có khái niệm pickup trong domain** — không PickupCode/PickupSlot | grep `1_Shared/Domain.cs` | D1 đã chốt đúng: mã lấy đồ + slot ở **application layer** — né domain-gate hoàn toàn |
| CB5 | Checkout là multi-step có nhánh charity/payment (C2/C3) — fragile | `KhachLink/Pages/Checkout.razor` L500-542, L786-892 | FR-B8 phải **additive fast-path**, tuyệt đối không refactor flow hiện có |
| CB6 | OrderTracking: order status = **polling**, shipper GPS = SignalR | `OrderTracking.razor` L299-334 | Pickup Ticket tái dùng polling pattern — không cần realtime infra mới phía buyer |
| CB7 | Voice note đã hiển thị trên kitchen card (`kitchen-card__notes`, `voice-note-display`) | Kitchen Display L77-96 | Memory banner (FR-PM3) chỉ thêm 1 block cùng pattern — không phát minh UI mới |
| CB8 | Store.razor đã có theme CSS variables per vertical (Fnb nâu cafe) + vertical label presets | `Store.razor` L1015-1038 | Màu sắc hài hòa = ăn theo CSS variables, không hardcode (NFR-4) |
| CB9 | Order fan-out NATS routed `vanan.cloud.order.created.{shopInstanceId}` đã production | `OrderSyncSubscriber.cs` L50-73 | Board realtime path phía seller đã có — không build |
| CB10 | `CustomerContextController` query pattern customer-by-token-or-device proven production | ShopERP Controllers | FR-PM1 copy pattern — không thiết kế auth mới |

**Kết luận chiến lược:** không có bất kỳ blocker hạ tầng nào. Rủi ro chính là **UI regression trên surface đang chạy production** (Store.razor, Checkout, Kitchen Display) — vì vậy mọi thay đổi phải gated bằng per-tenant flag và có E2E cover cả 2 mode (takeaway ON/OFF).

---

## 2. Nguyên tắc execution (fast + không sót)

1. **Flag-gated everything:** `Takeaway_Mode_Enabled` per-tenant (pattern `ShopFeatureSettingsDto` hiện có). Tenant không bật → pixel-identical với hiện tại. Đây là bảo hiểm cho phép merge sớm, deploy thường xuyên.
2. **Composition, không fork:** cùng `Store.razor`/`Checkout.razor`/Kitchen Display — thêm mode branch và component mới trong UI.Platform/KhachLink, không copy page.
3. **Chips compose note string:** size/đường/đá/topping chip → nối thành `Notes`/`CustomerNotes` text sẵn có. **Zero schema change** cho v1. Structured modifiers là v2 (không block).
4. **Mã lấy đồ app-layer:** counter per-tenant per-day phát sinh trong ShopERP `OrderSyncSubscriber`/order-create path (D1) — đọc được bằng miệng, reset mỗi ngày, không đụng Order identity.
5. **Mỗi FR có 3 thứ trong matrix:** file đụng + test layer + RV check — không có FR nào "treo".
6. **Deploy nhỏ, RV theo 5-layer protocol sau mỗi wave.**

---

## 3. Wave plan

### W0 — Foundation & spike (0.5 tuần)

| Task | Nội dung | Files |
|---|---|---|
| W0-1 | Thêm toggle `Takeaway_Mode_Enabled` vào ShopFeatureSettings (migration SQLite + DTO + admin checkbox) | `ShopERP` settings + migration |
| W0-2 | Spike: mode-branch pattern trong `Store.razor` (1 component demo — compact header) chứng minh composition không bể layout hiện tại | `Store.razor` + css |
| W0-3 | E2E harness: spec skeleton `takeaway-*.spec.ts` với fixture tenant flag ON/OFF | `6_Testing/e2e-tests/` |

**Gate:** tenant flag OFF render đúng như production (visual regression). Không merge nếu spike phá vỡ composition.

### W1 — Buyer fast path (2–2.5 tuần) — FR-B1..B6, B11, B12

| Task | Nội dung | FR | Files chính |
|---|---|---|---|
| W1-1 | Compact header ≤140px + mode switcher Mang đi/Tại bàn (ẩn Tại bàn nếu `QR_TableNumber` off) + reorder section ordering: menu trước, booking/campaign/social xuống sau | FR-B1, B2, B12 | `Store.razor`, `Store.razor.css` |
| W1-2 | Sticky category bar cuộn ngang neo section | FR-B3 | Store.razor + css |
| W1-3 | Menu row 1-chạm-add (nút [+] 48px, default customization) + Quick Sheet bottom-sheet (preset chips JSON per-vertical, live price, thumb zone) — chips compose note string | FR-B4, B5 | component `QuickSheet` (UI.Platform hoặc KhachLink), Store.razor |
| W1-4 | Bottom Order Bar cố định (count + total + CTA) — hiện khi giỏ >0; hài hòa với CartDrawer global hiện có (không duplicate nút mở drawer) | FR-B6 | Store page + `KhachLinkLayout` coordination |
| W1-5 | Menu skeleton/perf: lazy ảnh, placeholder, time-to-interactive | FR-B11, NFR-3 | Store.razor |
| W1-6 | E2E: menu-trong-viewport-đầu, 1-chạm-add, quick sheet apply, bottom bar, mode OFF regression | Gate 4 | `6_Testing/e2e-tests/takeaway-storefront.spec.ts` |

**Theme rule:** mọi màu qua CSS variables `theme-fnb` (CB8). Chip/khung/nút dùng UI Platform components (hard stop).

### W2 — Seller Takeaway Board (1.5 tuần — giảm từ 2–3 nhờ CB1) — FR-S1..S6, S10

| Task | Nội dung | FR | Files chính |
|---|---|---|---|
| W2-1 | View mode `takeaway` cho Kitchen Display — **unified board (D5 revised)**: 3 lane theo trạng thái chứa đồng thời mang đi + tại bàn + POS, loại đơn là badge trên card; tenant hybrid không chuyển qua lại; nhà hàng thuần giữ kitchen view | FR-S1, D5 | `Kitchen/Display.razor` + css |
| W2-2 | Card takeaway: mã lấy đồ lớn + tên + aging badge + 1-chạm action (Nhận→confirmed/preparing, Xong→ready, Đã giao→completed) — reuse actions hiện có, không workflow mới | FR-S2 | Kitchen Display |
| W2-3 | Prep-time quick select [5/10/15] khi nhận đơn → lưu app-layer (ghi chú nội bộ order hoặc setting map), ETA surface qua API | FR-S3 | Kitchen Display + service |
| W2-4 | Âm thanh đơn mới: reuse TTS/voice infra đã có trên kitchen card; badge count tab mobile portrait | FR-S4 | Kitchen Display |
| W2-5 | Aging viền vàng/đỏ quá prep-time ×1/×2 — data từ `OrderStatusHistory` (CB2) | FR-S5 | Kitchen Display + query service |
| W2-6 | Đối chiếu lấy đồ: nhập mã A04 → focus card → Đã giao | FR-S6 | Kitchen Display |
| W2-7 | Reconnect indicator SignalR + badge nguồn đơn POS/online (CB3) | FR-S10, S8 | Kitchen Display |
| W2-8 | E2E + unit: transitions đúng status machine hiện có; regression kitchen view nhà hàng | Gate 4 | tests |

**Không đụng:** `OrderWorkflowService` transition rules — board chỉ gọi API status update hiện có.

### W3 — Pickup Ticket + Reorder + Checkout fast path (1.5–2 tuần) — FR-B7..B10 + D1

| Task | Nội dung | FR | Files chính |
|---|---|---|---|
| W3-1 | Mã lấy đồ per-tenant per-day trong order-create/sync path (app layer, D1) + expose qua customerorders API | D1 | `OrderSyncSubscriber`/order create + DTO |
| W3-2 | Pickup Ticket page: mã 72px+, timeline 4 node (pending/confirmed/preparing/ready), polling reuse OrderTracking pattern (CB6), QR đối chiếu, nút nhắn/gọi shop reuse RealtimeChat/voice | FR-B9 | page mới hoặc mode của `OrderTracking.razor` |
| W3-3 | Reorder card "Đặt lại như cũ": 1 chạm re-add items + note gần nhất vào giỏ (khách có đơn completed ≤30 ngày) | FR-B7, PM4 | Store.razor + service |
| W3-4 | Checkout fast-path additive: pickup slots (Ngay/15/30/hẹn giờ — D2), tên prefill optional (D4), payment mặc định tiền mặt/QR khi lấy (D3); charity/payment branch hiện có **nguyên vẹn** (CB5) | FR-B8 | `Checkout.razor` — additive branch only |
| W3-5 | Push khi ready → deep link Pickup Ticket (reuse push order-status đã ship) | FR-B10 | `PushNotificationService` payload/actionUrl |
| W3-6 | E2E: vé realtime-ish polling, reorder 1-chạm, checkout slots, OFF-mode regression | Gate 4 | e2e |

### W4 — Preference Memory (1–1.5 tuần) — FR-PM1..PM6, D8–D10

| Task | Nội dung | FR | Files chính |
|---|---|---|---|
| W4-1 | `GET /api/customer-preferences/me?tenantId=` (ShopERP, pattern CB10): per-product note mới nhất + số đơn + last-visit; query `CustomerId OR CustomerDeviceId`; fail-open | FR-PM1, PM5 | controller + service + cache (pattern `CustomerRecommendationService`) |
| W4-2 | Confidence rule D8: note rỗng không xoá memory; mờ sau 2 đơn liên tiếp không-note | D8 | service |
| W4-3 | Buyer: memory chip trong Quick Sheet + toast cảm xúc 1 lần/phiên (D10) | FR-PM2, D10 | QuickSheet component |
| W4-4 | Seller: banner "khách quen + preference lần trước" trên board card (pattern notes block CB7) + nút confirm copy note vào đơn hiện tại — **không bắt buộc** (D9) | FR-PM3, D9 | Kitchen Display takeaway mode |
| W4-5 | Privacy test: cross-tenant không lộ memory; guest không lộ PII | FR-PM6 | unit + integration tests |
| W4-6 | KPI events memory-hit/confirm (MeterOnly pattern) | FR-PM8 | metering calls |

### W5 — Polish (1–1.5 tuần) — FR-S7, S9, FR-B11 hoàn thiện

- Rush-hour mode toggle: compact density, âm thanh lặp, ETA auto-pad per-tenant config default +5ph khi queue >5 (D7)
- In bill kèm mã lấy đồ (`Orders/PrintBill.razor`)
- Accessibility pass AA (NFR-5), desktop responsive pass (NFR-2)
- POS unify badge hoàn thiện (FR-S8 residual)

### W6 — KPI & pilot gate (liên tục, song song W3+)

- KPI queries từ `OrderStatusHistory` (CB2): confirm latency, ETA accuracy, pickup wait — không cần instrumentation mới cho phần này
- KPI cần analytics events mới: tap-to-order time, reorder usage, memory-hit rate — MeterOnly pattern như I1–I4, dashboard SQL
- **Re-open gates:** D11 (subdomain hub) theo reorder-rate ≥25%/30 ngày; FR-PM7 structured preference v2 theo adoption memory; capacity-per-slot (D2) theo queue data

---

## 4. Coverage matrix — mọi requirement đều có chủ

| Req | Wave | Files | Unit/Integration | E2E | RV layer |
|---|---|---|---|---|---|
| FR-B1 compact header/mode switcher | W1-1 | Store.razor+css | — | takeaway-storefront.spec | L3 Playwright + L4 flow |
| FR-B2 mode switcher ẩn Tại bàn | W1-1 | Store.razor | component test | ✓ | L3 |
| FR-B3 sticky category bar | W1-2 | Store.razor | — | ✓ scroll neo | L3 |
| FR-B4/B5 quick sheet + 1-chạm-add | W1-3 | QuickSheet comp | bUnit/composition | ✓ | L3+L4 |
| FR-B6 bottom order bar | W1-4 | Store+Layout | — | ✓ | L3 |
| FR-B7 reorder 1-chạm | W3-3 | Store+service | service tests | ✓ | L4 |
| FR-B8 checkout slots additive | W3-4 | Checkout.razor | regression charity/free-cart tests hiện có phải PASS | ✓ | L4 |
| FR-B9 pickup ticket | W3-2 | OrderTracking mode | polling parse tests | ✓ | L3+L4 |
| FR-B10 push ready deep-link | W3-5 | PushNotificationService | PushNotificationFanOutTests + payload | — | L1 API + L4 |
| FR-B11 perf/skeleton | W1-5 | Store | — | timing assert | L3 |
| FR-B12 voice/AI sau menu | W1-1 | Store.razor | — | ordering assert | L3 |
| FR-S1/S2 board lanes + 1-chạm | W2-1/2 | Kitchen Display | transition mapping tests | ✓ | L4 |
| FR-S3 prep-time ETA | W2-3 | service+Display | unit | ✓ | L1 |
| FR-S4 âm thanh đơn mới | W2-4 | Display reuse TTS | — | manual RV | L5 |
| FR-S5 aging | W2-5 | query OrderStatusHistory | unit | ✓ | L1 |
| FR-S6 đối chiếu mã | W2-6 | Display | unit | ✓ | L4 |
| FR-S7 rush-hour | W5 | Display | unit | ✓ | L3 |
| FR-S8 badge nguồn | W2-7 | render SourceType | unit | ✓ | L3 |
| FR-S9 print mã | W5 | PrintBill | snapshot | — | L5 |
| FR-S10 reconnect | W2-7 | Display | — | chaos manual | L5 |
| FR-PM1..PM6 memory | W4 | controller/service/UI | unit+integration privacy | ✓ | L1+L4 |
| NFR-1 hit-target/1 tay | W1+W2 | css | — | viewport 320/360/430 | L3 |
| NFR-4 theme variables | mọi wave | css | visual check | ✓ | L3 |
| NFR-6 search anti-drift | — | không search riêng trong menu | — | — | review-only |
| D1 mã lấy đồ | W3-1 | order create/sync | unit counter reset/day, race | ✓ | L1 |

**Không-sót audit:** 12/12 FR-B · 10/10 FR-S · 8/8 FR-PM (PM7 v2 gated W6) · 6/6 NFR · 11/11 Decisions đều có wave + test + RV layer. Không FR nào treo.

---

## 5. Rủi ro & giảm thiểu

| Rủi ro | Xác suất | Giảm thiểu |
|---|---|---|
| Regression Store.razor/Checkout đang production | Cao | Flag OFF = pixel-identical; regression tests hiện có phải pass trước merge; deploy canary 1 tenant pilot |
| Checkout charity/free-cart nhánh bị fast-path phá (CB5) | Trung | Additive-only rule; chạy lại toàn bộ checkout test suite hiện có mỗi PR chạm file |
| Kitchen Display mode takeaway làm chậm nhà hàng hiện tại | Thấp | View-mode opt-in (D5); kitchen view default không đổi |
| WASM payload tăng (QuickSheet/ticket components) | Trung | Lazy load component theo mode; đo TTI trong E2E |
| Memory privacy cross-tenant | Thấp | Test FR-PM5 bắt buộc; query luôn scoped tenant |
| Mã lấy đồ race khi 2 đơn đồng thời | Trung | Counter atomic trong sync path; unit test concurrency |
| Scope creep sang capacity-slot/structured-prefs | Trung | Gated W6 — chỉ re-open bằng KPI data |

## 6. Effort tổng & thứ tự giá trị

| Wave | Effort | Giá trị user |
|---|---|---|
| W0 | 0.5 tuần | nền an toàn |
| W1 | 2–2.5 tuần | **buyer cảm nhận ngay** — O1/O2 |
| W2 | 1.5 tuần (nhờ CB1) | **seller cảm nhận ngay** — O3/O4 |
| W3 | 1.5–2 tuần | pickup trọn vẹn — J1/J2/J3 |
| W4 | 1–1.5 tuần | retention đột phá — "quán nhớ mình" |
| W5 | 1–1.5 tuần | polish/AA |
| **Tổng** | **~8–10 tuần** (1 dev) | SRS estimate 7–11 tuần — khớp, nhưng W2 rẻ hơn nhờ tái dùng |

Có thể rút ngắn wall-clock nếu W1 ∥ W2 (2 dev — buyer/seller độc lập file). Không khuyến nghị parallel W3/W4 vì cùng chạm Store/Checkout.

## 7. Điều kiện start

1. Anh duyệt plan này (mode ANALYZE → IMPLEMENT per wave).
2. Chọn **1 tenant cafe pilot thật** để canary flag ON — không có pilot thật thì W1 vẫn build được nhưng RV L5 thiếu nghĩa.
3. I4 deploy status không block bất kỳ wave nào (chỉ ảnh hưởng đo funnel ở W6).
