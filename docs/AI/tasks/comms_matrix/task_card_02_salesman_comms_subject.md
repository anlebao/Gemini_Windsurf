# Task Card #2: Salesman comms — kênh tư vấn khách do mình giới thiệu

> **Status:** ✅ MERGED 2026-12-29 (PR #235 → main `58070cec`) — Q1 = YES, spam-gate `ReferredCustomerId != null`
> **Priority:** P1 — feature mới, không phải bug
> **Created:** 2026-12-29
> **Master plan:** `docs/AI/tasks/comms_matrix/master_plan.md`
> **Effort:** 2 ngày
> **Gap ref:** G3 (comms audit 2026-12-29)
> **⚠ Gate 5:** `RealtimeSubjectType.Salesman=5` (additive enum — Domain change, cần tech-lead approval; precedent: `ShipperBond=16`)

## Problem

Salesman (CTV marketing, `CommunityRole.Salesman`) không có kênh comms nào: không subject type, không authorizer, không UI. Nếu mô hình cộng đồng muốn salesman tư vấn/chăm khách do mình giới thiệu (referral), hiện không có đường nào trong platform.

## ❓ Q1 — PRODUCT DECISION → ✅ CHỐT 2026-12-29: CÓ

**Salesman ĐƯỢC nhắn cho khách họ giới thiệu.** Build card này (subject `Salesman`).

Spam-mitigation đi kèm (bắt buộc trong impl): chỉ cho nhắn khách **đã từng mua qua referral của salesman đó** (referral tồn tại + ít nhất 1 order attributed) HOẶC khách opt-in bằng cách reply lần đầu — quyết cụ thể trong implementation review; mặc định chọn "referral tồn tại" vì đơn giản và ít friction hơn.

## Design đề xuất (khi Q1 = CÓ)

### Subject model

- `RealtimeSubjectType.Salesman = 5` — SubjectId = **`SalesReferral.Id`** (neo vào quan hệ giới thiệu thật, không phải pair user mơ hồ). 1 referral → 1 conversation; salesman + referred customer là 2 parties.
- `SalesmanRealtimeAuthorizer`: allow nếu `userId == referral.SalesmanId` (via CommunityRole sales link) hoặc `userId == referral.CustomerId`. Staff tenant của referral → optional (khuyến nghị CÓ — shop chủ referral xem được, cùng pattern card #1).
- Conversation tạo lazy khi tin nhắn đầu gửi (giống Shop create-first path trong `SendMessage`), participants stamp tự động.
- `RealtimeSubjectResolver`: resolve tenant của referral → `referral.TenantId` cho metering/persistence.
- Đăng ký keyed DI trong `Program.cs` (pattern `AddKeyedScoped<IRealtimeParticipantAuthorizer>` như Order/Shop).

### Bonus tự có

- Voice call context `chat` verify qua ConversationParticipants → **hoạt động ngay** khi flag tenant ON.
- History/read/actions endpoints dùng chung → không code thêm.

### UI

- KhachLink `/community/messages`: section "Tư vấn viên" — thread salesman ↔ customer (customer side thấy tên salesman, salesman side thấy list khách của mình).
- Salesman side list: `GET api/realtime/my/conversations` đã trả theo participant → chỉ cần filter/render, không endpoint mới.

## Implementation checklist

- [ ] Domain: `RealtimeSubjectType.Salesman=5` + comment semantics (SubjectId = SalesReferral id)
- [ ] `SalesmanRealtimeAuthorizer` + registration + `RealtimeSubjectResolver` tenant branch
- [ ] `SendMessage` create-first path cho Salesman (reuse Shop branch pattern — generalize?)
- [ ] Opt-in gate (nếu Q1 chọn consent): `ConversationParticipant.IsActive=false` until customer replies lần đầu? — quyết trong review
- [ ] UI thread + list (KhachLink)
- [ ] Tests: authorizer allow/deny, lazy-create, privacy (salesman A không vào được referral của salesman B), voice-context verify bằng SQL test
- [ ] Docs: user-guide community — thêm flow "salesman tư vấn"

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Salesman spam khách | Opt-in / chỉ khách đã mua qua referral · rate-limit SendMessage đã có sẵn? verify |
| R2 | Subject enum additive nhưng SQL `chat` voice split_part theo SubjectType string — Salesman phải thêm vào Conversation.SubjectType persisted | Verify SQL `chat` không cần đổi (nó so theo `c."SubjectType"` text — enum mới tự match) |
| R3 | SalesReferral link qua `SalesmanCode` không phải id | Authorizer resolve referral → CommunityRole/Salesman entity — check thực tế schema khi implement |
