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

## F9 cluster — FIXED & VERIFIED (commit 81ff1732, deployed 25/12 ~15:35)
- Retest order POS: fee 20k cả 2 phía SQLite+PG, CustomerId+session link đủ, configVersion=2 — positive-data PASS

## F10 (P1 — must-fix trước pilot): phí VIP vô hình trên POS + bill in
- Tổng tiền có cộng 20k nhưng không có dòng "Phụ thu dịch vụ ưu tiên" trên POS Payment.razor lẫn bill in
- Khách tại quầy thấy tổng cao hơn tổng món không lời giải thích — đúng điều gate kế toán muốn tránh
- Chỉ KhachLink checkout (khách tự order) render dòng phí. Batch fix cùng F1+F2 (display-layer)

## F11 (P3 tooling): dev-token không emit CustomerCreated sync event
- OTP path production không bị. QC workaround: insert outbox event thủ công vào SQLite

## F12 (P1 code drift): membership card UI gọi legacy /subscribe
- Legacy endpoint đọc config cứng PriorityMembership:MonthlyPriceVnd (chưa set + binary month/annual)
- Catalog DB đúng nhưng UI chưa migrate sang subscribe-plan → khách bấm đăng ký vé từ card = gãy price_not_configured

## F13 (deploy gap — chặn B4): Tingee credentials rỗng trên demo
- Tingee__ClientId/ClientSecret len=0 trong gateway container — chưa provision vào .env.demo
- BaseUrl đang trỏ UAT (uat-open-api.tingee.vn) không phải production
- B4 money-path không test được cho tới khi user provision credentials

## B5 negative cases — kết quả
| Case | Kết quả | Evidence |
|---|---|---|
| N1 checkin trước opt-in | ✅ PASS 403 priority_checkin_denied | |
| N2a idempotency cùng key | ✅ PASS cùng session existing:true | |
| N2b idempotency khác key | ✅ PASS dedupe open-session chặt, DB đúng 1 row | |
| N3 magic QR single-use | ✅ PASS consume#1 ok, consume#2 token_consumed | |
| N4 fake Tingee webhook | ✅ PASS 401 invalid_signature (cả no-sig lẫn garbage-sig) | /api/payments/tingee/webhook |
| N5 garbage bootstrap token | ✅ PASS token_invalid | |
| N6 open-redirect qua returnUrl onboarding | ✅ PASS — param dead, không lưu không render | |
| N7 open-redirect qua login returnUrl | ✅ PASS by code-review — PostLoginRedirect.Sanitize local-only | |
| N8 rate limiting | đang test — nghi vấn XFF/knownproxies no-op | |
| Orphan subscription rows sau payment fail | ✅ PASS — không có row thừa, rollback sạch | |

## F14 (P1 — pilot blocker vận hành): rate limiter partition sai — cả hệ thống share 30 write/giờ
- Evidence: burst 15 request với X-Forwarded-For GIẢ MẠO KHÁC NHAU từng request (9.9.9.1→15) vẫn 429 sau 3 request
- Nghĩa là partition key = IP của nginx ingress container, không phải client thật → TOÀN BỘ khách/tenant share chung 30 write/h cho mọi endpoint priority-write (opt-in, mode, check-in...)
- Pilot cafe có >30 checkin+optin/giờ toàn hệ thống = 429 hàng loạt
- Root cause: Program.cs ~2489 `KnownProxies = { }` + `KnownNetworks = { }` là collection-initializer RỖNG = no-op, comment ghi "Clear loopback restrictions" nhưng không clear gì cả → XFF không được trust
- Fix đúng: `options.KnownNetworks.Clear(); options.KnownProxies.Clear();` (trust nginx ingress có kiểm soát — XFF do chính nginx chain append)
- Lưu ý chiều ngược lại: hiện trạng cũng chặn spoof-bypass (tốt), nên fix phải đi kèm verify nginx là entry duy nhất
| N9 TTL expiry session | ✅ PASS — session hết hạn → check-in tạo session mới, cũ chuyển Expired/Timeout (lazy sweep đúng) | backdate test |
| N10 magic token expiry | ✅ PASS token_expired | backdate ExpiresAtUtc |
- Positive security notes: bootstrap token store dạng SHA256 hash không plaintext; webhook signature enforce; no orphan rows sau payment fail

