# SRS — Cafe Take-Away: Layout UI Tối Ưu Tốc Độ Cho Người Mua & Người Bán
## KhachLink storefront (buyer) · ShopERP takeaway queue (seller)

- **Version:** 1.0 (DRAFT — for review)
- **Date:** 2026-11-29
- **Status:** PROPOSED
- **Scope:** Layout/UX cho mô hình **cafe take-away** (mua mang đi, không phục vụ tại bàn là chính) — trang storefront KhachLink + màn hình vận hành ShopERP
- **Nền tảng tham chiếu:** `docs/AI/tasks/adaptive_industry/adaptive_industry_experience_assessment.md` (pilot F&B được đề xuất), `docs/specs/SRS_EntryPoints_Retention_Upgrade_v1.0.md`
- **Out of scope:** Domain model mới, accounting, delivery/shipper flow, hotel/tourism/education verticals

---

## 1. Bối cảnh & Mục tiêu

### 1.1 Đặc thù cafe take-away

Cafe mang đi khác nhà hàng/spa ở 3 điểm quyết định layout:

| Đặc điểm | Hệ quả UI |
|---|---|
| Quyết định mua trong **30–90 giây**, thường xuyên lặp lại (món quen) | Tốc độ đặt lại (reorder) quan trọng hơn khám phá; hero/ảnh nền lớn là **lãng phí** |
| Người mua đứng chờ hoặc đang di chuyển — một tay cầm điện thoại | Hit-target lớn, thao tác 1 tay, vùng ngón cái (thumb zone), trạng thái đơn phải **nhìn-1-cái-là-hiểu** |
| Người bán thường **1–2 nhân viên vừa pha chế vừa nhận đơn** giờ cao điểm | Màn hình vận hành: nhìn từ xa, xác nhận 1 chạm, không popup lồng nhau, âm thanh báo đơn mới |

### 1.2 Mục tiêu đo được

| ID | Mục tiêu | Chỉ số |
|---|---|---|
| O1 | Người mua đặt xong 1 ly cà phê quen thuộc | **≤ 3 chạm / ≤ 10 giây** (reorder) |
| O2 | Người mua đặt món mới từ lúc mở trang | **≤ 60 giây** đến xác nhận đơn |
| O3 | Người bán xác nhận đơn mới | **1 chạm** (không mở detail, không popup) |
| O4 | Người bán nắm tình trạng quầy | Nhìn từ **2 mét** vẫn đọc được số đơn chờ/đang pha/sẵn sàng |
| O5 | Không bể layout mobile | 320–430px, thao tác 1 tay |

### 1.3 Non-goals

- Không rebuild CartDrawer / Checkout / OrderTracking — chỉ tổ chức lại layout và bổ sung flow take-away.
- Không động vào Domain layer; mọi nhu cầu dữ liệu mới (nếu có) liệt kê ở §10 để Tech Lead duyệt.
- Không làm flow shipper/delivery; cafe take-away mặc định **khách tự đến lấy** (pickup).

---

## 2. Findings — hiện trạng có evidence trong codebase

### 2.1 Phía người mua (KhachLink `/store/{slug}` — `5_WebApps/KhachLink/Pages/Store.razor`)

| # | Finding | Evidence | Ảnh hưởng take-away |
|---|---|---|---|
| F1 | Hero chiếm **60vh mobile** (`min-height: 60vh` line 1138) với banner/backdrop lớn | `Store.razor` L650-667, L1138 | Người mua phải cuộn gần 1 màn hình mới thấy menu — vi phạm O2 |
| F2 | Sections xếp dọc: booking → campaigns → products → location → shop-chat → social | `Store.razor` L244-448 | Menu (products) nằm sau booking+campaigns; take-away không cần booking |
| F3 | Giỏ hàng là floating drawer global, không có bottom bar tổng tiền + CTA "Đặt ngay" cố định trong viewport | `CartDrawer` in `KhachLinkLayout` | Thiếu affordance "đang có X món — đặt ngay" — mất conversion |
| F4 | Đã có theme/vertical system: `theme-@GetThemeClass()`, `StorefrontVertical.Fnb` labels/chips | `Store.razor` L141, `StorefrontLabelPresets` | Nền tảng để áp layout take-away theo vertical **mà không fork UI** |
| F5 | Order status đã có đủ chuỗi `pending → confirmed → preparing → ready → completed/cancelled` | `1_Shared/Domain.cs` L609-615 | Status "ready" khớp hoàn hảo "đồ đã xong — mời đến lấy"; **không cần status mới** |
| F6 | Đã có `QR_TableNumber_Enabled` (đặt món theo bàn) — nhưng take-away cần **pickup**, chưa có khái niệm mã lấy đồ/giờ lấy | ShopFeatureSettings | Cần flow pickup riêng, không dùng số bàn |
| F7 | Voice call FAB + AI chat chips đã có trên storefront | `Store.razor` L496-507, L381-383 | Giữ nguyên, nhưng hạ xuống sau menu trong thứ tự ưu tiên |
| F8 | OrderTracking page đã có (`/order-tracking/{id}`) + push notification order status | `OrderTracking.razor`, `PushNotificationService` | Chỉ cần redesign hiển thị theo kiểu "pickup ticket" |

