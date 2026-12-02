# SRS — Accounting DB Split: Ổn Định Hóa & Kiểm Soát Rủi Ro Sau Cutover
## Post-cutover risk control · reconciliation · compliance hardening

- **Version:** 1.0 (DRAFT — for review)
- **Date:** 2026-12-02
- **Status:** PROPOSED
- **Scope:** Mọi rủi ro/sai lệch số liệu phát sinh từ việc tách accounting DB (T3 cutover hoàn tất 2026-12-02 05:19 UTC) + requirements kỹ thuật/vận hành để kiểm soát chúng trước cleanup deadline **2026-03-02**
- **Tham chiếu:** `docs/AI/tasks/accounting_isolation/task_t3_accounting_db_split.md` (cutoff record) · `docs/AI/plans/track-a-accounting-isolation-master-plan.md` · cell-based architecture §16.9 (rationale không shard)
- **Out of scope:** Move VPS SG→VN (follow-up riêng) · cleanup implementation chi tiết (task riêng 2026-03) · schema changes mới cho accounting (đang freeze)

---

## 1. Bối cảnh & Mục tiêu

### 1.1 Trạng thái hiện tại (verified 2026-12-02)

```
vanan-gateway (10.148.0.2) ── IAccountingDbContext ──→ accounting VM PG (10.148.0.11)
                          ── IVanAnDbContext      ──→ mono PG (localhost container)
vanan-shop-a  (10.148.0.3) ── IAccountingDbContext ──→ accounting VM PG (10.148.0.11)
                          ── IVanAnDbContext      ──→ SQLite LOCAL (offline-first)
                          ── VanAnDbContext (concrete) → mono PG business
mono PG vẫn chứa 18 bảng accounting legacy — DATA FROZEN tại cutoff, chưa drop
```

Điểm mấu chốt: **atomicity xuyên business×accounting không còn tồn tại**. Trước split có thể commit chung 1 transaction; giờ mọi write cặp đôi là distributed write không 2PC. Đây là đánh đổi đã chấp nhận khi approve Option C — SRS này quy định các cơ chế kiểm soát hệ quả.

### 1.2 Mục tiêu đo được

| ID | Mục tiêu | Chỉ số |
|---|---|---|
| O1 | Không mất dữ liệu kế toán vĩnh viễn | RPO ≤ 24h cho accounting VM (backup hằng ngày); restore drill pass |
| O2 | Phát hiện thất lạc entries sớm | Reconciliation chạy hằng ngày; lag phát hiện ≤ 24h; zero unreconciled > 72h |
| O3 | Không silent fallback về mono | Startup log rõ accounting target; alert nếu post-cutoff mà accounting conn == business conn |
| O4 | Không silent stale read | Sweep xong toàn bộ Razor/controllers trước cleanup; mọi accounting read đi qua `IAccountingDbContext` |
| O5 | Cleanup đúng hạn | 2026-03-02: drop 18 bảng legacy + slim `VanAnDbContext` + drop `PendingInvoiceQueue` — biến mọi stale path thành fail-fast |
| O6 | Compliance TT152 | Sổ kế toán lưu 10 năm — backup verified-restore là điều kiện tiên quyết của O1 |

### 1.3 Non-goals

- Không thiết kế lại kiến trúc split (Option C đã approve, không reopen).
- Không xây distributed transaction/2PC — chấp nhận eventual consistency + reconciliation thay vì atomicity.
- Không thêm accounting features mới trong giai đoạn freeze.

---

## 2. Risk Register — đầy đủ, đã phân loại

Severity: **S1** mất data/pháp lý · **S2** sai số liệu silent · **S3** degrade vận hành · **S4** nợ kỹ thuật.
Likelihood: **L1** gần như chắc sẽ xảy nếu không xử lý · **L2** có thể · **L3** hiếm.

### 2.1 Nhóm atomicity & write divergence

