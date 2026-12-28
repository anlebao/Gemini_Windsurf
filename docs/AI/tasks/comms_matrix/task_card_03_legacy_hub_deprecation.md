# Task Card #3: Legacy hub retirement — `/hubs/chat` + `/hubs/location`

> **Status:** ✅ MERGED 2026-12-29 (PR #234/#235/#236 → main `0bc11051`)
> **Priority:** P3 — hygiene, không gấp
> **Created:** 2026-12-29
> **Master plan:** `docs/AI/tasks/comms_matrix/master_plan.md`
> **Effort:** 0.25 ngày (+ chờ telemetry window)
> **Gap ref:** G4 (comms audit 2026-12-29)

## Problem

2 thế hệ hub song song: legacy `/hubs/chat` (ChatHub, order-hardcoded) + `/hubs/location` (LocationHub, `order_{id}` group) vs generic `/hubs/messaging` + `/hubs/tracking`. Cùng một `OrderRealtimeAuthorizer` → **không lệch security**, nhưng 2 surface giống nhau tồn tại mãi là tech debt. Legacy còn mapped vì "KhachLink builds predate MessagingHub" — WASM PWA cũ của user có thể vẫn gọi legacy.

## Policy đề xuất

1. **Đo trước khi gỡ** — thêm counter/log structured khi legacy hub `OnConnected`/`JoinConversation`/`JoinOrderTracking` được gọi (tag `hub=chat|location` + app version nếu có). Nguồn: `VoiceMetricsService`/`VoiceMetrics` pattern hoặc `_logger.LogInformation` + query Seq.
2. **Removal criteria**: 0 joins trên cả 2 legacy hubs trong **30 ngày liên tiếp** trên môi trường có traffic thật → gỡ `MapHub` + xóa class ChatHub/LocationHub (giữ comment history).
3. **Không** đánh `[Obsolete]` public-facing (SignalR hub methods là contract client — obsolete warning không tới được WASM cũ; telemetry là tín hiệu đúng).
4. Docs: đánh dấu deprecated trong user-guide ngay bây giờ (đã ghi nhận trong audit — PR docs).

## Checklist

- [ ] Log join legacy hubs (1 dòng/class — `LogInformation` với tag rõ để Seq query đếm được)
- [ ] Ghi "deprecated — removal when 30d zero joins" vào XML doc của `ChatHub`/`LocationHub` + Program.cs comment tại `MapHub`
- [ ] Docs user-guide: section realtime — ghi rõ 2 hub là legacy-keep
- [ ] Calendar/ops note: check telemetry sau 30–60 ngày → removal PR (un-map + delete 2 files, ~140 dòng)

## Không làm

- Không xóa ngay — WASM PWA cache có thể giữ build cũ vài tuần.
- Không đổi contract — legacy clients vẫn hoạt động bình thường trong thời gian đo.
