# QC Report — Vạn An Priority E2E trên môi trường demo

**Ngày:** 2026-12-28 · **Phạm vi:** chạy lại toàn bộ nghiệp vụ theo `docs/guides/priority-user-guide.md` cho 4 vai (Customer/Staff/Owner/SysAdmin) trên demo (`*-demo.timlathay.com`, 16 containers).
**Mode:** QC_TEST — observe + record, không sửa code. Config tạm thời (dev-token window, price-config window, flag flips) đã revert hết sau test.
**Lưu ý lệch phiên bản:** demo deploy từ nhánh `develop`/`feature/vip-silo` — **PR-D (VipStaffAssignment) chưa merge vào `main`**. Mọi check code liên quan VIP flag dùng nhánh `develop` làm chuẩn.

## Kết quả PASS đã verify

| Luồng | Bằng chứng |
|---|---|
| Entry `priority-demo` 302→`/priority`, hub 200, auth boundary 401 | curl public domain |
| Opt-in consents + Priority Mode | POST opt-in 200 (sau khi gửi đủ required grants) |
| Check-in QR → session `1ad35e40` (TTL 4h), dedupe `existing:true` | API + DB `PriorityVisitSessions` |
| `me/experience` elevation PriorityPremium + capabilities | API |
| Presentation-pass: mint → staff scan → deduped + masked name `R***`; pass thứ 2 hết hạn đúng TTL 120s → `410 PASS_EXPIRED` | API Gateway + staff API |
| Sharing grants 4 loại → mini-profile nâng cấp từ "Khách Priority" → tên+tier+điểm | staff inbox API |
| Inbox → Tiếp nhận → Acknowledged → "Tạo order" → POS `prioritySession` prefilled → order `01a2baa5` | UI browser owner session |
| **Money math**: SubTotal 35185.19 + VAT 2814.8152 + PriorityServiceFee **20000** (config v2) = 58000 | SQLite `Orders` |
| Concierge intent `media:audio` → grant routed đúng VIP staff `staff@vanan.vn`, TTL ~10', voiceContextType=priority | API |
| Privacy: settings GET/PUT, access-history có audit rows thật, export đủ profile | API |
| Privacy request: create (SLA 72h OnTrack) → self-cancel → Closed | API |
| Flag OFF (`Priority_Enabled=false`) → check-in `403 priority_checkin_denied`, capabilities tắt | API round-trip |
| Accountant gate: revoke confirm → `AccountantConfirmedAt=NULL` (fee dừng) → re-confirm → restore | UI + SQLite `TenantPriorityConfigs` |
| Membership subscribe → Tingee UAT `checkoutUrl` (300k/30d); `subscribe-plan` → 50k/7d theo catalog | API (dừng ở redirect) |
| `GET membership/plans` trả catalog đúng (kể cả plan riêng tenant `rv-silo-tuan` 45k) | API |
| SysAdmin pages SSR 200: tenants, partner-networks, credential-issuers, privacy-requests, metering/packages, metering/rate-cards, metering/topups, audit-trail, tenant-registrations, priority-mechanisms | curl + sysadmin cookie |
| Check-out customer → session `Completed`, `activeSession=null` | API |
| Sharing grant revoke mid-session → mini-profile mất dữ liệu category đó ngay | API |

## Bugs — CODE

| # | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| C1 | **Cao** | `PUT /api/shop/settings/features` chỉ `[Authorize]` — **không role-gate**. JWT role **Staff** đã PUT thành công (200) → staff bất kỳ đổi được mọi feature flag của tenant, gồm `priority_Enabled` | Live: staff JWT PUT off/on 200; `ShopSettingsController.cs` |
| C2 | **Cao** | **PR-D "phân luồng cứng" chỉ ở tầng UI+notification** — staff `phucvu@van.vn` (không VipStaffAssignment) gọi `GET /api/v1/priority/staff/inbox` vẫn nhận 200 kèm **đầy đủ mini-profile khách**; `POST acknowledge` đi qua auth tới business check (409 ALREADY_ACKNOWLEDGED, không phải 403). API không gọi `IsEligibleAsync` | Live test + `PriorityStaffController.cs` (develop) |
| C3 | Trung | `priority_StaffAssistedOnboarding_Enabled=false` nhưng panel "Đăng ký VIP tại quầy" vẫn hiển thị đầy đủ trên `/counter/customer-context` (plans + ô tặng VIP). Flag **write-only** — không đoạn code nào đọc nó (panel chỉ check `Priority_Enabled`) | Browser + `PriorityOnboardingPanel.razor` `_visible` |
| C4 | Trung | Hai đường subscribe khác nguồn giá: `POST membership/subscribe{period}` đọc config `PriorityMembership:*PriceVnd` (demo chưa set → `price_not_configured`), còn `subscribe-plan{planCode}` đọc `PriorityPlanCatalogs`. Drift giá catalog↔charge nếu config lệch seed | Live: subscribe fail → subscribe-plan OK 50k |
| C5 | Trung | Hai pending subscription chồng lên 1 membership (a9226b64/300k + a07aa114/50k) — không có guard "1 pending/customer" | PG `PrioritySubscriptions` |
| C6 | Trung | Access-history `fieldsAccessed` thiếu `Preferences` dù grant đang Active (log ghi `BasicProfile,VisitHistory,LoyaltySummary`, outcome `Partial`) — audit không khớp dữ liệu thực tế được share | `GET privacy/access-history` |
| C7 | Thấp | Bảng "Lịch sử version" render chữ **literal** `v@h.Version` — Razor parse `v@h` như email-pattern. Fix: `v@(h.Version)` | `PrioritySettings.razor:137` (develop) + UI |
| C8 | Thấp | `TotalAmount=58000.0052` — lẻ 0.0052đ từ VAT-inclusive math trong đơn có phụ thu | SQLite `Orders` |
| C9 | Thấp | `me/experience` vẫn trả `isPriority:true, canUsePriorityHub:true` khi tenant flag OFF (caps khác tắt đúng) → khách thấy hub "có Priority" nhưng mọi action bị deny | Live flag-off round-trip |
| C10 | Thấp | Sai path `/priority/sessions/check-in` → 502 (YARP fallback→khachlink) thay vì 404 — debug khó | Gateway log `fallback-route` |
| C11 | Thấp | `POST check-out` bắt buộc `sessionId` dù khách chỉ có 1 phiên active — friction nhỏ | 400 "tenantId and sessionId are required" |
| C12 | Thấp | Concierge `media:"voice"` → `invalid_request`; giá trị hợp lệ `audio`/`video` | Live |
| C13 | Thấp | Privacy-request create: sai tên field (`requestType` thay `type`) → lỗi `"Invalid or unknown privacy request type: ."` (interpolation rỗng, khó hiểu) | Live |
| C14 | Thấp | Modal "Xác nhận checklist kế toán trưởng" — click pointer 2 lần không register trong automation, phải dùng accessibility press (có thể vấn đề overlay) — cần kiểm tra lại thủ công | Browser automation |
| C15 | Thấp | `GET /api/v1/priority/sessions/active` trả 400 khi thiếu tenantId thay vì 401 nhất quán | B1 smoke |

## Bugs — GUIDE (đã patch trong `priority-user-guide.md`)