### 2.2 Phía người bán (ShopERP)

| # | Finding | Evidence | Ảnh hưởng take-away |
|---|---|---|---|
| F9 | Đã có `Kitchen/Display.razor`, `Orders/Index.razor`, `Orders/Detail.razor`, `POS/Create.razor` | `5_WebApps/ShopERP/Components/Pages/` | Kitchen display thiên về bếp nhà hàng; chưa có board take-away tối ưu 1-chạm |
| F10 | Order fan-out realtime đã có (NATS + SignalR `TrackingHub`/`MessagingHub`, push order status) | `docker-compose`, `PushNotificationService` | Nền realtime sẵn — chỉ cần UI board subscribe |
| F11 | I4.5 (worktree): capability flags `HasBooking/HasOfferings/HasProducts` + dual-flow chips | `TenantSearchService`, `ConciergeController` diff | Take-away cần thêm capability tương tự: `HasTakeaway`/`PickupEnabled` |
| F12 | ShopInbox (`/community/messages`) + bell notification đã có | ShopERP pages | Khách nhắn "tôi đến sau 10 phút" đã có kênh — không rebuild |

**Kết luận findings:** nền realtime/order/status/theme **đã đủ**; thiếu hoàn toàn ở tầng **layout composition + flow pickup**. Đây là bài toán UI/UX composition, không phải backend mới — phù hợp hướng "Industry Capability Manifest" trong assessment.

---

## 3. Personas & Journeys trọng yếu

### 3.1 Personas

- **P1 — Khách quen (60% traffic mục tiêu):** văn phòng gần quán, mua 1–2 món cố định mỗi sáng, điện thoại 1 tay, vội.
- **P2 — Khách lạ/vãng lai:** quét QR tại quầy hoặc tìm trên Directory, muốn xem menu + giá nhanh.
- **P3 — Chủ/nhân viên quán:** 1–2 người, vừa pha chế vừa bấm máy, màn hình đặt tại quầy (tablet hoặc điện thoại cắm sạc).

### 3.2 Journeys

**J1 — Reorder khách quen (critical):** mở link quán → thấy "Đặt lại như cũ" → chạm 1 → xác nhận → nhận mã lấy đồ. Mục tiêu ≤ 10 giây.

**J2 — Đặt trước khi đến (pre-order pickup):** từ nhà/xe → chọn món → chọn "Lấy sau 15 phút" → thanh toán/cọc → đến quán đúng lúc đồ vừa xong.

**J3 — Khách tại quầy (walk-in QR):** quét QR tại quầy → menu hiện ngay (không hero) → chọn → trả tiền mặt/QR → ngồi chờ nhìn màn hình số thứ tự hoặc nhìn điện thoại.

**J4 — Nhân viên giờ cao điểm:** 5 đơn chờ dồn — nhìn board, chạm "Nhận" từng đơn, đơn nào xong chạm "Xong", khách đến chạm "Đã giao". Không bao giờ mở trang detail.

**J5 — Khách hỏi thêm:** nhắn shop "ít đường giúp em" qua thread đơn hàng (đã có conversation per-order).

---

## 4. Layout đề xuất — PHÍA NGƯỜI MUA

### 4.1 Nguyên tắc

1. **Menu trong viewport đầu tiên** — không hero 60vh; header compact ≤ 140px.
2. **Mọi thao tác chính trong thumb zone** (1/3 dưới màn hình).
3. **Một màn hình = một quyết định** — chọn món / tuỳ chọn / xác nhận / chờ lấy.
4. **Trạng thái đơn = ticket nhìn xa được** — mã lấy đồ cỡ chữ lớn nhất trang.
5. Mặc định mode **"Mang đi"**; mode "Tại bàn" chỉ hiện khi tenant bật `QR_TableNumber`.

### 4.2 Wireframe — trang Store (take-away mode)

```
┌─────────────────────────────┐
│ ☕ TRÀNG AN COFFEE    [♥][⋮]│ ← compact header ≤120px:
│  Mở cửa · 300m · ★4.8       │   tên + trạng thái mở cửa
│ ┌───────────┬─────────────┐ │   + khoảng cách — KHÔNG banner 60vh
│ │ 🥡 MANG ĐI│  TẠI BÀN ▾  │ │ ← mode switcher (default: Mang đi)
│ └───────────┴─────────────┘ │
├─────────────────────────────┤
│ 🔁 Đặt lại như cũ:          │ ← QUICK ZONE (chỉ P1 khách quen —
│ ☕ Bạc xỉu ít đường · 25k   │   ẩn hoàn toàn với khách lạ)
│ [  Đặt ngay — 25.000đ  ]    │   1 chạm = reorder (J1)
├─────────────────────────────┤
│ Cà phê│Trà sữa│Đá xay│Ăn nhẹ│ ← sticky category bar (cuộn ngang,
│═══════│       │      │      │   giữ khi scroll — thay deep-scroll)
├─────────────────────────────┤
│ ┌─────┐ Cà phê muối    25k  │ ← menu rows: ảnh nhỏ 56px trái,
│ │ img │ Bán chạy · ★        │   tên+giá 1 dòng, nút [+] lớn 48px
│ └─────┘              [ + ]  │   phải — 1 chạm thêm nhanh mặc định
│ ┌─────┐ Bạc xỉu        22k  │
│ │ img │                     │   Chạm vào row → quick sheet (§4.3)
│ └─────┘              [ + ]  │
│            ⋮                │
├─────────────────────────────┤
│ 🛒 2 món · 47.000đ  [ĐẶT ▶]│ ← BOTTOM ORDER BAR cố định
└─────────────────────────────┘   (luôn trong viewport khi giỏ > 0)
```