| ID | Rủi ro | S×L | Mô tả sai lệch | Mitigation hiện có | Gap |
|---|---|---|---|---|---|
| R1 | Mất atomicity business×accounting | S1×L1 | Order Paid nhưng entries không có → doanh thu sổ sách **thấp hơn thực** → khai thuế thiếu. Fail-safe try-catch = silent loss, chỉ 1 log line | `EntryPostingStatus` retry machinery (chưa chứng minh cover hết paths) | Không có reconciliation tool; F2 degrade test chưa chạy |
| R2 | Silent fallback split-brain | S1×L2 | `ACCOUNTING_REMOTE_HOST` mất → accounting conn rơi về mono PG theo `:-postgres` fallback → writes mới vào mono, history ở VM → 2 nguồn truth song song, báo cáo thiếu nửa lịch sử, không alarm | GH secret permanence | Không có startup validation/monitoring |
| R8 | Accounting-down degrade kéo dài | S2×L2 | Mỗi giờ outage = lớp reconciliation debt vô hình (POS vẫn bán được — entries thất lạc tích lũy) | POS fail-safe by design | Không có cảnh báo operator; chưa đo xác suất thực |

### 2.2 Nhóm silent read staleness

| ID | Rủi ro | S×L | Mô tả sai lệch | Mitigation hiện có | Gap |
|---|---|---|---|---|---|
| R3 | Stale read từ mono frozen | S2×L1 | Code còn đọc accounting qua `IVanAnDbContext`/concrete `VanAnDbContext` → nhận data frozen pre-cutoff, **trông vẫn bình thường**, không exception. Đến kỳ báo cáo mới lộ | CoreHub Services scan: sạch | Razor pages/controllers chưa sweep toàn diện |
| R4 | Write/đọc nhầm SQLite (ShopERP) | S2×L2 | `IVanAnDbContext` trong ShopERP = SQLite local. Accounting entities nếu được ghi/đọc qua context này → data nằm trong file SQLite, vô hình với mọi báo cáo PG. Câu hỏi mở: sync topology SQLite→PG cho accounting entities post-split ghi vào DB nào? | — | Chưa verify sync topology; chưa sweep injection sites |
| R10 | Cross-DB join latent failure | S3×L2 | Report ít dùng (quyết toán năm, thanh tra) còn JOIN accounting×business → fail-fast khi mở — đúng lúc kế toán cần nhất | Health xanh, logs sạch từ cutoff | Chưa sweep các màn hình report ít dùng |
| R11 | Pre-aggregation split-brain | S2×L2 | `SmartPreAggregationService` inject cả 2 contexts — đọc accounting từ VM mới, ghi aggregate về business DB → aggregate chỉ đúng khi 2 DB consistent cùng thời điểm, điều không còn transaction bảo đảm | Server-side SUM fix (b7ca9805) | Chưa audit write-target của pre-agg tables |

### 2.3 Nhóm schema & migration drift

| ID | Rủi ro | S×L | Mô tả | Mitigation hiện có | Gap |
|---|---|---|---|---|---|
| R5 | Migration kép trong freeze quarter | S3×L2 | Hotfix khẩn cấp schema accounting = migration kép, apply 2 DBs, lockstep deploy 2 VPS — partial deploy = version mismatch | Schema freeze (kỷ luật) | Chưa có runbook emergency-schema-change |
| R6 | Schema drift production vs EF model | S3×L3 | Cutover đã chứng minh drift thật (`--inserts` positional gãy vì column-order khác). Drift khác (width/default/constraint) có thể còn ẩn | Copy đã dùng `--column-inserts` | Cleanup phase phải full schema-diff trước khi drop |

### 2.4 Nhóm availability & compliance

| ID | Rủi ro | S×L | Mô tả | Mitigation hiện có | Gap |
|---|---|---|---|---|---|
| R7 | **Accounting VM không backup** | **S1×L1** | 1 postgres container duy nhất, no HA, **chưa có backup job**. Mất VM = mất sổ kế toán production — vi phạm TT152 (lưu 10 năm), sự cố pháp lý không chỉ kỹ thuật | — | **CRITICAL — phải xử lý trong 24-48h** |
| R9 | WAN khi move VN | S3×L3 | RTT SG↔VN 30-50ms vào mỗi payment POS + partition risk tăng | Move là follow-up, chưa làm | Chưa đo RTT thực |

### 2.5 Nhóm test fidelity & vận hành

