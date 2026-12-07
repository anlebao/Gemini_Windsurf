#!/bin/bash
# PA-7 verify — cell write-path F2 e2e:
#   cell outbox (SQLite) → NatsSyncWorker (envelope headers + resend-until-ACK)
#   → cell leaf → hub NATS → central NATS (gateway) → DataSyncSubscriber
#   (dedup via ProcessedSyncEvents + ingest) → ACK vanan.cloud.cell.synced.{rk}
#   → back through hub → cell leaf → CellSyncAckSubscriber → SyncedAt stamped.
#
# Probe design: synthetic rows in the cell's OutboxMessages exercise the NEW
# machinery (headers, resend, dedup, ACK). The business-tx half (order write +
# outbox insert atomically) is pre-existing infra covered by unit tests.
#
# Checks:
#   1. probe event → SyncedAt stamped (end-to-end ACK closed the loop)
#   2. ProcessedSyncEvents row on central PG (ingest record)
#   3. LOST-ACK scenario: clear SyncedAt + backdate ProcessedAt → worker resends
#      the SAME eventId → central dedups (PSE stays 1) → re-ACK → SyncedAt again
#
# Run: bash scripts/edge-lab/verify/pa-7-writepath.sh
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
CELLS_JSON="$REPO_ROOT/cells.json"
command -v cygpath >/dev/null 2>&1 && CELLS_JSON="$(cygpath -w "$CELLS_JSON")"

CELL_VM=$(python -c "import json; print(json.load(open('$CELLS_JSON'))['cells'][0]['gcpInstance'])")
CELL_ZONE=$(python -c "import json; print(json.load(open('$CELLS_JSON'))['cells'][0]['gcpZone'])")
GW_VM="${GW_VM:-vanan-gateway}"
GW_ZONE="${GW_ZONE:-asia-southeast1-a}"
TIMEOUT="${PA7_TIMEOUT:-240}"

SSH_ERRLOG="${PA7_SSH_ERRLOG:-/tmp/pa7-ssh-errors.log}"
gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>>"$SSH_ERRLOG"; }
# Gateway SSH flakes heavily via direct path — IAP tunnel is reliable.
gssh_gw() { echo y | gcloud compute ssh "$1" --zone="$2" --tunnel-through-iap --quiet --command="$3" 2>>"$SSH_ERRLOG"; }
pass() { echo "  ✅ $1"; }
fail() { echo "  ❌ $1"; exit 1; }

echo "== pa-7-writepath: cell=$CELL_VM@$CELL_ZONE gw=$GW_VM@$GW_ZONE =="

# ── 0. Prerequisites ────────────────────────────────────────────────────────
SHOP_INSTANCE_ID=$(gssh "$CELL_VM" "$CELL_ZONE" 'sudo grep -E "^SHOP_INSTANCE_ID=" /opt/vanan-cell/.env.cell | cut -d= -f2' | tr -d '[:space:]')
[ -n "$SHOP_INSTANCE_ID" ] || fail "no SHOP_INSTANCE_ID in .env.cell — cell not enrolled?"
echo "  shopInstanceId=$SHOP_INSTANCE_ID"

gssh "$CELL_VM" "$CELL_ZONE" 'command -v sqlite3 >/dev/null || sudo apt-get install -y -qq sqlite3 >/dev/null 2>&1; command -v sqlite3'
gssh "$CELL_VM" "$CELL_ZONE" 'sudo docker ps --format "{{.Names}} {{.Status}}" | grep -E "shoperp|nats|postgres"'

DB_PATH=$(gssh "$CELL_VM" "$CELL_ZONE" 'sudo docker inspect vanan-cell-shoperp --format "{{range .Mounts}}{{if eq .Destination \"/app/keys\"}}{{.Source}}{{end}}{{end}}/vanan_shoperp.db"')
echo "  db=$DB_PATH"

TENANT_ID=$(gssh "$CELL_VM" "$CELL_ZONE" "sudo sqlite3 '$DB_PATH' \"SELECT TenantId FROM Tenants LIMIT 1;\" | head -1 | tr -d '[:space:]'")
[ -n "$TENANT_ID" ] || TENANT_ID="00000000-0000-0000-0000-000000000000"
echo "  tenantId=$TENANT_ID"

# EF Core SqliteGuidTypeMapping stores Guid as UPPERCASE TEXT — comparisons are
# case-sensitive, so probe rows must use uppercase ids to be seen by EF queries.
new_guid() { { python -c "import uuid; print(uuid.uuid4())" 2>/dev/null || cat /proc/sys/kernel/random/uuid; } | tr '[:lower:]' '[:upper:]'; }

