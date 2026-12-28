# Task Card #1: Shop staff vào Order comms — chat + track shipper trên đơn của mình

> **Status:** ✅ MERGED 2026-12-29 (PR #234/#235/#236 → main `0bc11051`)
> **Priority:** P0 — block ops thật (shop không điều phối được shipper khi đơn lỗi/hủy giữa đường)
> **Created:** 2026-12-29
> **Master plan:** `docs/AI/tasks/comms_matrix/master_plan.md`
> **Effort:** 1–1.5 ngày
> **Gap ref:** G1 + G2 (comms audit 2026-12-29)
> **Gate 5:** KHÔNG — không chạm Domain (chỉ authorizer + UI embed)

## Problem

`OrderRealtimeAuthorizer` chỉ cho: assigned shipper, buyer (`Order.CustomerId`), guest device đặt đơn, `ConversationParticipant` rows. **Staff của `order.TenantId` bị deny** → chủ shop không chat với shipper đang giao đơn của mình, không subscribe tracking group, không đọc `GET location/{Order}/{id}/latest`.

Evidence: `3_CoreHub/Services/Adapters/OrderRealtimeAuthorizer.cs` — toàn bộ checks qua `userId`; không có branch staff-tenant.

## Design (đã verify code)

- `RealtimeIdentity.TenantId` = staff JWT `tenant_id` claim (`StaffJwtValidator.cs:89`) → có sẵn.
- `IRealtimeParticipantAuthorizer` có **tenant-aware overload** với default delegate về userId overload → `OrderRealtimeAuthorizer` chỉ cần **override overload 4-tham-số**, thêm 1 branch: `identity.TenantId == order.TenantId` → allow. userId overload giữ nguyên (customer/guest không có tenant).
- Staff gửi tin → `EnsureOrderParticipantsAsync` đã gọi `EnsureParticipantAsync(identity.UserId, identity.RoleCode)` và staff `RoleCode` tự resolve = `'Shop'` → participant đúng role, không cần sửa.
- Voice call: staff có participant row → context `chat` của voice service verify được **tự động** (SQL `chat` check 2 participants). Không cần code.
- Push groups: Order subject dùng shared group `Messaging(Order,id)` → staff subscribe nhận `ReceiveMessage` chung thread. (Khác Shop subject mới cần per-user group.)

## Implementation

### Phase 1 — Authorizer (nửa ngày)

- [ ] Override `CanAccessAsync(subjectType, subjectId, userId, tenantId, ct)` trong `OrderRealtimeAuthorizer`:
  1. Giữ toàn bộ logic userId hiện tại (shipper/buyer/participant/owner).
  2. Thêm branch cuối: `tenantId.HasValue && tenantId != Empty` → query `order.TenantId == tenantId` → allow. Log Debug khi deny.
  3. **Negative trước positive**: staff tenant khác → deny; customer token kèm tenantId lạ → không dùng tenantId branch (customer identity TenantId=null nên an toàn sẵn, nhưng test phải chứng minh).
- [ ] Điểm chạm DUY NHẤT: `3_CoreHub/Services/Adapters/OrderRealtimeAuthorizer.cs`. Không sửa interface, không sửa `RealtimeAuthorizerLookup`, không sửa hubs (cùng authorizer → `JoinConversation` + `JoinTracking` + `location/latest` + `conversations/{Order}/{id}` history đều mở cho staff đúng tenant **cùng lúc** — đúng ý đồ).

### Phase 2 — ShopERP UI entry (0.5–1 ngày)

- [ ] `Components/Pages/Orders/Detail.razor`: embed `RealtimeChatPanel` (SubjectType=`Order`, SubjectId=order id) trong section "Liên lạc" — render chỉ khi đơn có DeliveryTask hoặc Conversation tồn tại (tránh thread rỗng cho đơn POS không shipper). Check props của `RealtimeChatPanel` cần (SubjectType/SubjectId/token voice flags — xem ChatPanel shim KhachLink).
- [ ] Tracking: map tĩnh/poll `GET /api/realtime/location/Order/{id}/latest` + nút "Xem vị trí shipper" trên cùng section (đơn giản — poll 15s khi mở, không cần SignalR client trong ShopERP nếu chưa có; nếu có sẵn SignalR helper thì `JoinTracking` realtime thay poll).
- [ ] ShopInbox (optional Phase 2b): list thêm order-conversations có tin nhắn mới — CÓ THỂ tách card nhỏ nếu vượt scope.

### Phase 3 — Tests

- [ ] `OrderRealtimeAuthorizerTests` (mới hoặc mở rộng file test realtime hiện có):
  - Staff tenant == order.TenantId → allow (chat + tracking dùng chung 1 authorizer → 1 test đủ chứng minh cả 2 surface).
  - Staff tenant khác → deny.
  - Shipper/buyer/guest-device/participant paths → regression pass.
  - Staff trên đơn ĐÃ CÓ conversation → send message → participant row `RoleCode='Shop'` tồn tại (integration qua RealtimeController hoặc EnsureOrderParticipants path).
- [ ] Không cần test UI component (RealtimeChatPanel đã có coverage); manual RV đủ.

## Quyết định trong-card (flag nếu đổi)

| # | Câu hỏi | Quyết định mặc định |
|---|---|---|
| D1 | Buyer có thấy tin staff trong order thread? | ✅ **CHỐT 2026-12-29: CÓ** — shared thread 3-party (chuẩn marketplace). Không làm kênh staff↔shipper riêng. |
| D2 | Staff nào của tenant được vào? | Mọi staff JWT có tenant_id đúng — không phân biệt owner/staff (inbox Shop đã vậy). |
| D3 | Tracking cho staff: realtime hay poll? | Poll `location/latest` trước (đơn giản, không thêm SignalR client vào ShopERP); realtime nếu ShopERP đã có hub client sẵn. |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Staff thấy toàn bộ chat shipper↔buyer (privacy) | Product decision D1 — flag trong review trước merge |
| R2 | Tenant-aware overload bị gọi với tenantId=null trên đường cũ | Default delegate giữ nguyên — chỉ override thêm branch, không xóa |
| R3 | `Location/latest` leak cho staff tenant khác | Cùng authorizer → test negative cover |
| R4 | Voice: staff gọi buyer khi flag tenant ON | Đúng ý đồ — nhưng ghi chú ops (card #5) |