| ID | Rủi ro | S×L | Mô tả | Mitigation hiện có | Gap |
|---|---|---|---|---|---|
| R12 | Test không còn đại diện production | S3×L2 | Tests SQLite in-memory client-side fallback vs production PG server-side — bug decimal-sum chứng minh test xanh ≠ production đúng cho accounting paths | Provider-aware fix pattern | Chưa có PG-integration test nào cho accounting |
| R13 | Rollback chưa drill | S3×L2 | Post-writes, rollback = merge 2 nguồn — chưa có runbook, chưa tập | — | Cần drill trước cleanup |
| R14 | Shared credentials mono/accounting | S3×L3 | Cùng `vanan_admin` + cùng password cả 2 DBs (single-knob design) — compromise một = cả hai; rotation phải đồng bộ | Internal VPC only | Cân nhắc tách credentials sau ổn định |
| R15 | Không continuous reconciliation | S2×L1 | Không có job đối chiếu định kỳ payments business-side vs OrderPayments accounting-side — thất lạc chỉ lộ khi đối chiếu thủ công cuối tháng | — | **Requirement chính của SRS này** |

---

## 3. Requirements

### 3.1 Functional Requirements

| ID | Requirement | Priority | Acceptance criteria |
|---|---|---|---|
| FR-1 | **Backup tự động accounting VM**: pg_dump 19 tables hằng ngày (cron trên VM hoặc từ gateway qua VPC), nén, upload GCS bucket với retention ≥ 35 ngày rolling + monthly archive 10 năm | **P0 — trong 24-48h** | (a) Job chạy tự động, có log; (b) file backup xuất hiện trong bucket 2 ngày liên tiếp; (c) alert khi job fail 2 lần liên tiếp |
| FR-2 | **Restore drill**: restore bản backup mới nhất vào postgres scratch container, verify counts 19 tables khớp source tại thời điểm dump | **P0** | Restore script chạy xong ≤ 10 phút, counts match, ghi ngày drill vào ops log — lặp lại mỗi tháng |
| FR-3 | **Startup validation**: Gateway + ShopERP log rõ `ACCOUNTING TARGET = <host>` khi boot; nếu accounting conn string resolve về cùng host với business conn **sau cutoff** → log ERROR rõ ràng (không fail-fast để tránh brick rollback khẩn cấp, nhưng ERROR + metric để alert bắt được) | **P0** | Deploy xong, logs có dòng target; giả lập mất env var → ERROR xuất hiện trong logs |
| FR-4 | **Reconciliation job tối thiểu**: chạy hằng ngày (hoặc endpoint admin trigger) đối chiếu: (a) count/sum payments business-side vs `OrderPayments` accounting-side theo ngày; (b) count orders Paid vs revenue entries; output diff report, alert nếu lệch ≠ 0 ngoài ngưỡng timing (cho phép lag ≤ N phút vì async) | **P1** | Job/endpoint chạy được; báo cáo diff đọc được; test bằng cách inject 1 payment lệch → diff report bắt được |
| FR-5 | **Manual reconciliation runbook**: quy trình bù entries thất lạc khi FR-4 phát hiện — gồm cách query missing payments, cách re-post entries idempotent (không duplicate) | **P1** | Runbook trong `docs/guides/`; drill trên 1 case giả lập |
| FR-6 | **F2 degrade test**: kill accounting PG container tạm thời trong maintenance window, xác nhận: POS tạo order + payment vẫn thành công, entries fail-safe skip + log, sau khi bật lại reconcile được | **P1** | Test report ghi nhận hành vi từng bước; phát hiện write path nào KHÔNG fail-safe → fix hoặc ghi known-issue |
| FR-7 | **Sweep stale-read paths**: audit toàn bộ Razor pages + controllers + background services còn inject `IVanAnDbContext`/concrete `VanAnDbContext` mà đọc accounting entities; thêm architecture test cấm pattern này (extend whitelist test hiện có) | **P1** | Sweep report zero findings hoặc tất cả fixed; architecture test mới fail khi cố tình thêm vi phạm |
| FR-8 | **Verify sync topology SQLite↔PG**: xác định accounting entities có nằm trong sync replication không; nếu có — chỉ rõ target post-split và đảm bảo không ghi vào mono frozen tables | **P1** | Tài liệu flow + test/inspection evidence; nếu có sync vào mono frozen → fix route sang accounting VM hoặc loại khỏi sync |
| FR-9 | **Pre-aggregation audit**: xác định write-target của pre-aggregated tables; đảm bảo aggregate consistency logic không giả định single-transaction xuyên DB | **P2** | Audit report; nếu có giả định sai → document hoặc fix |
| FR-10 | **Report sweep ít dùng**: mở/execute thử các màn hình báo cáo quý/năm/thanh tra trên production (read-only) — bắt cross-DB join failures còn ẩn | **P2** | Checklist màn hình + kết quả; mọi failure được fix hoặc scheduled fix trước kỳ báo cáo thật |
| FR-11 | **Rollback runbook + drill**: quy trình merge accounting VM → mono khi phải rollback (pg_dump `--column-inserts` ngược chiều + conflict handling + write-freeze tương tự cutover) | **P2** | Runbook + drill pass trên staging/copy |
| FR-12 | **Full schema-diff trước cleanup**: so schema thật 2 DBs (column order, width, default, constraint, index) — input cho cleanup task | **P2 — trước 2026-02** | Diff report archive trong cleanup task card |

