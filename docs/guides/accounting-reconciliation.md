# Accounting Split Reconciliation Runbook (FR-4)

Post-cutover (2026-12-02 05:19 UTC) reconciliation procedure between the BUSINESS
PostgreSQL (gateway VM) and the dedicated ACCOUNTING PostgreSQL (vanan-accounting VM,
10.148.0.11). Run manually on a schedule (weekly recommended) or whenever a posting
anomaly is suspected.

## Databases

| Side | Host | DB | Reachable from |
|---|---|---|---|
| Business (mono) | gateway VM `vanan-gateway` (asia-southeast1-a), docker `postgres` | `VanAnCoreHub` | gateway VM localhost |
| Accounting | `vanan-accounting` VM 10.148.0.11 (no external IP — same VPC) | `VanAnCoreHub` | gateway VM over VPC |

Both use user `vanan_admin`. Passwords live in each VM's `/opt/vanan/.env*` files —
do NOT copy them into this repo or the conversation.

## Quick procedure (from gateway VM)

```bash
gcloud compute ssh vanan-gateway --zone asia-southeast1-a --project vanan-prod
# then on the VM:
cd /opt/vanan
# A + D run against the business DB (local docker):
docker exec -i postgres psql -U vanan_admin -d VanAnCoreHub -f reconcile-accounting-split.sql
# B + C run against the accounting DB — export PGPASSWORD from the accounting env first:
PGPASSWORD="$ACCOUNTING_DB_PASSWORD" psql -h 10.148.0.11 -U vanan_admin -d VanAnCoreHub \
  -f reconcile-accounting-split.sql
```

The SQL script (`scripts/reconcile-accounting-split.sql`) is side-agnostic — every
section is labeled with the database it must run against. Sections A/D only make sense
on the business DB; sections B/C only on the accounting DB. Running a section against
the wrong side is harmless but meaningless.

## How to read the output

### A vs B — per-day comparison
For each day, `paid_orders`/`total_amount` (business) should closely track
`payment_count`/`payment_amount` (accounting). Small lags are normal: the payment→posting
pipeline is async (NATS + `JournalPostingRetryWorker`, 60 s poll). A diff that persists
across two consecutive runs (> 1 h apart) is a real discrepancy.

`revenue_amount` can legitimately differ from `payment_amount` because revenue entries
are net-of-VAT and may aggregate differently — use `diff_amount` as a smoke signal, not
an exact-match criterion. Exact per-order matching is section C's job.

### C — EntryPostingStatus backlog
Must normally be EMPTY or near-empty. Rows in `Pending`/`Failed` with `Attempts < 5`
self-heal via `JournalPostingRetryWorker`. Rows with `Attempts >= 5` are permanently
stuck — see "Idempotent re-post" below.

### D — frozen-table alarm (most important)
The mono accounting tables are FROZEN at the cutover baseline (AccountingEntries = 584
rows). Section D2 must return **0 post-cutoff writes for every table**. Any non-zero
count means a writer still points at the business DB (R2/R4 split-brain) — treat as a
production incident:

1. Identify the writer: `SELECT * FROM "AccountingEntries" WHERE "CreatedAt" > '2026-12-02 05:19:00+00' ORDER BY "CreatedAt" DESC LIMIT 20;` — the `Description`/`SourceEventType` usually identifies the code path.
2. Check Gateway + ShopERP boot logs for the `ACCOUNTING TARGET =` line (FR-2). If a
   service logs the business host, its `AccountingConnection` config is missing/wrong.
3. Re-point the writer, redeploy, then back-fill the missing rows into the accounting
   DB (see below) and delete the stray rows from mono ONLY after verification.

## Idempotent re-post procedure

Entries that failed to post during an accounting-DB outage are recoverable without
duplicates:

1. **Automatic path (preferred):** `EntryPostingStatus` rows with `Attempts < 5` are
   retried automatically. To force faster recovery after an outage, just wait — or
   restart the Gateway to re-run the worker immediately.
2. **Stuck rows (`Attempts >= 5`):** reset them so the worker picks them up again:
   ```sql
   -- Run on ACCOUNTING DB. Idempotent: only touches Failed rows.
   UPDATE "EntryPostingStatuses"
   SET "Attempts" = 0, "Status" = 0, "UpdatedAt" = now()
   WHERE "Status" = 3 AND "Attempts" >= 5;
   ```
   Before resetting, read `Reason` — if it is a data/logic error (not a transient
   outage), fix the root cause first or the row will fail again.
3. **Payments that never got an `EntryPostingStatus` row** (posting pipeline never
   started — e.g. the producer itself was down): re-publish the NATS event
   `vanan.cloud.order.payment.confirmed.<shopInstanceId>` for the affected order, or
   re-run `OrderService.ConfirmPaymentAsync` via the admin re-post endpoint. Both paths
   are idempotent because dedupe keys off `SourceEventId` — re-posting an already-posted
   payment is a no-op.
4. Verify with section B/C: the day diff closes and the backlog empties.

## Schedule & ownership

- Weekly manual run (or after every accounting-DB maintenance window).
- Record results in `docs/AI/tasks/accounting_isolation/task_t3_accounting_db_split.md`.
- The mono-table freeze is the natural alarm — it requires no infrastructure, only
  discipline: never delete the frozen tables before the 2026-03-02 cleanup deadline.
