# QC Findings Log — đợt test 2026-12-25 (live capture)

## F1 — P1 code bug: nav thiếu link settings
`/settings/priority` không có link trong nav menu — owner phải gõ URL tay. Evidence: user report B2.

## F2 — P2 design friction: toggle VIP không giải thích
`/admin/users` toggle VIP không có mô tả — owner không hiểu cờ là gì. Onboarding blocker thực tế: không flag thì inbox trống. Evidence: user report B2.

## F3 — P2 suspected code bug: config v1 không đóng EffectiveTo
Sau khi tạo v2 (FixedPerVisit 20k), v1 (5%) vẫn EffectiveTo NULL dù TenantPriorityConfigService.UpsertConfigAsync có logic CloseAt. Invariant audit bị vi phạm, functionally che bởi resolution lấy version mới nhất. Cần reproduce. Evidence: PG query B2 verify.

## F4 — guide bug (đã fix): sai domain
Checklist ghi diemthuong2-demo, đúng là app2-demo.timlathay.com.

## F5 — P1 code bug (FIXED live, spine-blocker): CORS thiếu origin
`priority-demo.timlathay.com` không có trong Cors:StaticOrigins của Gateway → mọi API call từ vanity domain bị browser block → check-in báo "Dịch vụ tạm gián đoạn". Fix: commit ccf1bf5a. Deploy gap của PR-A — không có trong config gốc.
- Incident kèm theo: agent recreate container sai chuẩn (thiếu --env-file, artifacts mount stale) ~30 phút downtime demo. Bài học vận hành ghi trong report cuối.

## F6 — P1 design/deploy: PWA stale service worker → ERR_FAILED
App đã cài trên Android chết ERR_FAILED sau deploy mới (SW cache WASM cũ, asset mất), tự hồi sau vài phút khi SW update. Với pilot: khách quen quét QR đúng lúc vừa deploy thấy app chết. Cần cache-busting/SW strategy. Evidence: screenshot 13:42 + nginx log SW fetch 200 lúc 13:46:55.

## F7 — P1 design friction: trang Bảng đón khách không truyền tải workflow
`/counter/customer-context` trộn 4 chức năng (quét QR, bán VIP tại quầy, khách vừa ghé, tra ngữ cảnh) không có câu chuyện vận hành. Nhân viên không trả lời được "khách VIP check-in rồi, TÔI LÀM GÌ?". Không liên kết Priority Inbox. Evidence: screenshot user 13:52 + quote.
- Note phụ: "Anh Dại Ca · lần thứ 4" = CRM nội bộ quán (không cần consent), khác với platform mini-profile (cần consent+grant) — hai nguồn hiển thị lẫn không phân biệt.

## F8 — P1 design gap: check-in flow không bao giờ xin sharing consent
PriorityCheckIn.razor (150 dòng) zero reference tới consent/sharing/optin. Khách cũ quét QR check-in → staff KHÔNG BAO GIỜ thấy profile trừ khi khách tự mò vào privacy settings. Enforcement fail-closed đúng thiết kế (SharingGrants=0 → hiển thị rỗng) nhưng không có path nào dẫn khách tới việc grant → giá trị cốt lõi của spine (staff thấy preference VIP) không bao giờ xảy ra qua đường check-in chính. Chỉ magic onboarding PR-B mới có opt-in consent. Evidence: code read + SharingGrants count=0 + CustomerConsents ScopeTenantId NULL.

## Verify PASS có evidence (positive-data)
- B1: 6/6 API probes PASS — plans trả đúng 3 gói 50k/300k/1.9tr
- B2 server: Priority_Enabled ON, fee config v2 FixedPerVisit 20k append-only, 3 VIP flags active
- B3.1: check-in tạo session 8E68F94A — Method Qr, TTL đúng 4h, idempotency key đúng format
- B3.2/3.3: inbox realtime hiển thị phiên; Acknowledge 06:25:39 + Assign 06:26:39 bởi owner D6E885BB ghi đúng DB
- Shared-profile fetch 200 nhưng rỗng — fail-closed ĐÚNG thiết kế (xem F8)

## F9 — P0/P1 money path seam cluster (FIXED in-session, spine-blocker exception)

Evidence chain (order 01a2ac09, 2026-12-25 07:10):
- SQLite canonical: session link CÓ + CustomerId CÓ — POS wiring đúng
- Customers.PriorityEnabled trong SQLite = NULL (PG=true) → eligibility gate fail im lặng
- PG replica: mất CustomerId + PrioritySessionId — sync strip fields
- Chiều ngược: order checkout PG→SQLite cũng mất link

### Root causes + fixes (commit pending)
1. **F9a (P0)**: opt-in gate phụ thuộc replica flag không sync. FIX: OrderService.ApplyPriorityServiceFeeIfEligibleAsync — order đã link session ⇒ opt-in (session chỉ tồn tại khi check-in gate đã require opt-in server-side). + LogWarning khi fee không áp dù có session link (chống silent skip) + dùng order.PrioritySessionId thay command.
2. **F9b (P1)**: Gateway DataSyncSubscriber.SyncOrderCreatedAsync hardcode customerId=null + không parse priority fields. FIX: parse CustomerId (chỉ link khi customer tồn tại PG — walk-in stub không có counterpart) + parse/apply 3 priority fields.
3. **F9c (P1)**: payload OrderCreated thiếu 3 fields (shared OrderService — ảnh hưởng cả 2 chiều). FIX: thêm PrioritySessionId/PriorityServiceFee/PriorityServiceFeeConfigVersion vào payload. + ShopERP OrderSyncSubscriber parse/apply defensive.

### Debt notes (không fix đợt này)
- CalculateTotals() không bao gồm PriorityServiceFee trong formula — hiện an toàn vì chỉ gọi 1 lần trong Order.Create trước Apply, nhưng fragile: bất kỳ caller tương lai nào cũng wipe fee khỏi TotalAmount trong khi column vẫn lưu → data inconsistency.
- Service-level unit test cho F9a gate còn thiếu (constructor wiring nặng) — verify đợt này bằng live E2E positive-data.
- F3 sync gap: v1 EffectiveTo closure không replicate PG (canonical SQLite đúng) — nguyên nhân chưa xác định, có thể cùng class với F9b/c (config sync payload).
- Gateway resolver discards POS-attested PrioritySessionId by design (anti-fraud) — hiện không cắn vì POS tạo local, nhưng latent nếu POS order bao giờ route qua gateway checkout.