### 3.2 Non-Functional Requirements

| ID | Requirement | Target |
|---|---|---|
| NFR-1 | Backup encryption at rest trên GCS; retention monthly archive đủ 10 năm theo TT152 | Compliance bắt buộc |
| NFR-2 | Reconciliation job không ảnh hưởng performance production — chạy giờ thấp điểm, read-only, timeout rõ | < 5 phút/run, zero write |
| NFR-3 | Mọi ops script dùng `--column-inserts` hoặc explicit column list — cấm positional `--inserts` (lesson learned cutover) | Ghi vào ops runbook |
| NFR-4 | Secrets/password không echo ra logs/conversation; temp password files xóa ngay sau dùng (đã làm ở cutover, giữ kỷ luật) | Đang tuân thủ |
| NFR-5 | Schema freeze tuyệt đối đến 2026-03-02 — mọi emergency schema change phải có approval + migration kép + runbook R5 | 0 violation |

---

## 4. Timeline đề xuất

| Mốc | Việc | Requirements |
|---|---|---|
| **2026-12-03 → 12-05** | Backup + restore drill + startup validation | FR-1, FR-2, FR-3 |
| Tuần 1-2 sau cutover | F2 degrade test + reconciliation MVP + runbook | FR-4, FR-5, FR-6 |
| Tuần 2-4 | Sweeps: stale-read, sync topology, reports ít dùng, pre-agg audit | FR-7, FR-8, FR-9, FR-10 |
| 2026-01 → 02 | Rollback drill + full schema-diff chuẩn bị cleanup | FR-11, FR-12 |
| **2026-03-02 (HARD)** | Cleanup: slim `VanAnDbContext` + drop 18 bảng legacy + drop `PendingInvoiceQueue` — sau mốc này mọi stale path thành fail-fast, R3/R4 triệt tiêu | Cleanup task riêng |
| Tùy quyết định | Move VPS SG→VN (đo RTT trước, WAN degrade plan) | R9 — task riêng |

## 5. Metrics vận hành cần theo dõi hằng tuần (đến cleanup)

1. Divergence tự nhiên: `COUNT/MAX(CreatedAt)` `OrderPayments` — accounting VM phải ≥ mono; mono phải frozen tuyệt đối (mọi tăng trưởng ở mono accounting = R2 hoặc R4 đang xảy ra — **alarm trực tiếp**)
2. Backup freshness: file mới nhất trong bucket < 24h
3. Reconciliation diff = 0 (hoặc giải thích được)
4. Uptime accounting VM / connection count từ 2 app hosts

## 6. Open Questions

| ID | Câu hỏi | Cần quyết bởi |
|---|---|---|
| Q1 | Reconciliation chạy ở đâu — hosted service trong ShopERP, cron trên gateway VM, hay endpoint admin manual? | Tech Lead trước FR-4 |
| Q2 | Ngưỡng timing lag cho phép trong reconciliation (NATS async delay) — 5 phút? 15 phút? | Tech Lead |
| Q3 | Có tách credentials accounting VM khỏi mono không (R14) — tăng security nhưng mất single-knob simplicity? | Tech Lead sau ổn định |
| Q4 | GCS bucket nào cho backup + ai chịu chi phí/quyền — dùng project vanan-prod hiện có? | User |
| Q5 | PendingInvoiceQueue (bảng chết) — xác nhận lần cuối không còn reader nào trước cleanup? | Cleanup task |

## 7. Acceptance tổng thể

SRS này được coi là hoàn thành khi: (a) O1-O4 đạt và có evidence; (b) cleanup 2026-03-02 thực hiện xong với verification counts; (c) không còn risk nào ở mức S1×L1. Các rủi ro S2 trở xuống còn lại phải có mitigation documented hoặc acceptance có chữ ký Tech Lead.

---
*Generated from post-cutover risk analysis 2026-12-02 — review trước khi approve; sau approve chuyển FR thành task cards.*