**Khác biệt then chốt vs hiện trạng:** hero 60vh → header 120px; products section nhảy lên đầu; booking/campaigns/social chuyển xuống tab phụ hoặc footer; bottom bar thay cho floating drawer mờ.

### 4.3 Quick Sheet — tuỳ chọn món (bottom sheet, không full-page)

```
┌─────────────────────────────┐
│        BẠC XỈU          ✕   │
│ ┌─────────────────────────┐ │
│ │ Size:  [M]  [L +5k]     │ │ ← preset chips 1 chạm, default
│ │ Đường: [Ít] [Vừa] [Nhiều]│   đã chọn sẵn (ít chạm nhất)
│ │ Đá:    [Ít đá] [Vừa]    │ │
│ │ Topping: + Trân châu 8k │ │
│ └─────────────────────────┘ │
│ Ghi chú nhanh: [Ít ngọt][Không đá]│ ← quick-note chips,
│                                     │   không bắt gõ phím
│ [  Thêm — 30.000đ         ] 48px  │ ← thumb zone, tổng tiền live
└─────────────────────────────┘
```

### 4.4 Checkout take-away — 1 màn hình duy nhất

```
┌─────────────────────────────┐
│ XÁC NHẬN ĐƠN — MANG ĐI      │
│ 2 món · 47.000đ             │
│                             │
│ ⏰ Lấy lúc:                 │
│ [Ngay ▾][15ph][30ph][Hẹn giờ]│ ← pickup time slots (J2)
│                             │
│ 📛 Tên gọi đơn: [Lan      ] │ ← 1 input duy nhất, prefill
│                             │   từ profile/lần trước
│ 💵 [Tiền mặt] [QR chuyển khoản]│
│                             │
│ [   ĐẶT ĐƠN — 47.000đ   ]   │
└─────────────────────────────┘
```

Không bước charity survey, không multi-step wizard trong flow take-away nhanh (các bước mở rộng xếp sau nút "Thêm tuỳ chọn" collapse).

### 4.5 Pickup Ticket — trạng thái đơn sau khi đặt

```
┌─────────────────────────────┐
│      MÃ LẤY ĐỒ              │
│         A 0 4               │ ← font 72–96px, mono, đọc từ xa
│       (Lan — 2 món)         │
│                             │
│ ●━━━━━●━━━━━○━━━━━○         │ ← timeline 4 node map đúng
│ Nhận  Xác  Pha   Sẵn        │   OrderStatus hiện có:
│ đơn   nhận chế   sàng       │   pending/confirmed/preparing/ready
│                             │
│ ⏱ Dự kiến xong: 7:45        │
│ [ Nhắn shop ] [ Gọi quán ]  │ ← tái dùng RealtimeChat/voice FAB
│                             │
│ ┌─ Quét/đưa mã này khi lấy ─┐│
│ │      ▓▓▓ QR ▓▓▓          ││ ← QR chứa mã đơn (staff quét
│ └──────────────────────────┘│   hoặc đối chiếu A04)
└─────────────────────────────┘
```

Realtime update qua SignalR `TrackingHub` hiện có; push notification khi chuyển `ready` (push order-status đã ship). **Không cần status mới** — `ready` chính là "sẵn sàng lấy".

---

## 5. Layout đề xuất — PHÍA NGƯỜI BÁN (Takeaway Queue Board)

### 5.1 Nguyên tắc

1. **Board, không phải list** — mỗi đơn là 1 card lớn, xếp 3 lane theo trạng thái.
2. **1 chạm = 1 hành động** trên chính card; không detail page trong giờ cao điểm.
3. Đọc được từ 2m: mã đơn + tên khách cỡ lớn, màu lane theo trạng thái.
4. Âm thanh + rung khi đơn mới (đã có nền realtime).
5. Aging: card đổi màu viền khi quá SLA pha chế.

### 5.2 Wireframe — tablet ngang tại quầy

```
┌──────────────────────────────────────────────────────────┐
│ 🔴 MỚI (2)      │ 🟠 ĐANG PHA (3)      │ 🟢 SẴN SÀNG (1) │
│                 │                      │                 │
│ ┌─────────────┐ │ ┌─────────────┐      │ ┌─────────────┐ │
│ │🥡 A05 · Lan │ │ │🪑 BÀN 5     │      │ │🥡 A01 · Hùng│ │
│ │ 2 món · 3ph │ │ │ 1 món · 8ph │      │ │ chờ lấy 4ph │ │
│ │ ─────────── │ │ │ ⚠ quá 5ph   │      │ │             │ │
│ │ •Bạc xỉu L  │ │ │ •Cph muối   │      │ │ [ ĐÃ GIAO ✓ ]│ │
│ │ •Trà đào    │ │ │             │      │ └─────────────┘ │
│ │ [NHẬN ▶][✕] │ │ │ [ XONG ✓ ]  │      │                 │
│ └─────────────┘ │ └─────────────┘      │ (hết khách đến  │
│ ┌─────────────┐ │                      │  quét QR đối chiếu)
│ │ A06 · (QR)  │ │                      │                 │
│ │ 1 món · mới │ │                      │                 │
│ │ [NHẬN ▶][✕] │ │                      │                 │
│ └─────────────┘ │                      │                 │
└──────────────────────────────────────────────────────────┘
```