sql_cell() { gssh "$CELL_VM" "$CELL_ZONE" "sudo sqlite3 '$DB_PATH' \"$1\""; }
# Central PG: container vanan-postgres-1, db VanAnCoreHub. SSH flakes on
# gateway are common — retry up to 3 times before returning empty.
sql_central() {
  local i out
  for i in 1 2 3 4 5 6 7 8; do
    out=$(gssh_gw "$GW_VM" "$GW_ZONE" "sudo docker exec vanan-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc \"$1\" 2>/dev/null" | tr -d '[:space:]')
    [ -n "$out" ] && { echo "$out"; return 0; }
    sleep 20
  done
  echo ""
}

wait_synced() {  # $1=eventId → echoes SyncedAt value; fails on timeout
  local deadline=$(( $(date +%s) + TIMEOUT ))
  while [ "$(date +%s)" -lt "$deadline" ]; do
    local v
    v=$(sql_cell "SELECT COALESCE(SyncedAt,'') FROM OutboxMessages WHERE Id='$1';" | tr -d '[:space:]')
    [ -n "$v" ] && { echo "$v"; return 0; }
    sleep 10
  done
  return 1
}

# ── 1. Probe → end-to-end ACK ───────────────────────────────────────────────
EVENT_ID=$(new_guid)
echo "== step1: probe eventId=$EVENT_ID =="
# RoutingKey NULL = production-real cell events (rk is a cloud→shoperp field;
# the worker stamps X-Routing-Key from the box's own ShopInstance:Id config).
sql_cell "INSERT INTO OutboxMessages (Id, EventType, EventData, CreatedAt, Status, RetryCount, RoutingKey, TenantId, SyncResendCount)
          VALUES ('$EVENT_ID', 'pa7.probe', '{}', datetime('now'), 0, 0, NULL, '$TENANT_ID', 0);"
if SYNCED_AT=$(wait_synced "$EVENT_ID"); then
  pass "SyncedAt stamped ($SYNCED_AT) — outbox→headers→central→ACK loop closed"
else
  gssh "$CELL_VM" "$CELL_ZONE" 'sudo docker logs vanan-cell-shoperp --tail 30 2>&1 | tail -15' || true
  fail "probe never ACKed within ${TIMEOUT}s"
fi

# ── 2. Central ingest record ────────────────────────────────────────────────
echo "== step2: ProcessedSyncEvents on central PG =="
CENTRAL_CNT=$(sql_central "SELECT COUNT(*) FROM \"ProcessedSyncEvents\" WHERE \"EventId\"='$EVENT_ID';")
[ "$CENTRAL_CNT" = "1" ] || fail "expected 1 ProcessedSyncEvents row, got '$CENTRAL_CNT'"
pass "ingest record exists (eventId=$EVENT_ID)"

# ── 3. Lost-ACK scenario → resend → dedup → re-ACK ─────────────────────────
echo "== step3: lost-ACK resend + idempotent redelivery =="
# Simulate: ACK was lost on the wire (central DID ingest). Clear SyncedAt and
# backdate ProcessedAt so the event is immediately resend-eligible.
sql_cell "UPDATE OutboxMessages SET SyncedAt=NULL, ProcessedAt=datetime('now','-10 minutes'), SyncResendCount=0 WHERE Id='$EVENT_ID';"
if SYNCED_AT2=$(wait_synced "$EVENT_ID"); then
  pass "re-ACK stamped after organic resend ($SYNCED_AT2)"
else
  fail "resend never re-ACKed within ${TIMEOUT}s"
fi
FINAL_CNT=$(sql_central "SELECT COUNT(*) FROM \"ProcessedSyncEvents\" WHERE \"EventId\"='$EVENT_ID';")
[ "$FINAL_CNT" = "1" ] || fail "dedup violated: ProcessedSyncEvents for $EVENT_ID = $FINAL_CNT"
pass "same eventId redelivered → dedup held (PSE count still 1)"

RESENDS=$(sql_cell "SELECT SyncResendCount FROM OutboxMessages WHERE Id='$EVENT_ID';" | tr -d '[:space:]')
echo "  SyncResendCount=$RESENDS"

echo ""
echo "=== pa-7-writepath: PASS ==="
echo "  probe→central ingest→dedup record→durable ACK→SyncedAt: verified e2e"
echo "  lost-ACK → resend → dedup → re-ACK: verified"