## F15 (P0 money-path — FIXED trong ngày): Tingee signature không bao giờ đúng với payload tiếng Việt
- Root cause chain hoàn chỉnh:
  1. .NET JsonSerializer escape non-ASCII (\uXXXX) nhưng Tingee server canonicalize (parse+re-stringify raw unicode) trước khi verify HMAC → mọi payload có ký tự non-ASCII = 97 invalid signature
  2. Description subscription có em-dash "—" → luôn non-ASCII → payment link membership không bao giờ tạo được kể cả credentials đúng
  3. Bonus: orderRef "PS/GP/PG{guid:N}" = 34 ký tự > giới hạn 32 của Tingee → sẽ fail validation ngay sau khi signature xong
- Proven bằng probe trực tiếp: raw UTF-8 + sign raw = code 00 Success có checkout URL thật
- Fix: UnsafeRelaxedJsonEscaping cho serialize + CompactRef base64url(22 chars)
- QUAN TRỌNG: đây là bug tiềm ẩn production từ trước — mọi giao dịch Tingee qua gateway đều broken, không phải chỉ demo

## F16 (ops incident — root cause của cả chuỗi 502): IMAGE_TAG=dev sudo docker compose
- sudo strip env var → compose fallback image :latest (stale) thay vì :dev
- Container chạy image cũ thiếu hẳn priority membership controllers → fallback route → 502
- Che giấu bởi: nhiều endpoint priority tồn tại song song ở ShopERP nên fallback chain vẫn trả kết quả đúng → tưởng hệ thống khỏe
- Lesson: KHÔNG BAO GIỜ `VAR=x sudo docker compose` — phải `sudo VAR=x docker compose` hoặc bỏ sudo (vanan thuộc docker group)
- Cần thêm vào cd-deployment rules + có thể cả guard trong dev-watch/deploy docs

## F15b (P0 — layer 2 của F15, FIXED): decimal scale từ DB phá canonical form
- Sau khi deploy F15a (unicode), signature VẪN 97 → probe decisive 4 biến thể trên prod:
  - amount `50000` (integer) → **code 00 Success + checkout URL thật**
  - amount `50000.00` → 97 invalid signature (bất kể merchant)
- Root cause: PriceVnd đọc từ PG numeric(18,2) giữ scale 2 trong .NET decimal → serialize "50000.00"; Tingee canonicalize thành "50000" → lệch bytes
- Metering TingeePaymentClient ĐÃ biết rule này (comment verified prod 2026-11-19) và có CanonicalDecimalJsonConverter — nhưng gateway TingeeProvider viết sau không port theo → cùng một knowledge, 2 implementation, 1 cái bị miss
- Fix: port CanonicalDecimalJsonConverter sang TingeeProvider (commit b14c7952)
- Lesson: knowledge duplication giữa metering/gateway payment code — nên extract shared Tingee signing helper (debt)

## F17 (data — FIXED trên demo): PaymentProviderConfigs có MerchantId/ShopId = "RV-MOCK"
- Seed/mock từ đợt RV trước còn sót trong DB demo → payload create-link kèm merchantId "RV-MOCK" → Tingee reject 400 (merchantId must be numeric) ngay cả khi signature đúng
- Đã UPDATE NULL trên demo host → payload omit 2 key → master-merchant flow (probe B pass)
- TODO pilot: khi onboard sub-merchant thật phải dùng merchantId numeric do Tingee cấp; kiểm tra production DB có sót mock tương tự không

## Webhook registration (xong 2026-12-26)
- Endpoint `vanan-demo-priority` → https://api2-demo.timlathay.com/api/payments/tingee/webhook đã tạo trên baas.tingee.vn
- URL validation handshake PASS ngay lần đầu ("Đã xác thực") — chứng tỏ TINGEE_WEBHOOK_SECRET khớp credential có quyền webhook verification + server implement đúng encryptedToken protocol
- Scopes: Cổng thanh toán + QR code; status bật
- Lưu ý: copy button trong Devin browser không ghi system clipboard (Electron cô lập) — dùng monkeypatch navigator.clipboard.writeText intercept khi cần capture secrets