| # | Chỗ | Sai → Đúng |
|---|---|---|
| G1 | §2.1 | Required consents ghi `Presence/ProfileSharing/Personalization` → thực tế required = **`IdentityProcessing` + `Presence` + `ProfileSharing`**; Personalization là optional (thiếu → 422) |
| G2 | §2.5 | "QR check-in cá nhân (TTL **10 phút**)" → TTL thực **120 giây** (`ttlSeconds:120`, code const) |
| G3 | §5.5 | `/admin/metering-packages` + `/admin/metering-ratecards` → `/admin/metering/packages` + `/admin/metering/rate-cards` (404 vs 200) |
| G4 | §5.1 | "tenant detail → Toggle Priority_Enabled" → TenantDetail **không có** toggle; flag bật tại tenant `/settings/shop-features` (owner), mechanism toggles ở `/admin/priority-mechanisms` |
| G5 | §4.2 | Liệt kê "Notification policy", "Zone config" — không tồn tại trên `/settings/priority`. Page thực tế: fee mode + preview, version history, xác nhận kế toán trưởng, AI assist, phí check-in credit, giảm member năm |
| G6 | §2.6 | "chat/voice/video" → media API là `audio`/`video` |

## Design friction / bất tiện / câu hỏi mở

| # | Mô tả |
|---|---|
| D1 | Mini-profile generic ("Khách Priority") tới khi khách **tự** tạo sharing grant — opt-in không auto-grant BasicProfile. Staff check-in xong vẫn không biết tên khách nếu khách chưa vào privacy dashboard. Đề xuất: opt-in hỏi luôn BasicProfile share, hoặc guide ghi rõ bước này |
| D2 | Phí check-in credit (`VipCheckinFeeVnd=10k`, giảm 15% member năm) đang cấu hình nhưng khách **không wallet → check-in miễn phí** — chưa rõ có đúng ý đồ (fail-open) hay là lỗ hổng doanh thu |
| D3 | `price_not_configured` khi `PriorityMembership:*PriceVnd` chưa set — demo gap (đã verify bằng config window tạm, đã revert). Deploy runbook nên liệt kê env này hoặc deprecate `subscribe{period}` cho `subscribe-plan` |
| D4 | `credentials/my` rỗng — luồng VPC credential (§2.8/§3.4) chưa test được vì cần issuer + 2 vault docs Verified; chưa phủ trong pass này |
| D5 | Metering usage (`priority.checkin`, `priority.membership`) chưa verify — job monthly batch; keys `Metering__CallerKey` có trong env |
| D6 | `demo.timlathay.com`, `voice-demo`, `live-demo` trả 404 — chỉ cosmetic domain map |
| D7 | `/Login` redirect trả `Location: http://` (downgrade scheme) — check lại HSTS trước production |
| D8 | `PriorityStaffCheckinAudits` (PG) rỗng sau 2 scan — audit scan ghi ở SQLite/outbox, chưa locate bảng đích (open item nhỏ) |
| D9 | Tingee checkout URL dùng token base64 trong query — không verify được hết hạn/reuse mà không thanh toán thật |

## Đề xuất ưu tiên trước pilot

1. **C1+C2 (security)**: thêm `Roles="Owner"` (hoặc policy) cho `PUT features`; enforce `IsEligibleAsync` trong staff inbox + mutations (acknowledge/assign/complete) — không chỉ UI.
2. **C3**: gate `PriorityOnboardingPanel` + endpoint onboarding bằng `StaffAssistedOnboarding_Enabled`.
3. **C4+C5**: chọn 1 nguồn giá (catalog), deprecate `subscribe{period}`; guard 1 pending sub/customer.
4. **C6**: audit `fieldsAccessed` ghi đúng categories thực tế (gồm Preferences).
5. **C7**: fix `v@(h.Version)`.

## Test artifacts để lại trên demo

- Customer `c10f2d2c` "RV Test Customer": session Completed, grant Preferences đã revoke (3 còn lại Active), 2 pending subscriptions (300k + 50k — chưa thanh toán), privacy request đã cancel.
- Order `01a2baa5` pending (38k + 20k phí VIP).
- Concierge grant hết hạn tự nhiên. `VipCheckinFee` config giữ nguyên. Flags restore: `Priority_Enabled=true`, `StaffAssistedOnboarding=false` (giá trị gốc).
- Config windows đã đóng: dev-token (404 ✓ trước đó), `PriorityMembership__*PriceVnd` đã gỡ + gateway recreate về compose gốc.
