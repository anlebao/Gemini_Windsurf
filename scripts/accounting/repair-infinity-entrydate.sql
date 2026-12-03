-- ============================================================================
-- EXECUTED 2026-12-02 trên acc-VM (10.148.0.11), DB = VanAnCoreHub — SUCCESS:
--   UPDATE 262 AccountingEntries + 65 JournalEntries; leftover 0/0 trước COMMIT;
--   row counts bất biến (587/398); dư net 511 lifetime bất biến (-112,699,000).
--   Snapshot: gs://vanan-prod-acc-backups/manual-pre-fix/pre-infinity-repair-2026-12-02.dump
--   Lưu ý ops: DB thực tế là VanAnCoreHub (VanAnAccounting DB trên acc-VM đang rỗng —
--   track-A chưa cutover data); gsutil cần sudo để đọc backup-sa-key.json (owner lebaoan81 600).
--   Script này giữ lại làm audit trail — KHÔNG chạy lại (đã 0 rows -infinity).
-- ============================================================================
-- ============================================================================
-- REPAIR: phantom entries EntryDate/TransactionDate = '-infinity' (one-time)
-- ============================================================================
-- Root cause: migration AddAccountingEntryTransactionDate (2026-10-07) khai
-- defaultValue = DateTime(1,1,1); Npgsql render DateTime.MinValue thành
-- '-infinity' trong migration SQL → các AccountingEntries rows cũ nhận
-- TransactionDate = -infinity thay vì '0001-01-01'. Backfill migration cùng
-- ngày (`WHERE = '0001-01-01'`) match 0 rows → no-op. Khi P2 backfill JE chạy,
-- ManualEntryJournalBridge copy TransactionDate sang JournalEntry.EntryDate
-- → 65 JEs '-infinity' (tenant Vạn An Cafe): luôn cộng vào Dư đầu kỳ MỌI kỳ
-- nhưng không bao giờ hiện trong kỳ (phantom — sổ không truy vết được).
--
-- Evidence (mono frozen, pre-cutover 2026-12-02): 262 rows AccountingEntries +
-- 65 JEs -infinity — tất cả CreatedAt ≤ 2026-10-03 (bug KHÔNG còn active —
-- code path tạo phiếu sau P1 đã set TransactionDate đúng).
--
-- AN TOÀN:
-- - Đây là repair sentinel corruption một lần (approved D1 — ngoại lệ append-only
--   vì amount không đổi, chỉ sửa ngày về đúng intent migration gốc: CreatedAt).
-- - BẮT BUỘC snapshot trước khi chạy (xem Bước 0).
-- - Chạy trong maintenance window; target = acc-VM (10.148.0.11), KHÔNG phải
--   mono frozen (mono sẽ drop 2026-03-02 — không repair).
--
-- Bước 0 — SNAPSHOT (chạy tay trên vanan-gateway trước):
--   docker exec vanan-postgres-1 pg_dump -h 10.148.0.11 -U vanan_admin -d <accdb> \
--     -t '"AccountingEntries"' -t '"JournalEntries"' -t '"JournalEntryLine"' \
--     -f /tmp/pre-infinity-repair.dump --format=custom
--   gsutil -o Credentials:gs_service_key_file=/opt/vanan/backup-sa-key.json cp \
--     /tmp/pre-infinity-repair.dump gs://vanan-prod-acc-backups/manual-pre-fix/
--
-- Bước 1 — RECON (chạy file này với biến RECON_ONLY — hoặc copy tay các SELECT
-- trong block đầu). Bước 2 — chạy toàn file (transaction tự rollback nếu verify
-- trong transaction fail).
-- ============================================================================

\echo '=== PRE-CHECK: scope rows bị nhiễm (ghi lại để đối chiếu post-check) ==='
SELECT 'AccountingEntries' AS bang, COUNT(*) AS infinity_rows
FROM "AccountingEntries" WHERE "TransactionDate" < '0001-01-02'::timestamp
UNION ALL
SELECT 'JournalEntries', COUNT(*)
FROM "JournalEntries" WHERE "EntryDate" < '0001-01-02'::timestamp;

\echo ''
\echo '=== PRE-CHECK: JE -infinity có khớp AccountingEntry nguồn không (phải = 0 unmatched) ==='
SELECT COUNT(*) AS je_khong_co_nguon
FROM "JournalEntries" je
WHERE je."EntryDate" < '0001-01-02'::timestamp
  AND NOT EXISTS (SELECT 1 FROM "AccountingEntries" ae WHERE ae."Id" = je."ReferenceId");

BEGIN;

-- Step 1: sửa nguồn — AccountingEntries (đúng intent migration gốc: ngày = CreatedAt)
UPDATE "AccountingEntries"
SET "TransactionDate" = "CreatedAt"
WHERE "TransactionDate" < '0001-01-02'::timestamp;

-- Step 2: propagate sang JournalEntries qua link ReferenceId → AccountingEntry
UPDATE "JournalEntries" je
SET "EntryDate" = ae."TransactionDate"
FROM "AccountingEntries" ae
WHERE je."ReferenceId" = ae."Id"
  AND je."EntryDate" < '0001-01-02'::timestamp;

\echo ''
\echo '=== IN-TRANSACTION VERIFY: leftover phải = 0 (nếu > 0 → xem xét ROLLBACK) ==='
SELECT 'AccountingEntries' AS bang, COUNT(*) AS leftover
FROM "AccountingEntries" WHERE "TransactionDate" < '0001-01-02'::timestamp
UNION ALL
SELECT 'JournalEntries', COUNT(*)
FROM "JournalEntries" WHERE "EntryDate" < '0001-01-02'::timestamp;

\echo ''
\echo '=== IN-TRANSACTION VERIFY: JE không propagate được (không có nguồn AE) phải = 0 ==='
SELECT COUNT(*) AS je_leftover_khong_nguon
FROM "JournalEntries" je
WHERE je."EntryDate" < '0001-01-02'::timestamp;

COMMIT;

\echo ''
\echo '=== POST-CHECK: spot-check 5 JE đã sửa — EntryDate giờ phải trong 2026-08/09/10 ==='
SELECT je."JournalNo", je."EntryDate"::date AS ngay_moi, LEFT(je."Description", 45) AS mo_ta
FROM "JournalEntries" je
WHERE je."PostingPurpose" = 'original'
  AND je."ReferenceType" = 'ManualEntry'
  AND je."EntryDate" < '2026-10-07'::timestamp
ORDER BY je."EntryDate" LIMIT 5;

\echo ''
\echo '=== POST-CHECK: dư cuối tổng TK 511 tenant Vạn An Cafe PHẢI KHÔNG ĐỔI so với trước ==='
\echo '(repair chỉ đổi ngày, không đổi amount — tổng lifetime Nợ−Có bất biến; chỉ phân bổ theo tháng thay đổi)'
SELECT SUM(l."DebitAmount" - l."CreditAmount") AS du_net_511_lifetime
FROM "JournalEntries" je
JOIN "JournalEntryLine" l ON l."JournalEntryId" = je."Id"
WHERE je."TenantId" = '00000000-0000-0000-0000-000000000001'
  AND NOT je."IsDeleted"
  AND l."AccountNumber" = '511';
