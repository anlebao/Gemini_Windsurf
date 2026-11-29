# TASK CARD: W2 — Seller Takeaway Queue Board (SKELETON — refine khi mở wave)

> Created: 2026-11-29 · Status: **DONE 2026-11-29 — `477d3ba7` + CD SUCCESS + RV regression 10/10 PASS** (board spec RV-gated TAKEWAY_BOARD_URL — pilot L4 manual) · Master plan §3-W2 · SRS §5
> FR coverage: **FR-S1..S6, S8, S10** · KPI chủ: O3 (xác nhận 1 chạm), O4 (nhìn từ 2m)
> **Leverage then chốt (CB1/CB7):** Kitchen Display ĐÃ là lane-board SignalR với card/notes/voice/TTS — đây là **adapt view mode**, không build board mới. Effort 1.5 tuần.

## Scope

1. View mode `takeaway` trong `Kitchen/Display.razor` — **unified board (D5 revised)**: lane theo trạng thái Mới(pending+confirmed)/Đang pha(preparing)/Sẵn sàng(ready) chứa **đồng thời** đơn mang đi + tại bàn + POS; tenant hybrid không chuyển qua lại giữa 2 view; kitchen view nhà hàng thuần **không đổi**.
2. Card: **badge loại đơn** 🥡 Mang đi + mã lấy đồ lớn / 🪑 Tại bàn + số bàn / 🏪 POS + tên + aging + **1-chạm action** (Nhận/Xong/Đã giao) — gọi API status hiện có, KHÔNG đụng OrderWorkflowService rules. **Verify item khi mở wave:** số bàn đang được mang trên trường nào của Order trong flow QR_TableNumber (check trước khi render badge).
3. Prep-time quick select [5/10/15] khi nhận đơn → ETA expose API (FR-S3).
4. Âm thanh đơn mới reuse TTS/voice infra sẵn có trên kitchen card (FR-S4).
5. Aging viền vàng/đỏ ×1/×2 prep-time — data từ `OrderStatusHistory` có sẵn (CB2) (FR-S5).
6. Đối chiếu mã A04 → focus card → Đã giao (FR-S6).
7. Badge nguồn đơn POS/online — render `Order.SourceType` có sẵn (CB3) (FR-S8).
8. Reconnect indicator SignalR (FR-S10).

## Dependencies

- **W3-1** (mã lấy đồ phát sinh) — card hiển thị mã. Có thể song song với placeholder, nhưng RV cần W3-1.
- W1 không block W2 (độc lập file → có thể parallel nếu 2 dev).

## Test/RV (skeleton)

- Unit: lane mapping status→lane, aging thresholds, race mã đối chiếu.
- E2E `takeaway-board.spec.ts`: transitions trên board, regression kitchen view.
- RV L4: nhận đơn thật end-to-end trên pilot; L5: nhìn từ 2m + âm thanh thật.
