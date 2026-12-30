# Priority VIP — QC Test Execution Report (đợt 2026-12-25/26)

> Deliverable theo `docs/AI/plans/priority-vip-qc-test-plan.md` §7.
> Status: DRAFT — còn chờ staff-side cases (5.3/5.4/5.6) + RV verify batch fix sau deploy.

## 1. Tổng quan kết quả

| Nhóm | Phạm vi | Kết quả |
|---|---|---|
| B3 spine happy path | POS fee 20k 2 phía DB, session flow, opt-in gate | ✅ PASS (sau fix F9 cluster in-session) |
| B4 money path Tingee | Link thật → payment thật 50k → webhook → activation 4 tầng | ✅ PASS (sau fix F15/F15b/F17/F18) |
| B5 negative | N1-N10 idempotency/single-use/webhook/expiry/rate-limit | ✅ 10/10 PASS |
| B5 staff-side | 5.3 deny-state inbox, 5.4 bỏ cờ giữa chừng, 5.6 hết ca trực | ⏳ CHỜ — cần staff login manual |
| B6 thiết bị thật | QR giấy/NFC ánh sáng quán | ⏳ chưa thực hiện |

## 2. Khai báo giao dịch production (§8 plan)

| Trường | Giá trị |
|---|---|
| Mã giao dịch Tingee | FT26360630732855 |
| Số tiền | 50.000đ |
| Gói | vip-ticket-week (hạn đến 02/01/2027 theo DB — kiểm chứng vé 7 ngày + rollover?) |
| Probe bổ sung | 2 x 2.000đ (capture webhook payload chữ ký thật) |
| Tài khoản khách test | QC customer 1b134512-a076-4a64-8963-079f705d2777 |
| Xử lý sau test | Subscription giữ nguyên — chi phí validation pilot đã duyệt |

## 3. Bug findings — phân loại & trạng thái (chi tiết: qc-assets/B3-findings-log.md)

### P0 — money path (TẤT CẢ ĐÃ FIX)
| # | Finding | Loại | Trạng thái |
|---|---|---|---|
| F9 cluster | seam SQLite↔PG thiếu CustomerId/PrioritySessionId — fee chỉ áp 1 chiều | code bug | ✅ FIXED in-session 81ff1732 |
| F15 | .NET unicode escaping `\uXXXX` phá HMAC Tingee — mọi payment có mô tả tiếng Việt broken | code bug | ✅ FIXED a5e6e534 |
| F15b | decimal(18,2) từ DB serialize 50000.00 ≠ canonical 50000 → invalid signature | code bug | ✅ FIXED b14c7952 (byte-level verified) |

### P1 — spine vận hành
| # | Finding | Loại | Trạng thái |
|---|---|---|---|
| F14 | Rate limiter partition sai — 2 lớp: XFF no-op + ForwardLimit=1 | code bug | ✅ FIXED round 2 b1c68ba4 (partition theo customer token) — chờ deploy verify |
| F12 | Membership card gọi legacy /subscribe → price_not_configured | code drift | ✅ FIXED 5c415b72 — chờ deploy verify |
| F10 | Phụ thu VIP vô hình trên POS + bill in | code bug (display) | ✅ FIXED 5c415b72 — chờ deploy verify |
| F1 | Nav thiếu link /settings/priority | code bug | ✅ FIXED 5c415b72 |
| F5 | CORS thiếu origin | deploy config | ✅ FIXED live trong đợt |
| F17 | RV-MOCK merchant trong PaymentProviderConfigs | data | ✅ FIXED trên demo host |
| F18 | Tingee webhook endpoint default "không chứng thực" → webhook không chữ ký | ops trap | ✅ FIXED portal config + checklist ops |

### P2/P3 — còn treo (không block pilot theo tiêu chí §9)
| # | Finding | Đề xuất |
|---|---|---|
| F2 | Toggle VIP không giải thích | ✅ FIXED 5c415b72 (explainer banner) |
| F3 | Config v1 không đóng EffectiveTo | triage đợt sau |
| F6 | PWA stale service worker | design — cần versioned SW strategy |
| F7 | Bảng đón khách không truyền tải workflow | design friction — patch guide |
| F8 | Check-in flow không xin sharing consent | design gap — cần quyết định product |
| F11 | dev-token không emit CustomerCreated | P3 tooling |

## 4. Go/No-Go assessment (theo criteria §9 — chốt trước không xô lệch)

**Tiêu chí NO-GO trigger:** money path fail · single-use fail · consent enforcement fail · phân luồng cứng fail · fee áp sai.

**Đánh giá hiện tại — GO CÓ ĐIỀU KIỆN (dự kiến):**
- ✅ Money path B4 PASS end-to-end với payment thật — không trigger nào ở money path
- ✅ Single-use token N1/N2 PASS
- ✅ Consent enforcement PASS (B5)
- ✅ Fee áp đúng 2 phía DB (B3)
- ⏳ Phân luồng cứng (5.3) — CHỜ staff-side verify; nếu fail = NO-GO theo criteria

**Điều kiện vận hành bắt buộc trước pilot:**
1. Owner PHẢI flag ≥1 nhân viên VIP tại /admin/users (PR-D hard routing — inbox trống nếu không)
2. Tingee webhook endpoint: checklist 4 mục khi tạo endpoint mới — URL validation / event scope / retry / **auth credentials** (F18)
3. Deploy image phải verify `docker inspect` đúng tag — KHÔNG dùng `VAR=x sudo docker compose` (F16)
4. Rate limit post-F14: verify client IP partition thật trên demo trước pilot

**Known issues có workaround (không block):**
- F6 PWA stale: workaround hard-refresh / xóa cache khi update
- F7/F8: patch user guide
- F3: config version drift — không ảnh hưởng fee hiện tại (chỉ audit trail)

## 5. Regression candidates cho automation (deliverable 4)

1. Tingee canonicalization: unit test serializer byte-level (unicode + decimal scale) — hiện chưa có test nào lock 2 rule này
2. Rate limiter partition: integration test với XFF khác nhau assert bucket tách
3. POS fee display: bUnit test Payment.razor render dòng phụ thu khi PriorityServiceFee > 0
4. Membership card subscribe-plan migration: bUnit test không còn gọi legacy
5. Webhook endpoint ops: script validation 4-mục checklist (có thể automate qua Tingee API nếu có)

## 6. Guide patches đã áp dụng / cần áp dụng

- Ops checklist webhook Tingee (F18) — cần thêm vào runbook
- Deploy lesson F16 (sudo strip env) — cần thêm vào CD rules