## F18 (ops trap — root cause lớp 6 của B4): webhook endpoint Tingee mặc định "Không cần chứng thực"
- Khi tạo webhook endpoint trên baas portal, section 4 "Cấu hình kiểu chứng thực" mặc định = Không cần chứng thực → Tingee gửi webhook KHÔNG kèm x-signature
- Server reject đúng nguyên tắc (unsigned webhook = untrusted) nhưng message "invalid signature or payload" che giấu nguyên nhân thật (header vắng hẳn)
- Capture tcpdump chứng minh: header x-signature vắng hoàn toàn, KHÔNG phải ký sai
- Fix trên portal: auth = API Credentials chọn credential ký + retry bật (timeout + 4xx/5xx, 3 lần cách 60s) — copy config của endpoint production
- Lesson: tạo webhook endpoint Tingee = checklist 4 mục (URL validate / scope / retry / auth credentials) — thiếu 1 trong 4 là chết lặng
- Bonus evidence từ capture: payload thật flat structure đúng parser hiện có, merchantId numeric, webhook-type=payment-link

## B4 final state (2026-12-26) — activation chain PASS đủ 4 tầng
- Payment Paid / Subscription Active (vé tuần đúng 7 ngày) / Membership Premium+Active / Credit wallet 50,000đ
- Recovery: replay signed webhook với orderRef + mã GD thật FT26360630732855 (payment xác nhận trên portal) — đi đúng code path production, idempotent
- Evidence gap cuối: webhook có chữ ký thật từ Tingee sau khi sửa config — probe 2k cuối

## Batch fix 2026-12-26 (commit 5c415b72) — F1+F2+F10+F12+F14 RESOLVED
- **F14**: ForwardedHeaders KnownProxies/KnownNetworks collection-init rỗng là no-op → Clear() thật. Verify trước fix: gateway container không publish port ra host (chỉ nginx publish :80) → XFF trust an toàn. Hậu quả cũ: toàn hệ thống share 30 write/h rate limit.
- **F12**: PriorityMembershipCard migrate legacy /subscribe → subscribe-plan (cheapest non-ticket catalog plan). Không còn price_not_configured.
- **F10**: phụ thu VIP render trên POS Payment.razor (DTO+row) + PrintBill.razor (bill in).
- **F1**: nav menu "Priority VIP" → /settings/priority (gate Priority_Enabled, Owner/SystemAdmin group).
- **F2**: /admin/users explainer banner — cần ≥1 nhân viên bật cờ VIP, không thì inbox trống.
- Còn treo: F3 (config v1 EffectiveTo), F11 (dev-token tooling P3), F6 (PWA stale SW), F7 (bảng đón khách), F8 (sharing consent trong check-in flow) — display/design layer đợt sau.

## UI upgrade đợt 1 (commit 7c1052ca) — conversion moment
- Plan picker rows → purchase cards: giá lớn + framing ~/ngày, badge "Đề xuất" cho vé entry rẻ nhất, Mua full-width, Tặng ghost link, benefit tick list.
- Check-in success → arrival theater: dark premium, SVG check vẽ stroke, tên cửa hàng (store-info public endpoint, fail-open), lời hứa "nhân viên đã được thông báo", lối về /priority thay dead-end.

## F14 round 2 (2026-12-26 — fix đúng sau verify thất bại): partition theo customer token
- Verify trên demo sau deploy round 1: burst direct nginx (bypass CF) cho kết quả chính xác
  30×200 rồi 429 (fixed window enforce đúng) NHƯNG IP spoof khác vẫn 429 → partition vẫn shared.
- Root cause round 2: **ForwardLimit mặc định = 1** — chỉ rightmost XFF entry (IP do nginx append)
  được middleware xử lý; client-supplied entries không bao giờ tới lượt. Clear() KnownNetworks
  là điều kiện cần nhưng không đủ. Per-IP đúng qua chain CF+nginx đòi hỏi nginx overwrite XFF
  (infra surgery — nginx map CF-Connecting-IP fallback remote_addr).
- **Quyết định pilot**: partition theo customer token (SHA256 truncated 16 hex) — endpoint
  priority-write đã customer-authenticated nên per-customer đúng ngữ nghĩa hơn, không spoof
  được, độc lập topology mạng. Fallback IP cho request không token (đa số 401 anyway).
- Lesson: rate limit verify phải bypass CF (CF có bot protection riêng — 429 của CF nhiễm test
  qua public domain); test decisive phải count chính xác ngưỡng 30 chứ không nhìn tương quan.