### 5.3 Mobile portrait (1 nhân viên vừa pha vừa bấm)

```
┌─────────────────────────────┐
│ [Mới 2][Pha 3][Sẵn 1]  🔔  │ ← tab badge counts thay 3 lane
├─────────────────────────────┤
│ ┌─────────────────────────┐ │
│ │ A05 · LAN          3ph  │ │ ← card full-width,
│ │ Bạc xỉu L ít đường      │ │   chữ ≥ 18px,
│ │ Trà đào · 2             │ │   nút hành động 56px
│ │ [   NHẬN ĐƠN — 5ph   ]  │ │
│ │ [5][10][15] phút        │ │ ← prep-time quick select
│ └─────────────────────────┘ │   gắn vào ETA hiển thị cho khách
│ ┌─────────────────────────┐ │
│ │ A06 · KHÁCH QR     mới  │ │
│ └─────────────────────────┘ │
└─────────────────────────────┘
```

### 5.4 Rush-hour mode

- Toggle "Giờ cao điểm": density tăng (card compact 2 dòng), tắt animations, âm thanh đơn mới lặp 3 lần, auto-refresh ETA +5 phút khi queue > N đơn (hiển thị trung thực cho khách — chống bão hòa).

### 5.5 Liên kết màn hình hiện có

| Luồng | Xử lý |
|---|---|
| POS bán tại quầy (`POS/Create.razor`) | Đơn POS xuất hiện chung board với badge "Tại quầy" — nhân viên không phải nhìn 2 nơi |
| Kitchen Display hiện có | Giữ cho nhà hàng có bếp; takeaway board là **view mode mới** của cùng data, không phải module mới |
| PrintBill | In kèm mã lấy đồ A05 + tên khách khi tenant bật takeaway |

---

## 6. Requirements

### 6.1 Buyer (KhachLink)

| ID | Requirement | Priority |
|---|---|---|
| FR-B1 | Storefront take-away mode: header compact ≤140px, menu trong viewport đầu, không hero 60vh khi tenant là vertical Fnb-takeaway | P1 |
| FR-B2 | Mode switcher "Mang đi / Tại bàn" — tenant hybrid hiển thị **cả 2 đồng thời** (không either/or). Entry quyết định default: quét QR tại bàn → khóa "Tại bàn + số bàn" (không cho đổi); mở link/QR quầy → default "Mang đi". "Tại bàn" chỉ hiện khi `QR_TableNumber_Enabled` | P1 |
| FR-B3 | Sticky category bar cuộn ngang, neo section khi scroll | P1 |
| FR-B4 | Menu row 1-chạm-add (nút [+] 48px) với tuỳ chọn mặc định; chạm row mở Quick Sheet bottom-sheet | P1 |
| FR-B5 | Quick Sheet: preset chips size/đường/đá/topping + quick-note chips, live price, nút thêm trong thumb zone | P1 |
| FR-B6 | Bottom Order Bar cố định khi giỏ > 0: số món + tổng tiền + CTA Đặt | P1 |
| FR-B7 | "Đặt lại như cũ" (reorder card) cho khách có đơn hoàn tất trong 30 ngày — 1 chạm thêm đúng giỏ cũ vào checkout | P1 |
| FR-B8 | Checkout take-away 1 màn hình: pickup time slots (Ngay/15/30/hẹn giờ), tên gọi đơn, thanh toán; các bước phụ collapse | P1 |
| FR-B9 | Pickup Ticket page: mã lấy đồ ngắn (A04 — sequential per-day) font ≥72px, timeline 4 trạng thái realtime, QR đối chiếu, nút nhắn/gọi shop | P1 |
| FR-B10 | Push notification khi đơn → `ready` với deep link về Pickup Ticket (reuse push order-status hiện có) | P1 |
| FR-B11 | Skeleton loading menu < 1s trên 4G; ảnh món lazy + placeholder | P2 |
| FR-B12 | Voice/AI entry (call FAB, AI chips) vẫn sẵn nhưng xếp sau menu trong thứ tự hiển thị | P3 |

### 6.2 Seller (ShopERP)

