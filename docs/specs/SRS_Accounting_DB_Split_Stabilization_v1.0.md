# SRS — Accounting DB Split: Ổn Định Hóa Sau Cutover
## v1.1 — rút gọn theo quy mô thật (vài payment/ngày, ~3.7k rows tổng)

- **Version:** 1.1 (DRAFT — for review, thay thế v1.0 bị over-engineering)
- **Date:** 2026-12-02
- **Status:** PROPOSED
- **Scope:** Kiểm soát rủi ro sai lệch số liệu sau T3 cutover (2026-12-02 05:19 UTC) đến cleanup **2026-03-02**
- **Nguyên tắc:** proportionate — không xây automation infrastructure cho workload vài giao dịch/ngày

---

## 1. Vấn đề atomicity — phân tích thẳng và phương án xử lý

**Bản chất:** order Paid (SQLite) và entries (accounting VM) là 2 write độc lập, không transaction chung. Nếu entries fail → order có tiền, sổ không có bút toán → doanh thu sổ sách thấp hơn thực.

**Điều đã có sẵn trong hệ thống (quan trọng — không xây lại):**
1. `EntryPostingStatus` retry machinery — thiết kế đúng cho đúng vấn đề này: entry fail → queue → retry.
2. Fail-safe try-catch trong `ConfirmPaymentAsync` — order không bao giờ chết vì accounting.

**Vậy xử lý atomicity = 3 việc proportionate, KHÔNG phải xây hệ thống mới:**

| # | Việc | Bản chất |
|---|---|---|
| A1 | **F2 degrade test** — kill accounting PG tạm, tạo payment thử, xác nhận `EntryPostingStatus` retry THỰC SỰ tự chữa | Verify cơ chế có sẵn — nếu nó hoạt động, atomicity đã được xử lý by design, không cần gì thêm |
| A2 | **Reconciliation = 1 SQL script chạy tay** — đối chiếu payments/orders Paid vs entries, chạy khi cần hoặc hằng tuần mất 2 phút. KHÔNG xây automated job + alert pipeline | Detection đơn giản proportionate với volume |
| A3 | Nếu F2 phát hiện write path nào KHÔNG qua retry machinery → fix path đó (đây mới là việc có giá trị thật) | Fix đúng chỗ thay vì giám sát chỗ hỏng |

---

## 2. Risk Register — rút còn risks có hành động thật

| ID | Rủi ro | S×L | Xử lý |
|---|---|---|---|
| R1 | Mất atomicity → entries thất lạc silent | S1 | **A1+A2+A3 ở §1** |
| R2 | `ACCOUNTING_REMOTE_HOST` mất → silent fallback về mono → split-brain | S1 | **FR-2** (1 dòng startup log) + **FR-4** (mono frozen là alarm tự nhiên) |
| R7 | **Accounting VM chưa backup — sổ kế toán TT152 10 năm trên 1 VM trần** | **S1 — CRITICAL** | **FR-1 — trong 24-48h** |
| R3/R4 | Stale read/write qua mono frozen hoặc SQLite — data trông bình thường nhưng sai/mất | S2 | **FR-3 sweep** + cleanup 2026-03-02 triệt tiêu vĩnh viễn (biến silent thành fail-fast) |
| R5/R6 | Schema drift/migration kép trong freeze quarter | S3 | Schema freeze đang giữ; schema-diff trước cleanup (**FR-5**) |
| R10 | Report ít dùng còn cross-DB join → fail khi mở | S3 | **FR-3** sweep luôn (cùng một lượt) |
| R12 | Tests SQLite ≠ production PG cho accounting paths | S3 | Chấp nhận + biết — không fix (cost > benefit ở quy mô này) |

**Đã loại khỏi v1.0 (over-engineering):** rollback drill (window thực tế đã đóng — runbook 2 dòng đủ), pre-agg audit riêng (gộp sweep), automated reconciliation + alerts, monthly drill cadence, metrics dashboard, WAN analysis (move VN là task riêng), tách credentials (không proportionate).

---

## 3. Requirements — chỉ còn 5

| ID | Requirement | Priority | Acceptance |
|---|---|---|---|
| FR-1 | **Backup accounting VM**: cron pg_dump hằng ngày trên VM → gzip → gsutil copy vào bucket GCS project `vanan-prod` (retention 35 ngày rolling trong bucket; monthly giữ vĩnh viễn). + restore thử 1 lần vào scratch container verify counts | **P0 — 24-48h** | File backup trong bucket 2 ngày liên tiếp; restore drill 1 lần pass counts 19 tables |
| FR-2 | **Startup log 1 dòng**: Gateway + ShopERP log `ACCOUNTING TARGET = <host>` khi boot; ERROR nếu post-cutoff accounting == business host | **P0** | Thấy trong logs sau deploy kế |
| FR-3 | **Sweep 1 lượt** (grep + mở thử): Razor/controllers/background services đọc accounting qua business context; verify accounting entities có trong SQLite sync topology không; mở thử report quý/năm trên prod | **P1 — tuần này** | Report findings; fix hoặc ghi known-issue; extend architecture test cấm pattern nếu thấy vi phạm |
| FR-4 | **Reconciliation script + runbook** (A2): SQL so sánh per-day: payments business vs OrderPayments, orders Paid vs revenue entries; hướng dẫn re-post idempotent khi lệch. + **Metric tự nhiên**: mono accounting tables phải frozen tuyệt đối — mọi tăng trưởng = R2/R4 đang xảy ra | **P1 — tuần này** | Script + `docs/guides/accounting-reconciliation.md`; chạy thử 1 lần diff = 0 |
| FR-5 | **Trước 2026-02**: full schema-diff 2 DBs làm input cho cleanup task 2026-03-02 | **P2** | Diff report trong cleanup task card |

---

## 4. Timeline

| Mốc | Việc |
|---|---|
| **12-03 → 12-05** | FR-1 backup + FR-2 startup log |
| Tuần này | A1 F2 test + FR-3 sweep + FR-4 reconciliation script |
| 2026-02 | FR-5 schema-diff |
| **2026-03-02 HARD** | Cleanup: drop 18 bảng legacy + slim VanAnDbContext — R3/R4 chết vĩnh viễn |

## 5. Open Questions (rút còn 2)

| ID | Câu hỏi |
|---|---|
| Q1 | Bucket GCS backup: tạo mới trong `vanan-prod` là được? (user) |
| Q2 | Nếu F2 phát hiện retry machinery không cover POS payment path — fix ngay hay chấp nhận reconciliation tay? (Tech Lead — quyết sau khi có kết quả test) |

---
*v1.1: cắt 50% theo phản hồi review — nguyên tắc proportionate: vài payment/ngày không cần automation pipeline của hệ thống nghìn giao dịch/giờ.*