- CI hygiene: PaymentGatewayTests + T22d đỏ từ F15a/b (test staleness) — CD deploy bất kể CI
  nên miss. Đã fix cùng commit b1c68ba4, verified 39/39 local. **Rule mới: không bao giờ coi
  deploy xong khi CI đỏ — check `gh run list` trước khi tuyên bố PASS.**

## Case 5.3 PASS (2026-12-26, evidence: user screenshot)
- Staff chưa cờ VIP mở /priority/inbox → deny-state rõ "Khu vực nhân viên VIP — Bạn chưa được
  gắn phục vụ khách VIP", không lộ data khách. Menu vẫn hiện = discovery tốt.

## F19 (P3 cosmetic): nút refresh Priority Inbox leak text "arrow-clockwise"
- Icon class render thành visible text thay vì icon — xem screenshot 5.3.

## F14 VERIFIED PASS (2026-12-26 18:20, image round 2)
- QC token burst direct nginx: đúng 30×200 rồi 429 — fixed window 30/h/customer enforce chuẩn
- Token giả khác: 401 không phải 429 → partition tách biệt. Pilot blocker gỡ xong.

## F18 — Priority money-path UI không bao giờ render trên production (CRITICAL, latent)
- **Phát hiện**: 2026-12-26 visual RV sau deploy UI đợt 1 — plan picker/wallet/membership card hoàn toàn vắng trong DOM dù API trả 200 đủ data.
- **Root cause**: contract drift client/server. Gateway serialize enum dạng STRING (`JsonStringEnumConverter` global, 2_Gateway/Program.cs) — vd `"level":"Premium"`, `"expiryPolicy":"ExpiresWithDuration"`. KhachLink client models khai báo `int` + `_jsonOpts` không có enum converter → STJ throw JsonException → catch fail-open → component ẩn im lặng.
- **Evidence**: production response `/api/v1/priority/membership/me` trả string enums; DOM test không có bất kỳ testid plan/wallet nào; `blazor-error-ui` hidden (không crash — fail silent by design).
- **Impact**: khách KHÔNG THỂ mua VIP qua UI từ trước tới nay — B4 chỉ pass vì drive bằng API trực tiếp. Money path UI chết hoàn toàn. Fail-open pattern che giấu bug: không error log nào surfaced (LogDebug).
- **Fix**: mirror enums client-side (names khớp Domain.cs) + JsonStringEnumConverter trong _jsonOpts; test T22 mock cập nhật string format.
- **Bài học systemic**: (1) fail-open + LogDebug = bug — cân nhắc LogWarning cho deserialization failure; (2) CatalogHttpService đã từng hit và fix đúng pattern này (có comment) nhưng knowledge không lan sang Priority services — cùng dạng debt như F15 canonicalization; (3) các Priority service khác (concierge/credentials/privacy/onboarding) cần audit cùng lỗi — chưa audit hết.
- **Minor phát hiện kèm**: wallet balance QC customer vẫn 50k sau check-in theater — cần xác minh burn flow (chưa rõ burn lúc nào).

### F18 VERIFIED (2026-12-26 ~21:05 +07)
- Deploy `d8b8d06e` xong: DOM có đầy đủ `plan-picker`, `plan-option/badge/buy/gift-vip-*` (3 plans), `membership-card` (+ "Đăng ký Premium"), wallet card "Nạp credit VIP" — lần đầu tiên money-path UI render trên production.
- Visual RV đợt 1a đồng thời PASS: badge "ĐỀ XUẤT" trên vip-ticket-week, giá 50.000đ + framing "≈7.143đ/ngày", benefit checkmarks, "Mua gói này" full-width, "Tặng người thân" ghost.
- T27/T28 flake phân loại xong: load-induced (WaitForAssertion 5s timeout khi máy đang build song song); baseline + post-fix đều 11/11 khi máy rảnh. Không phải regression. Debt: nâng timeout hoặc retry cho hub tests.

## F20 (P1 — money-path silent loss): check-in burn events mất giữa outbox→NATS (3/3 phiên sau 12-24)
- **Phát hiện**: 2026-12-26 khi truy wallet QC customer — session `705e9c16` (Qr, Acknowledged 10:31 UTC)
  không có burn ledger. Mở rộng: cả 2 phiên 12-25 (`87cfc83d`, `8e68f94a`) cũng không burn.
  Burn duy nhất từng xảy ra: -20.000đ 12-24 (session `a0a3f48c`, fee cũ).