| ID | Requirement | Priority |
|---|---|---|
| FR-S1 | Unified Queue Board (D5 revised): 3 lane theo trạng thái (Mới/Đang pha/Sẵn sàng) chứa **đồng thời** đơn mang đi + tại bàn + POS quầy; desktop-tablet 3 lane, mobile portrait tab badge | P1 |
| FR-S2 | Card đơn: **badge loại đơn** (🥡 Mang đi + mã A04 / 🪑 Tại bàn + số bàn / 🏪 POS) + tên khách cỡ lớn, danh sách món, aging time, 1-chạm action chính (Nhận/Xong/Đã giao — với đơn tại bàn "Đã giao" = đã mang ra bàn) | P1 |
| FR-S3 | Prep-time quick select [5/10/15] khi nhận đơn → cập nhật ETA trên Pickup Ticket của khách | P1 |
| FR-S4 | Âm thanh + badge khi đơn mới; cấu hình volume/lặp trong settings | P1 |
| FR-S5 | Aging indicator: viền vàng quá X phút, đỏ quá 2X (X = prep-time đã chọn) | P1 |
| FR-S6 | Đối chiếu lấy đồ: nhập/quét mã A04 → mở đúng card, chạm "Đã giao" → completed | P1 |
| FR-S7 | Rush-hour mode toggle: compact density, âm thanh lặp, ETA auto-pad khi queue dài | P2 |
| FR-S8 | Đơn POS tại quầy và đơn online hiển thị chung 1 board với badge phân biệt nguồn | P2 |
| FR-S9 | In bill kèm mã lấy đồ khi tenant bật takeaway | P3 |
| FR-S10 | Board subscribe realtime (SignalR/NATS hiện có), reconnect hiển thị trạng thái mất kết nối rõ ràng | P1 |

### 6.3 Non-functional

| ID | Requirement |
|---|---|
| NFR-1 | Mobile-first 320–430px, thao tác 1 tay; hit-target ≥ 44×44px (nút chính 48–56px) |
| NFR-2 | Không bể layout desktop; board responsive 3-lane → tab |
| NFR-3 | Time-to-interactive menu ≤ 2.5s trên 4G (WASM đã có skeleton splash) |
| NFR-4 | Reuse UI Platform components; màu/typo theo theme vertical system hiện có (không hardcode ngoài CSS variables) |
| NFR-5 | Accessibility: contrast AA trên ticket/status, aria-label nút 1-chạm |
| NFR-6 | Mọi search trên public surface vẫn đi qua `VanAnPublicSearchBar` (governance anti-drift) — không implement search riêng trong menu |

---

## 7. Config & capability mapping (không fork UI)

| Cơ chế hiện có | Dùng cho take-away |
|---|---|
| `StorefrontVertical.Fnb` + `StorefrontLabelPresets` | Seed label/chips; **mở rộng** thêm layout-mode thay vì enum mới |
| `ShopFeatureSettingsDto` per-tenant | Thêm toggle `Takeaway_Mode_Enabled` (layout), `Pickup_Slots_Enabled` — follow pattern flags hiện có |
| KhachLinkNavFlags per-instance | Không đổi — storefront tenant-level |
| I4.5 capability flags (`HasBooking/HasOfferings`) | Thêm `HasTakeaway`/`HasPickup` để concierge/directory hiển thị đúng chip "Đặt mang đi" |
| Industry Capability Manifest (assessment §5.3 — decision pending) | Take-away là **template đầu tiên** chứng minh manifest pattern: layout-mode + labels + flags + flow |

**Nguyên tắc:** layout take-away kích hoạt khi tenant bật `Takeaway_Mode_Enabled`; tenant Fnb không bật vẫn giữ layout hiện tại. Không fork page — cùng `Store.razor` với composition theo mode (giống pattern `theme-@GetThemeClass()`).

---

## 8. Tái sử dụng — KHÔNG rebuild

| Thành phần | Tái dùng |
|---|---|
| Cart/giỏ hàng + checkout backend | `CartDrawer`, `Cart.razor`, order creation qua `PublicOrdersController` (Option C flow giữ nguyên) |
| Order status machine | `pending/confirmed/preparing/ready/completed` — đủ cho pickup, **không thêm status** |
| Realtime | SignalR `TrackingHub`/NATS fan-out cho cả ticket lẫn board |
| Push | `PushNotificationService` order-status + delivery tracking |
| Chat/voice | `RealtimeChatPanel`, voice/video FAB, thread per-order cho J5 |
| Kitchen/POS data | Board là view mới trên cùng orders; POS create giữ nguyên |
| Theme/vertical | `theme-*` CSS variables + Fnb presets |
| Reorder data | Order history đã có (`/api/customer/orders`) — reorder là re-add items |

**Mới thật sự cần xây:** ① layout composition take-away cho Store.razor, ② Quick Sheet component, ③ Bottom Order Bar, ④ Pickup Ticket page (hoặc redesign OrderTracking theo mode), ⑤ Takeaway Queue Board (view mode ShopERP), ⑥ mã lấy đồ ngắn per-day (xem §10 open questions).

---

## 9. KPIs & đo lường

| KPI | Cách đo | Liên kết hạ tầng |
|---|---|---|
| Tap-to-order time (reorder) | analytics event từ FR-B7 flow | interaction analytics (assessment Phase 2) |
| Order completion rate storefront | conversation/order funnel hiện có + `conversation.action` khi I4 deploy | metering + I4 action links |
| Seller confirm latency | timestamp `pending → confirmed` trên đơn takeaway | đã có trong order data |
| Prep accuracy (ETA vs actual) | `confirmed + prep-time` vs `ready` timestamp | order events |
| Pickup wait time | `ready → completed` | order events |
| Board interaction rate giờ cao điểm | % đơn xử lý qua board vs detail page | analytics |

---

## 10. Decision Log — ĐÃ DUYỆT 2026-11-29

