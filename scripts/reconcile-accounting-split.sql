-- ============================================================================
-- FR-4: Accounting Split Reconciliation (post-cutover 2026-12-02 05:19 UTC)
-- ----------------------------------------------------------------------------
-- Manual reconciliation between BUSINESS PostgreSQL (gateway VM, db VanAnCoreHub)
-- and ACCOUNTING PostgreSQL (vanan-accounting VM 10.148.0.11, db VanAnCoreHub).
--
-- Usage: run each labeled section against the database noted in its header.
-- The wrapper scripts/reconcile-accounting-split.sh automates both sides.
--
-- Sections:
--   A) BUSINESS side — per-day paid orders (source of truth for sales)
--   B) ACCOUNTING side — per-day OrderPayments + revenue entries
--   C) ACCOUNTING side — paid orders missing OrderPayments (split-brain detector)
--   D) BUSINESS (mono) side — frozen-table growth alarm (must be ZERO growth
--      after cutoff; any new rows = R2/R4 stale-write split-brain happening)
-- ============================================================================

-- ----------------------------------------------------------------------------
-- A) BUSINESS DB: per-day paid orders (run on gateway VM postgres container)
-- ----------------------------------------------------------------------------
\echo '=== A) BUSINESS: per-day paid orders ==='
SELECT date_trunc('day', o."CreatedAt")::date AS day,
       count(*) AS paid_orders,
       sum(o."TotalAmount") AS total_amount
FROM "Orders" o
WHERE o."PaymentStatus" = 'Paid'
GROUP BY 1
ORDER BY 1 DESC
LIMIT 30;

-- ----------------------------------------------------------------------------
-- B) ACCOUNTING DB: per-day OrderPayments + revenue AccountingEntries
-- ----------------------------------------------------------------------------
\echo '=== B) ACCOUNTING: per-day OrderPayments vs revenue entries ==='
WITH payments AS (
    SELECT date_trunc('day', p."PaidAt")::date AS day,
           count(*) AS payment_count,
           sum(p."Amount") AS payment_amount
    FROM "OrderPayments" p
    GROUP BY 1
), revenue AS (
    SELECT date_trunc('day', e."TransactionDate")::date AS day,
           count(*) AS revenue_entries,
           sum(e."Amount") AS revenue_amount
    FROM "AccountingEntries" e
    WHERE e."EntryType" = 1  -- Revenue (enum stored as int)
      AND e."ReversalEntryId" IS NULL
    GROUP BY 1
)
SELECT coalesce(p.day, r.day) AS day,
       p.payment_count,
       p.payment_amount,
       r.revenue_entries,
       r.revenue_amount,
       coalesce(p.payment_amount, 0) - coalesce(r.revenue_amount, 0) AS diff_amount
FROM payments p
FULL OUTER JOIN revenue r ON r.day = p.day
ORDER BY 1 DESC
LIMIT 30;

-- ----------------------------------------------------------------------------
-- C) ACCOUNTING DB: EntryPostingStatus backlog (retry machinery health)
--    Any rows stuck in Failed/Pending beyond a few minutes = entries not yet
--    posted; compare with JournalPostingRetryWorker logs.
-- ----------------------------------------------------------------------------
\echo '=== C) ACCOUNTING: EntryPostingStatus backlog ==='
SELECT "Status", count(*) AS entries, min("UpdatedAt") AS oldest, max("UpdatedAt") AS newest
FROM "EntryPostingStatuses"
WHERE "Status" IN (0, 3)  -- Pending=0, Failed=3
GROUP BY "Status";

-- ----------------------------------------------------------------------------
-- D) BUSINESS (mono) DB: frozen-table growth alarm
--    Post-cutover the mono accounting tables are FROZEN. All counts must stay
--    constant. Record baseline once, then compare — any increase = stale-write
--    split-brain (a writer still points at the business DB). Investigate
--    immediately; see docs/guides/accounting-reconciliation.md.
-- ----------------------------------------------------------------------------
\echo '=== D) BUSINESS (mono): frozen accounting table counts (must be constant) ==='
SELECT 'AccountingEntries' AS table_name, count(*) AS row_count, max("CreatedAt") AS latest_write FROM "AccountingEntries"
UNION ALL
SELECT 'JournalEntries', count(*), max("CreatedAt") FROM "JournalEntries"
UNION ALL
SELECT 'OrderPayments', count(*), max("CreatedAt") FROM "OrderPayments"
UNION ALL
SELECT 'EntryPostingStatuses', count(*), max("CreatedAt") FROM "EntryPostingStatuses"
ORDER BY 1;

-- Baseline recorded at cutover verification (2026-12-02):
--   AccountingEntries: 584 rows (frozen)
--   Any row_count above baseline OR latest_write > 2026-12-02 05:19 UTC = ALARM.
\echo '=== D2) BUSINESS (mono): post-cutoff writes (must be ZERO rows) ==='
SELECT 'AccountingEntries' AS table_name, count(*) AS post_cutoff_writes
FROM "AccountingEntries" WHERE "CreatedAt" > '2026-12-02 05:19:00+00'
UNION ALL
SELECT 'JournalEntries', count(*) FROM "JournalEntries" WHERE "CreatedAt" > '2026-12-02 05:19:00+00'
UNION ALL
SELECT 'OrderPayments', count(*) FROM "OrderPayments" WHERE "CreatedAt" > '2026-12-02 05:19:00+00';