- **Điều tra**: outbox row Status=2 Processed 10:31:37 (publish "OK"); subject build đúng
  `vanan.shoperp.priority.check.in.completed`; subscriber subscribe `...check.in.>` khớp;
  config fee=10k + credit 50k + chưa process → mọi precondition pass.
- **Decisive evidence**: `ProcessedSyncEvents` chỉ ghi eventId `6582664b` lúc 14:16:46 —
  chính là republish thủ công của agent (nats-box), KHÔNG phải 10:31 → event gốc
  chưa bao giờ tới gateway. Republish → burn chạy ngay: -10.000đ, ledger entry + log
  "VIP burn: session ... charged 10000đ" → **burn pipeline hoàn toàn đúng, lỗi ở delivery**.
- **Root cause class (F20)**: `NatsEventPublisher.PublishAsync` return CompletedTask khi
  `!IsConnected` (skip silently) → `NatsSyncWorker` mark Processed → event mất vĩnh viễn.
  Core NATS fire-and-forget không durable → bất kỳ gap delivery nào (publisher disconnect
  thoáng qua, subscriber chưa kịp subscribe, restart overlap) = mất event không retry.
  Không xác định được phía nào gãy đúng 10:31:37 (container/log cũ đã recreate) —
  nhưng ít nhất 3 lần miss liên tiếp cho thấy có cửa sổ chết thực sự, không phải flake đơn lẻ.
- **Hệ quả kèm**: staff realtime alert (notify subscriber) cùng mất — inbox vẫn hiện session
  vì DB-driven nên bề ngoài không ai nhận ra fan-out chết.
- **Fix**: NatsSyncWorker gate `_publisher.IsConnected` — trước batch (bỏ qua, giữ pending)
  và sau publish (không mark Processed khi connection rơi giữa chừng → retry poll sau;
  republish an toàn vì consumers dedup: ProcessedSyncEvents + ledger idempotency).
- **Debt**: (1) cân nhắc JetStream durable consumer cho money events (NATS server đã bật
  jetstream:true); (2) non-Burned outcomes (NoFee/NoCredit/AlreadyProcessed) không log —
  reconcile mò bằng ledger gap; (3) audit đối chiếu session↔burn định kỳ (settlement phase).

## F21 (P1 visual): Priority elevation scope thiếu ::deep — card trắng + text kem = trắng-on-trắng
- **Phát hiện**: user báo "khó đọc chữ" trên /priority production — membership card + wallet
  section render nền trắng với chữ kem (#F8F5EA) gần như vô hình.
- **Root cause**: `PriorityElevationScope.razor.css` dùng descendant selectors thường
  (`.vanan-priority-elevation .card`) — Blazor scoped CSS gắn attribute vào mọi selector
  segment → rule chỉ khớp elements cùng component, KHÔNG lan sang child components
  (PriorityMembershipCard/PriorityWalletCard/...). `.card` rơi về Bootstrap default trắng,
  còn text vẫn inherit màu kem từ wrapper → trắng-on-trắng. Vars map (--bs-*) vẫn cascade
  đúng nên buttons có màu accent — che giấu bug một phần.
- **Fix**: toàn bộ descendant rules → `::deep` (theo đúng intent gốc của scope).
- **Bài học**: mọi scoped CSS định style cho descendant components bắt buộc ::deep;
  verify visual trên production, không chỉ DOM presence.

## F22 (P2 UX): 401 token hết hạn hiển thị "Không tạo được link thanh toán" — sai ngữ nghĩa
- **Phát hiện**: user bấm "Mua gói này" 21:52 +07 → server trả 401 (customer token hết hạn)
  → client rơi vào generic error "Không tạo được link thanh toán" (đọc như lỗi payment).
- **Evidence**: gateway log `subscribe-plan → 401` 14:52:29 UTC; response
  `{"error":"Token không hợp lệ hoặc đã hết hạn."}` → Error không match switch → generic.
- **Fix**: SubscribePlanAsync + SubscribeAsync detect 401/403 → Error="unauthorized" →
  picker hiện "Phiên đăng nhập đã hết hạn — đăng nhập lại rồi mua tiếp."
- **Debt**: silent refresh+retry qua RefreshTokenAsync (sliding renewal đã có) — cần
  session service sở hữu token để propagate lên hub. Cũng nên xét pilot-limitation UX:
  member active vẫn thấy nút Mua → click mới biết already_subscribed.
