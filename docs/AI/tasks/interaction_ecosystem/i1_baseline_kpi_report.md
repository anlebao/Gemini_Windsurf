# I1 Baseline KPI Report — Gateway PG prod (VanAnCoreHub)

> Đo: 2026-11-29 (sau deploy I1, trước I2) · Script: `6_Testing/rv-scripts/i0-baseline-kpi.sql`
> ⚠️ Caveat: prod traffic hiện chủ yếu là RV/test traffic — baseline phản ánh
> "hiện trạng", không phải hành vi người dùng thật ổn định. Vẫn dùng được làm
> mốc so delta sau I2 (starters) và sau khi có traffic thật.

## Headline

| Metric | Giá trị |
|---|---|
| Conversations total | 181 (155 Shop · 26 Order) |
| Convs tạo trong 30d | 144 |
| Messages total | 254 (190 trong 30d) |
| Distinct senders | 74 (129 Guest · 58 Customer · 209 Shop participant rows · 1 Shipper) |
| Convs có ≥1 message | 53/181 (29%) — phần lớn conv là shell trống (ensure-created) |

## A. Human Connection Rate — % conv có reply từ role Shop/Shipper

| Subject | Convs | Có counterpart reply | Rate |
|---|---|---|---|
| Shop | 155 | 11 | **7.1%** |
| Order | 26 | 1 | 3.8% |
| 30d aggregate | 144 | 11 | 7.6% |

**Đọc:** chỉ ~7% hội thoại khách↔shop được shop trả lời — cực thấp, khớp 2
findings I0: (a) notification shop→customer 1 chiều (khách nhắn xong không có
lý do quay lại), (b) shop staff có thể không theo dõi inbox (ShopInbox tồn tại
nhưng chưa có prompt/badging mạnh). Đây chính là gap mà I1+I6 nhắm vào.

## B. Repeat Interaction Rate (30d, non-Shop senders)

| Metric | Giá trị |
|---|---|
| Active customer-side senders (30d) | 27 |
| ≥2 conversations | 5 → **18.5%** |
| ≥2 active days | 6 → **22.2%** |

## C. Median First Response Time

| Metric | Giá trị |
|---|---|
| Convs có reply | 22 |
| Median | **0.8 phút** (p90 = 415 phút · mean = 125 phút) |
| Shop median | 1.6 phút (n=12) |
| Order median | 0.4 phút (n=10) |

**Đọc:** khi shop CÓ trả lời thì rất nhanh (phần lớn là RV flows hoặc shop đang
mở sẵn inbox). p90 7 tiếng = long tail của tin bị bỏ quên rồi trả muộn.

## D. Two-way (meaningful) conversations

41.5% convs-có-messages có ≥2 senders (22/53); avg 4.8 msgs/conv.

## Insight cho I2/I6

1. **Nút nghẽn không phải initiation mà là shop response** — 140 Shop convs
   tạo trong 30d nhưng 7% được trả lời. I2 starters tăng initiation sẽ làm tệ
   hơn nếu phía shop không được kích hoạt → cân nhắc shop-side nudge sớm
   (ShopInbox badge/notification đã có TenantNotification Chat category — kiểm
   tra staff có thấy không).

### Notification path phía staff — VERIFIED end-to-end (2026-11-29, RV 5/5)

Script: `6_Testing/rv-scripts/staff-notify-path-rv.mjs`

- Guest customer send → `TenantNotification` Chat(7) tạo sync trong PG →
  `unread-count` API tăng 59→60 · list `category=Chat` trả tagged message ·
  `actionUrl=/community/messages` → ShopInbox.
- Bell `UserHeader.razor` poll `unread-count` 60s + on-location-change; NATS
  `notification.created` → `NotificationsHub` push `UnreadCountChanged` realtime.
- **Kết luận: path kỹ thuật ĐẦY ĐỦ — vấn đề là salience, không phải delivery.**
  Owner đang có **59 unread** tích lũy (119 Chat trong tổng ~250 notifications
  mọi category) → tin chat chìm trong noise; bell badge passive, không phân
  biệt "có khách đang chờ" vs "đơn hệ thống". Đề xuất cho I2: chat notification
  severity cao hơn / badge riêng cho ShopInbox trên nav staff, hoặc ShopInbox
  unread bubble riêng khỏi bell tổng (rẻ — `shop/conversations` endpoint đã trả
  `totalUnread`).
2. **Notification gap shop→customer** (I0 finding) hiện là lớn nhất: khách nhắn
   → không ai trả lời → không được báo → không quay lại. Repeat rate 22% sẽ
   khó tăng khi connection rate 7%.
3. Denominator watch: Guest 129 vs Customer 58 participant rows — phần lớn
   tương tác là guest → củng cố quyết định Bridge + device-id continuity của I1.
