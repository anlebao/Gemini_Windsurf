# Task Card #4: LiveChatHub hardening — stream existence check cho join

> **Status:** ✅ MERGED 2026-12-29 (PR #234/#235/#236 → main `0bc11051`)
> **Priority:** P2 — hardening nhỏ, thiết kế hiện tại là intentional nhưng lệch pattern default-deny
> **Created:** 2026-12-29
> **Master plan:** `docs/AI/tasks/comms_matrix/master_plan.md`
> **Effort:** 0.25 ngày
> **Gap ref:** G5 (comms audit 2026-12-29)

## Problem

`LiveChatHub` (`/hubs/live-chat`) là ngoại lệ duy nhất của pattern "auth + join gated per subject": `JoinLive(streamId)` cho **mọi** connection (kể cả không identity) vào group, không kiểm tra stream tồn tại/trạng thái. Ghi chat enforce ở HTTP (`POST /api/livestreams/{id}/chat`) nên không lộ ghi — nhưng:

- Guest có thể `JoinLive` bất kỳ guid nào → nghe broadcast của stream đó (công khai by design, nhưng cũng cho phép enumerate/“đậu” vào bất kỳ group nào, kể cả stream private/hidden sau này).
- `TrackJoin` count viewer theo connection — spam connect có thể inflate viewer count (metric doanh thu livestream).

## Design (giữ guest-read, thêm kiểm chứng)

- `JoinLive` check stream tồn tại + trạng thái cho phép xem (Live hoặc Ended-có-VOD, theo `ILiveChatService`/livestream state hiện có). Stream không tồn tại/private → `HubException`.
- Giữ không-gate-identity: guest vẫn xem được chat stream public (D9 đúng ý đồ).
- Optional (nếu dễ): rate-limit `TrackJoin` per connection/IP cho viewer count — đánh giá khi đọc `ILiveChatService`, nếu phức tạp thì skip + note.

## Checklist

- [ ] Inject stream/store lookup vào `LiveChatHub` (hoặc qua `ILiveChatService` nếu đã expose exists-check)
- [ ] `JoinLive`: validate guid (đã có) + exists + viewable state → throw `HubException` khi fail
- [ ] Test: join stream không tồn tại → denied; join stream live → ok + ViewerCount tăng; join stream private (nếu có khái niệm) → denied
- [ ] Update XML doc: ghi rõ intentional no-identity-gate + tại sao (guest viewer D9) để reviewer sau không "fix" ngược

## Không làm

- Không thêm identity requirement — phá UX guest xem live.
- Không động write-path — đã enforce HTTP.
