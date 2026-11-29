# UX-C Decision Gate — Kết quả: KEEP IA (không redesign)

> Master plan §6 row UX-C + §7 R1: decision point sau khi có data từ I1+I2
> (+I3–I4.5): quyết định IA conversation-first redesign (đổi home/entry layout
> listing-first → interaction-first) hay giữ IA hiện tại.
> **Gate này = decision doc, không phải implementation wave.**

- Ngày quyết định: 2026-11-29
- Data window: organic events 2026-10-23 → 2026-11-29; new-KPI events chỉ có
  từ 2026-11-29 (deploy + RV cùng ngày)

---

## 1. Data đọc được (production)

### Metering (vanan-metering SQLite, `UsageEvents`, aggregate 2026-10-23→11-29)

| ServiceCode | Events | Tenants | Ghi chú |
|---|---|---|---|
| `ai.chat.message` | 250 | 10 | surface tương tác organic cao nhất |
| `store.visit` | 223 | 23 | discovery hoạt động |
| `directory.search` | 181 | — | directory được dùng |
| `directory.redirect` | 163 | — | click-through vào storefront |
| `chat.message` | 129 | 9 | human chat |
| `voice.call` | 72 | 3 | từ 11-12 — kênh gọi thật sự dùng |
| `video.call` | 22 | 2 | từ 11-22 |
| `concierge.chat` | 8 | platform | **toàn bộ từ 11-29 = RV traffic** |
| `concierge.intent` | 6 | platform | booking×2, order×2, ambiguous×2 — **RV only** |
| `conversation.started` | 5 | — | **RV only** |
| `conversation.handoff` | 2 | — | **RV only** |
| `conversation.action` | 1 | — | **RV only** |

### Gateway PG (`Conversations`/`Messages`)

| Metric | Giá trị |
|---|---|
| Tổng conversations | **187** (161 Shop, 26 Order), 27 tenants |
| Conv/ngày | 5–19, ổn định suốt 30 ngày |
| Conv có ≥2 sender (shop reply) | **24/187 = 12.8%** |
| Messages/conv trung bình | 1.43 (đa số one-sided opener) |
| Conv có AI context (`ExternalRef`) | 2 (RV sessions) |
| `ConversationActionLinks` | 1 (RV) |

### Baseline (I1 report `i1_baseline_kpi_report.md`)

- Connection Rate Shop: **7.1%** → nay **12.8%** (cải thiện nhẹ, vẫn bottleneck)
- Repeat Interaction: 18.5% · first-response khi shop reply: 0.8 phút
- guest:customer: 129:58

## 2. Đánh giá theo khung quyết định

Khung đã chốt trước gate:
- Initiation tăng sau I2 → giữ IA
- Initiation dậm chân + handoff/action cao → targeted redesign
- Bottleneck shop-side → ưu tiên I5/shop tools

| Câu hỏi | Evidence | Kết luận |
|---|---|---|
| Initiation có phải bottleneck? | 187 conv organic, 5–19/ngày, 27 tenants — discovery→conversation entry hoạt động | **Không** |
| Bottleneck nằm đâu? | 12.8% conv có reply; msg/conv = 1.43; khi reply thì 0.8ph | **Shop-side awareness**, không phải speed |
| IA redesign có sửa được gốc? | Reply gap là shop không thấy/không trả — đổi IA phía khách không chạm | **Không** |
| KPI mới đủ để kết luận? | `concierge.intent`/`conversation.started`/handoff/action 100% RV traffic, <24h | **Chưa** — R1: redesign trên 0 organic data = redesign mù |
| Khách thích tương tác nhanh? | `ai.chat.message` 250 > `chat.message` 129 — khách dùng AI khi có | Hỗ trợ concierge direction đã ship, không cần IA overhaul |

## 3. QUYẾT ĐỊNH

**KEEP IA — không IA redesign (cả big-bang lẫn targeted) ở thời điểm này.**

Lý do:
1. Initiation không dậm chân → điều kiện "targeted redesign" không thỏa.
2. Bottleneck được xác nhận ở **shop reply** (12.8%) — nằm ngoài tầm IA
   redesign phía khách. Sửa bằng salience/notification/reply tools phía shop
   (đã nằm trong scope I5 + notification-hub).
3. KPI mới (I1–I4.5) chưa có organic data — R1 cấm kết luận redesign trên
   zero evidence.

## 4. Follow-up (bắt buộc theo R1)

- **Re-check gate: ~2026-12-13** (14 ngày organic data).
  Trigger đánh giá lại:
  - `conversation.started` organic ≈ 0 trong khi `store.visit` vẫn cao →
    entry visibility là vấn đề → mở card **targeted** entry redesign
    (không big-bang, đúng R1/R6).
  - `concierge.intent` organic ≈ 0 → concierge discovery kém → xem xét
    placement, không phải toàn bộ IA.
- **Ưu tiên effort sang shop-side:** wave tiếp theo (I5 card) gồm community +
  shop-side salience (conversation notification/visibility trong ShopERP
  inbox) — đây mới là lever cho Connection Rate.
- KPI watch-list cho re-check: `conversation.started`/surface,
  `conversation.handoff` rate, `conversation.action` rate,
  `concierge.intent` distribution, reply-rate delta vs 12.8%.