| # | Quyết định | Resolution (đã chốt) |
|---|---|---|
| D1 | Mã lấy đồ ngắn (A04) | **Counter sequential per-tenant per-day**, implement ở application layer, KHÔNG đổi Order identity/domain. Reset mỗi ngày; format chữ+số đọc được bằng miệng (A04). |
| D2 | Hẹn giờ lấy (J2) | **Slot picker đơn giản** (Ngay/15/30/hẹn giờ) trong v1; capacity-per-slot tách Phase 2 khi có data queue thật. |
| D3 | Thanh toán trước cho đơn hẹn giờ | **Không bắt buộc trả trước** — tiền mặt/QR khi lấy là default cho mọi đơn take-away (giảm friction, quán cafe nhỏ rủi ro no-show thấp). QR trả trước là option của khách, không phải gate. |
| D4 | Tên gọi đơn | **Optional, prefill từ profile/lần trước**; mã lấy đồ (D1) là định danh chính khi đối chiếu — tên chỉ phụ. Guest không nhập tên vẫn đặt được. |
| D5 | Takeaway board vs Kitchen Display — **REVISED 2026-11-29 cho tenant hybrid** | **1 board unified, không chuyển qua lại:** lane xếp theo TRẠNG THÁI (Mới/Đang pha/Sẵn sàng) dùng chung cho mọi đơn; loại đơn là **badge trên card**: 🥡 Mang đi + mã A04 / 🪑 Tại bàn + số bàn / 🏪 POS tại quầy. Tenant hybrid (vd pilot Vạn An Cafe) vận hành cả 2 loại đồng thời trên cùng board. Kitchen Display view cũ giữ cho nhà hàng thuần; tenant chọn default view nhưng view takeaway phải hiển thị đủ cả 3 loại. |
| D6 | Takeaway_Mode placement | **Layout-mode của vertical Fnb qua per-tenant toggle** `Takeaway_Mode_Enabled`, không enum mới; khi Industry Capability Manifest (assessment decision #5) được duyệt thì migrate toggle vào manifest — không fork UI trong mọi trường hợp. |
| D7 | Rush-hour auto-pad ETA | **Per-tenant configurable với global default** (+5 phút khi queue > 5 đơn); tenant tắt được. |
| D8 | Note rỗng có xoá memory (§12.6-Q8) | **Không xoá ngay** — giảm confidence sau 2 đơn liên tiếp không note; memory chip chuyển từ auto-gợi-ý sang hiển thị mờ "lần trước từng ghi…". |
| D9 | Staff confirm memory bắt buộc (§12.6-Q9) | **Không bắt buộc** — banner chỉ là gợi ý, bỏ qua vẫn nhận đơn bình thường (bảo vệ tốc độ giờ cao điểm, nguyên tắc §5.1). |
| D10 | Hiển thị "quán nhớ mình" cho khách (§12.6-Q10) | **Có** — hiển thị memory chip phía buyer (FR-PM2) là đủ; toast cảm xúc ("Quán nhớ anh thích ít cà phê") giới hạn 1 lần/phiên, wording final khi implement T3. |
| D11 | Subdomain `take-away.timlathay.com` (§13) | **Không làm bây giờ** — takeaway là layout-mode per-tenant (D6). Revisit SAU pilot: nếu reorder-rate chứng minh hành vi "quán quen mỗi sáng", xây subdomain như **pickup hub cá nhân** (product retention), không phải cơ chế layout. Xem §13. |

---

## 11. Phasing đề xuất

| Phase | Scope | Effort ước lượng |
|---|---|---|
| T1 — Buyer fast path | FR-B1..B6, B8 (layout storefront + quick sheet + bottom bar + checkout 1 màn) | 2–3 tuần |
| T2 — Seller board | FR-S1..S6, S10 (queue board 1-chạm + realtime + aging) | 2–3 tuần |
| T3 — Pickup ticket & reorder | FR-B7, B9, B10 + mã lấy đồ (phụ thuộc Q1) | 1–2 tuần |
| T4 — Polish | FR-S7..S9, FR-B11, rush-hour, POS unify, print | 1–2 tuần |

**Dependencies:** D1/D6 đã chốt (§10) — không còn blocker decision cho T3; I4 deploy (conversation-to-action) giúp đo funnel nhưng không block UI. **Gate 4:** mọi thay đổi layout cần E2E spec tại `6_Testing/e2e-tests/` theo governance.

---

## 12. Preference Memory — "Đừng đối xử với khách quen như người lạ" (AI tự học, wire từ năng lực CÓ SẴN)

> Thêm 2026-11-29 theo yêu cầu user. Tình huống chuẩn: khách lần 1 đặt **cafe sữa + note "ít cà phê"** → lần 2 hệ thống **tự nhớ** và hiện gợi ý để xác nhận, thay vì coi khách như người mới.

### 12.1 Điều tra năng lực tự học/nhớ khách ĐÃ CÓ trong hệ thống (evidence)

| # | Năng lực hiện có | Evidence | Vai trò trong tính năng này |
|---|---|---|---|
| M1 | **`OrderItem.Notes` — customizations đã được lưu bền vững theo từng món** (comment trong domain: "Customizations (size, sugar level, etc.)") | `1_Shared/Domain.cs` L1725 | **Nguồn dữ liệu sở thích thô — đã capture sẵn**, không cần thu thập thêm |
| M2 | `OrderItem.ItemNoteText` + `ItemNoteAudioBlob` — voice note theo món (Golden Flow) | `1_Shared/Domain.cs` L1735-1737 | Nguồn bổ sung khi khách ghi chú bằng giọng nói |
| M3 | `Order.CustomerNotes` — ghi chú cả đơn ("Saved to Order.CustomerNotes… during checkout from KhachLink cart note input") | `1_Shared/Domain.cs` L2634 | Fallback khi note ở order-level thay vì item-level |
| M4 | Query pattern khách-theo-token-hoặc-device đã proven production: `o.CustomerId == customerId \|\| o.CustomerDeviceId == devId` | `5_WebApps/ShopERP/Controllers/CustomerContextController.cs` | Copy y nguyên để tra cứu preference — kể cả khách guest chưa đăng nhập |
| M5 | **`CustomerRecommendationService` — đã "học" tần suất mua theo khách** từ order history (frequency-based, có cache + invalidation) | `3_CoreHub/Services/CustomerRecommendationService.cs` L9-13 | Mở rộng từ "món hay mua" → "món hay mua **+ cách uống quen**". Pattern service+cache tái dùng nguyên xi |
| M6 | `CustomerMergeService` — merge guest stub vào tài khoản login, migrate dữ liệu | `3_CoreHub/Services/CustomerMergeService.cs` | Memory **sống tiếp** khi khách upgrade từ guest → tài khoản, cross-device |
| M7 | **`ChatLearningSuggestService` — pipeline tự học có kiểm soát của vanan-ai**: gom câu hỏi NoData → `QuestionClusterer` (gom cụm trùng/đồng nghĩa) → `FaqDraftGenerator` (LLM soạn draft) → **human-in-the-loop** approve, caps per-tenant, opt-in per tenant | `9_TenantAI/.../ChatLearningSuggestService.cs` | **Khuôn mẫu governance** cho v2: học free-text note thành structured preference nhưng luôn qua xác nhận con người, không auto-apply mù |
| M8 | Win-back/inactivity signals (30 ngày không đặt) + tier + điểm đã aggregate sẵn | `CustomerContextController` | Bối cảnh bổ sung hiển thị cho nhân viên ("khách quen tier Vàng, 12 đơn") |

**Kết luận điều tra:** hệ thống **đã capture đủ dữ liệu** (M1-M3) và **đã có service học theo-khách** (M5) cùng pipeline học có kiểm soát (M7). Cái duy nhất thiếu là **lớp trích xuất preference + 2 điểm hiển thị** (buyer quick sheet, seller board). Đây là wiring/composition — KHÔNG cần AI/LLM mới cho v1.

### 12.2 Thiết kế — 2 vòng đời

**V1 deterministic (không LLM, không domain mới):**
- Query N đơn completed gần nhất của khách tại tenant (pattern M4), group theo `ProductId`, lấy `Notes`/`ItemNoteText` **mới nhất không rỗng** của mỗi món → "preference gần nhất".
- Rule: preference gần nhất thắng (không vote đa số) — đúng yêu cầu "nhớ yêu cầu **gần nhất**"; note rỗng ở đơn sau không xoá memory (khách có thể chỉ quên ghi) nhưng giảm confidence nếu ≥2 đơn liên tiếp không note.
- Cache theo `CustomerRecommendationService` pattern + invalidate khi order completed mới.

**V2 learning-enhanced (sau khi V1 có data):** chuẩn hoá free-text ("ít cafe", "ít cà phê nha", "pha nhạt giúp em") → structured preference (`coffee_strength: light`) bằng cluster + LLM draft **theo đúng khuôn governance M7**: opt-in per tenant, caps, staff approve lần đầu sau đó auto-apply. Structured form cho phép Quick Sheet **auto-tick chips** thay vì chỉ hiển thị text.

### 12.3 Wire vào 2 điểm chạm của SRS này

**Điểm 1 — Buyer Quick Sheet (§4.3):**

```
┌─────────────────────────────┐
│        CAFE SỮA         ✕   │
│ ┌─────────────────────────┐ │
│ │ ♥ Lần trước anh ghi:    │ │ ← memory chip, chỉ hiện khi có
│ │ "ÍT CÀ PHÊ"  [Dùng lại] │ │   preference cho đúng món này
│ └─────────────────────────┘ │
│ Size:  [M]  [L +5k]         │
│ Ghi chú: [ít cà phê ✓]      │ ← chip auto-gợi ý, 1 chạm apply
└─────────────────────────────┘
```

**Điểm 2 — Seller Takeaway Board card (§5.2/§5.3):**

```
│ ┌─────────────────────────┐ │
│ │ A05 · LAN          3ph  │ │
│ │ ♥ KHÁCH QUEN · đơn #12  │ │ ← memory banner trên card
│ │ Cafe sữa                │ │
│ │ ⚠ Lần trước: "ít cà phê"│ │   highlight vàng — staff xác nhận
│ │ [ĐÚNG — ÍT CF][Hôm nay  │ │   1 chạm confirm → ghi vào note
│ │  thường]  [NHẬN ĐƠN ▶]  │ │   đơn mới (không sửa đơn gốc)
│ └─────────────────────────┘ │
```

Hành vi confirm: staff chạm "ĐÚNG — ÍT CF" → note được copy vào OrderItem.Notes của đơn hiện tại (memory tự duy trì: đơn này lại trở thành "lần trước" cho lần sau — **vòng lặp tự học khép kín không cần LLM**).

### 12.4 Requirements bổ sung

| ID | Requirement | Priority |
|---|---|---|
| FR-PM1 | Endpoint `GET /api/customer-preferences/me?tenantId=` (ShopERP, pattern `CustomerContextController`): trả per-product preference mới nhất + số đơn + last-visit + tier trong 1 call | P1 |
| FR-PM2 | Quick Sheet hiển thị memory chip + 1-chạm apply khi preference tồn tại cho món đang chọn; không hiện gì với khách lần đầu | P1 |
| FR-PM3 | Takeaway board/kitchen card hiển thị banner "khách quen + preference lần trước" khi match device/customer; nút confirm copy note vào đơn hiện tại | P1 |
| FR-PM4 | Reorder card (FR-B7) pre-fill luôn customization gần nhất — reorder đúng nghĩa "y như cũ" kể cả note | P1 |
| FR-PM5 | Cache + invalidation theo pattern `CustomerRecommendationService`; memory lookup fail-open (lỗi → không hiện chip, không chặn đặt món) | P1 |
| FR-PM6 | Privacy: chỉ match trong **cùng tenant** (sở thích ở quán A không lộ sang quán B); guest device-id không hiển thị tên/PII ngoài note | P1 |
| FR-PM7 | V2 structured preference extraction theo governance M7: opt-in per tenant, staff-approve lần đầu, caps — tách task riêng sau khi V1 đo được adoption | P2 |
| FR-PM8 | KPI đo: % đơn khách-quen có memory-hit, % memory được confirm/apply, reorder time trước/sau | P2 |

### 12.5 Phasing cập nhật

- **T3+**: FR-PM1..PM6 gắn cùng đợt Pickup Ticket & reorder (T3) — cùng vùng code (quick sheet, board card, reorder) nên gộp tiết kiệm 1 lần chạm file.
- **T5 (sau pilot)**: FR-PM7 structured extraction + FR-PM8 dashboard, phụ thuộc data thật từ V1.

### 12.6 Open questions bổ sung — ĐÃ CHỐT

Q8/Q9/Q10 đã duyệt — xem Decision Log **D8/D9/D10** tại §10.

---

## 13. Phân tích subdomain take-away (đề xuất 2026-11-29 — D11)

### 13.1 Subdomain KHÔNG phải câu trả lời cho layout

Tốc độ 3-chạm, bottom order bar, quick sheet, queue board — toàn bộ nằm trong composition của `Store.razor` + ShopERP components, chạy giống hệt trên mọi hostname. Tách subdomain để cải thiện layout là sai tầng.

### 13.2 Chi phí kỹ thuật subdomain: thấp và đã proven — nhưng đó không phải lý do để làm

Infrastructure đã sẵn (evidence từ hoptacxa W1, 2026-11-14):

- `KhachLinkProfile` enum + `KhachLinkInstances` (subdomain → profile + `OwnerTenantId` optional) + nav flags preset per profile; wildcard `*.timlathay.com` đã route về KhachLink WASM.
- Ops drill proven: certbot `--expand` SAN + insert instance row + profile preset — hoàn thành trong 1 wave, RV pass cả 2 domain.
- `LastInteractionService` (`_lastTenantId`) nhớ quán quen cross-session — nền tảng cá nhân hoá sẵn.

### 13.3 Ba option và phán quyết

| Option | Bản chất | Phán quyết |
|---|---|---|
| **A — Không subdomain.** Takeaway là layout-mode của storefront tenant theo D6; khách đến qua QR tại quầy / link shop / `?chat=` starters | Tối giản, không phân tán traffic/SEO, không surface mới để bảo trì | **CHỌN — làm ngay trong pilot** |
| **B — `take-away.timlathay.com` = pickup hub cá nhân.** Mở ra thấy: quán quen của bạn (từ `_lastTenantId`) + nút reorder + vé đang chờ lấy + quán take-away gần đây | Product retention/aggregator **mới** — giá trị thật nếu hành vi "quán quen mỗi sáng" tồn tại, nhưng tranh traffic với `/stores` + StoreFinder hiện có | **Revisit sau pilot** — quyết theo reorder-rate (FR-B7/FR-PM8 KPI), không quyết bằng cảm tính |
| **C — Subdomain riêng cho 1 chain cafe** (pattern Reseller/`OwnerTenantId` như commienphi) | Branding riêng khi chain tenant ký hợp đồng | **Để khi có tenant thật** — chi phí thấp nhờ pattern có sẵn |

### 13.4 Tiêu chí re-open D11

Re-open khi pilot đạt: reorder-rate ≥ ngưỡng chốt khi implement FR-PM8 (đề xuất 25% khách-quen dùng reorder trong 30 ngày) HOẶC có chain tenant ký pilot muốn domain riêng (→ Option C). Trước đó mọi effort dồn vào chất lượng layout trong storefront hiện có — đó mới là nơi quyết định O1–O5.
