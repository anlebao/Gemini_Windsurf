# Master Plan: Comms Matrix — liên lạc & giám sát vị trí giữa Shipper/Buyer/Salesman/Shop

> **Status:** ✅ MERGED 2026-12-29 (PR #234/#235/#236 → main `0bc11051`)
> **Created:** 2026-12-29
> **Source:** Comms audit 2026-12-29 (Realtime Platform P3 surface: `/api/realtime/*` + hubs messaging/tracking/voice + voice service `10_Voice`)
> **Verdict audit:** Nền realtime tốt (default-deny authorizer, per-user push groups, fail-closed voice) nhưng ma trận comms có **4 lỗ trống chức năng** + 2 điểm hygiene/ops.

## Audit Summary — ma trận thực tế

| Cặp | Chat | Voice | Track | Ghi chú |
|---|---|---|---|---|
| Shipper ↔ Buyer | ✅ Order subject | ✅ `Voice_Call_Enabled` | ✅ buyer xem shipper | hoàn chỉnh |
| Buyer ↔ Shop | ✅ Shop subject (public widget + inbox) | ✅ | ❌ | hoàn chỉnh |
| Shop ↔ Shipper | ❌ | ❌ | ❌ shop không xem GPS shipper | **gap G1+G2** |
| Salesman ↔ ai | ❌ | ❌ | ❌ | **gap G3** |
| Hygiene | legacy 2-gen hubs · LiveChatHub no-gate | — | — | **gap G4+G5** |
| Ops | — | flag+TURN+SQL pins chưa runbook | — | **gap G6** |

## Gap → Card

| Gap | Card | Loại | Effort | Ưu tiên |
|---|---|---|---|---|
| G1+G2 Shop không chat/track shipper trên đơn mình | `task_card_01_staff_join_order_comms.md` | Code (authorizer override + UI embed) | 1–1.5d | **P0** — block ops thật |
| G3 Salesman không có kênh | `task_card_02_salesman_comms_subject.md` | Code mới (subject type + authorizer + UI) | 2d | P1 — product ✅ approved 2026-12-29 (kèm spam-mitigation) |
| G4 Legacy hub song song | `task_card_03_legacy_hub_deprecation.md` | Telemetry + policy | 0.25d | P3 |
| G5 LiveChatHub no-gate | `task_card_04_livechat_hardening.md` | Hardening nhỏ | 0.25d | P2 |
| G6 Voice ops | `task_card_05_voice_ops_enablement.md` | Runbook/config | 0.5d | P1 (trước khi bật flag) |

## Shared Decisions (áp cho mọi card)

1. **Không tạo conversation mới cho shop-shipper** — tái dùng Order conversation (3-party thread). Staff join = participant `RoleCode='Shop'` (đã tự stamp qua `identity.RoleCode`). Buyer thấy tin staff trong cùng thread — **chấp nhận** vì đây là thiết kế marketplace thông thường (khách biết shop đọc được); nếu muốn kênh staff↔shipper riêng tư → Phase 2 (subject mới), không gộp card này.
2. **Authorizer extension qua overload tenant-aware** — `IRealtimeParticipantAuthorizer.CanAccessAsync(..., tenantId)` đã có default delegate về userId overload → chỉ cần override trong `OrderRealtimeAuthorizer`, KHÔNG đổi interface, KHÔNG ảnh hưởng authorizer khác.
3. **Default-deny không đổi** — mọi mở rộng phải đi qua keyed authorizer + test negative-case trước positive.
4. **Gate 5 (Domain)**: chỉ card #2 cần (`RealtimeSubjectType.Salesman=5` additive). Cards còn lại không chạm Domain.
5. **Voice call tự động cover** — khi ConversationParticipants có staff rows, context `chat` của voice service verify được → không cần code voice riêng; chỉ cần ops enable (card #5).

## Sequencing & Lanes

```
Sprint A:  Card #1 (P0, độc lập — chỉ OrderRealtimeAuthorizer + ShopERP UI)
Sprint B:  Card #3 + #4 cùng commit nhỏ · Card #5 (ops docs, song song được)
Sprint C:  Card #2 (sau quyết định product: salesman được tư vấn khách không?)
```

Card #1 độc lập hoàn toàn (khác file vùng với cod_risk_control). Card #2 cần #1 merge trước nếu muốn tái dùng pattern staff-participant.

## Go/No-Go

- **P0 pilot**: Card #1 bắt buộc (shop không điều phối shipper được = ops lỗi).
- Card #5 bắt buộc TRƯỚC khi bật `Voice_Call_Enabled` ở tenant thật (TURN provisioning = ops thật — coturn hoặc managed, chưa nằm trong deploy hiện tại).
- Card #2: product đã approve (2026-12-29) — triển khai sau card #1 để tái dùng pattern staff-participant.
- Card #3/#4 hygiene — chạy khi rảnh.
