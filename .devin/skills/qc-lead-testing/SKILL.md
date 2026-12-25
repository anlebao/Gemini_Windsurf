---
name: qc-lead-testing
description: QC-lead methodology for end-to-end verification of multi-app flows (KhachLink/Gateway/ShopERP/payment) — risk-based prioritization, seam analysis, evidence discipline, negative-case hunting, Go/No-Go pre-commit. Use when designing or executing a manual/semi-manual QC pass over a user-facing flow before pilot/launch.
---

# QC Lead Testing Methodology

Learned from the Priority VIP spine QC design session (2026-12-25). Applies to any cross-app flow test: customer PWA + staff app + payment + realtime.

## 1. Core philosophy — 5 non-negotiables

1. **Risk-based, không dàn trải.** ~30 tính năng trong guide nhưng rủi ro không đều. Xếp P0 (money+trust: sai = mất tiền thật/vi phạm privacy) → P1 (spine vận hành: gãy = pilot không chạy) → P2 (trải nghiệm) → P3 (đã có automated coverage — tin test suite, chỉ smoke). QC tay tập trung vào **khoảng trống automation không cover**: cross-app realtime, payment thật, thiết bị thật, nhiều actor đồng thời.
2. **T4 evidence discipline:** PASS không evidence = chưa test. Mọi dòng PASS bắt buộc screenshot/log excerpt/DB row cụ thể. `200 []` không phải PASS — phải positive-data assert.
3. **Không fix bug trong lúc test.** Ghi nhận hết, hoàn thành ma trận, triage sau. Ngoại lệ duy nhất: bug chặn toàn spine → dừng, fix, chạy lại từ đầu phần bị ảnh hưởng.
4. **Go/No-Go criteria chốt TRƯỚC khi test** — ghi cứng vào plan, không xô lệch lúc kết luận (tránh tự thuyết phục mình).
5. **Behavior đúng-thiết-kế-nhưng-gây-bối-rối không tính bug** — nhưng bắt buộc patch vào user guide. Guide sau đợt QC phải khớp 100% hành vi thật đã quan sát, không còn "theo thiết kế".

## 2. Seam analysis — test theo đường may, không theo app

Bug không nằm trong từng app mà ở **đường may giữa các hệ thống**. Trước khi viết test case, vẽ seam map:

```
Client (WASM/PWA) ──seam1── Gateway ──seam2── ShopERP (per-tenant SQLite)
                        ├─seam3── PostgreSQL + NATS sync (cross-store)
                        └─seam4── External payment (Tingee) / push / SMS-OTP
```

Mỗi seam một chiến thuật:
- **Client↔Gateway↔ShopERP:** 2 browser đồng thời (1 khách + 1 staff). Realtime SLA (≤3s) KHÔNG test được bằng automation đơn session — phải có 2 session song song + đồng hồ bấm + timestamp logs.
- **Cross-store (PG ↔ SQLite):** tạo dữ liệu rồi **đọc ngược DB cả hai phía** (psql + sqlite3), không chỉ nhìn UI. UI nói "thành công" chưa đủ.
- **External payment:** xác định sandbox hay production TRƯỚC. Production → 1 giao dịch thật nhỏ nhất có kiểm soát (ghi mã GD vào report) thay vì né — webhook+activation chính là phần hay gãy nhất, né nó là bỏ qua đúng chỗ rủi ro nhất. Chi phí nhỏ mua certainty trước khi khách thật trả tiền.

## 3. Tooling selection (đã validate)

| Việc | Công cụ đúng | Công cụ KHÔNG nên | Lý do |
|---|---|---|---|
| Luồng đồng thời 2 vai trò | 2 browser thật / điện thoại thật | Playwright headless | WASM+SignalR+localStorage fragile; chi phí viết > giá trị cho QC 1 lần |
| Quan sát hệ thống | 2 pane `docker logs -f` (grep -v SQL noise) | Chỉ nhìn UI | Bắt bug UI che giấu: forward fail, event không phát, exception nuốt |
| Verify data | psql/sqlite3 trực tiếp | Tin API response | T4 positive-data |
| API smoke đầu giờ | Script curl (tái sử dụng probe RV) | Test tay ngay | Lọc 80% lỗi deploy/config trong 5 phút |
| Auth test | dev-token window theo secrets protocol | Tài khoản thật của ai | inline env → verify 404 sau → log task card |
| QR/NFC | In giấy + điện thoại thật + ánh sáng quán thật | Emulator | Camera/ánh sáng/popup NFC là vật lý |

**Playwright KHÔNG phải công cụ phát hiện bug lần đầu** — nó là regression guard viết SAU khi flow ổn định. Đợt QC tay ghi lại "regression candidates" làm input cho automation sau.

## 4. Negative-case checklist — phần QC thật sự kiếm tiền

Happy path ai cũng test. Bug thật nằm ở (áp dụng chung, không chỉ Priority):

1. **Idempotency/single-use:** dùng lại token/link/nút submit 2 lần, 2 thiết bị cùng dùng 1 mã
2. **TTL expiry:** để hết hạn rồi mới dùng — message thân thiện hay crash trắng?
3. **State toggle giữa chừng:** tắt mode/flag/consent khi phiên/order đang mở — hệ thống xử lý thế nào?
4. **Permission boundary:** user không quyền mở trang deny-state rõ ràng hay rỗng/lộ data?
5. **Shift/time boundary:** hết ca trực, hết phiên, qua ngày giữa giao dịch
6. **Mạng yếu:** throttle Fast 3G — WASM chưa load xong đã thao tác (interactivity gap)
7. **Open-redirect/injection:** sửa returnUrl thành evil.com — sanitize đúng không (verify tay 1 lần dù đã có unit test)
8. **Feature flag OFF:** tenant tắt feature thì surface phải hoàn toàn sạch, không xuất hiện đâu cả

## 5. 5 deliverable bắt buộc sau đợt

1. **Test Execution Report** — ma trận guide-section ↔ test case ↔ PASS/FAIL ↔ evidence link
2. **Bug reports** — repro theo guide · expected-vs-actual · **phân biệt code bug hay guide bug** (guide bug → sửa guide, không sửa code) · evidence · severity
3. **Go/No-Go assessment** — 1 trang trả lời câu hỏi kinh doanh ("cho khách thật dùng được chưa?") + điều kiện vận hành bắt buộc + known issues có workaround
4. **Regression candidates** — case đáng automate, input cho test suite sau
5. **Patch user guide** — cập nhật ngay trong đợt, khớp 100% hành vi thật

## 6. Phân biệt 3 loại finding — tránh tranh luận vô nghĩa lúc triage

| Loại | Định nghĩa | Hành động |
|---|---|---|
| **Code bug** | Hành vi thật ≠ thiết kế đúng | File bug, severity theo P0/P1/P2 |
| **Guide bug** | Code đúng thiết kế, tài liệu mô tả sai | Patch guide ngay trong đợt |
| **Design friction** | Đúng cả code lẫn guide nhưng gây bối rối vận hành | Ghi known-issue + workaround cho staff, đề xuất cải tiến riêng (không block pilot trừ khi P0/P1) |

## 7. Reference implementation

Xem plan mẫu đầy đủ: `docs/AI/plans/priority-vip-qc-test-plan.md` — gồm cấu trúc B1 (API smoke) → B2 (test data prep) → B3 (happy path) → B4 (money path) → B5 (negative) → B6 (thiết bị thật) + bảng khai báo giao dịch production + Go/No-Go criteria mẫu.
