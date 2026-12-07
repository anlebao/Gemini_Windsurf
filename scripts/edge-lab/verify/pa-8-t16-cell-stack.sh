#!/usr/bin/env bash
# pa-8-t16-cell-stack.sh — PA-8 gate: run T1–T6 EdgeCell WAN-resilience tests
# against the REAL cell compose stack (vanan-cell-lab).
#
# Topology under test:
#   dotnet test (local) → SSH tunnel → toxiproxy container on vanan-cell-network
#     → vanan-cell-postgres:5432 (real cell PG container, db edgecell_accounting)
#   business DB = SQLite in-memory (same provider as ShopERPDbContext on cell)
#   WAN partition = disable/enable toxiproxy proxy via its HTTP API
#
# Usage:  bash scripts/edge-lab/verify/pa-8-t16-cell-stack.sh [--keep]
#   --keep : leave toxiproxy container + tunnels + test DB for debugging.
set -uo pipefail

CELL_VM="${CELL_VM:-vanan-cell-lab}"
CELL_ZONE="${CELL_ZONE:-asia-southeast2-a}"
PG_CONTAINER="${PG_CONTAINER:-vanan-cell-postgres}"
PG_ADMIN_USER="${PG_ADMIN_USER:-vanan_admin}"
TOXI_NAME="vanan-cell-toxiproxy"
TOXI_API_LOCAL=8474          # toxiproxy admin API (tunneled)
TOXI_DATA_LOCAL=15432        # proxied postgres port (tunneled)
TEST_DB="edgecell_accounting"
TEST_USER="edgecell"
TEST_PASS="edgecell"
KEEP=0
[ "${1:-}" = "--keep" ] && KEEP=1

pass() { echo "  ✅ $1"; }
fail() { echo "  ❌ $1"; exit 1; }

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>>/tmp/pa8-ssh-errors.log; }

echo "== pa-8-t16-cell-stack: cell=$CELL_VM@$CELL_ZONE =="

# --- 1. Discover the real compose network the cell postgres lives on ----------
NET=$(gssh "$CELL_VM" "$CELL_ZONE" \
  "sudo docker inspect $PG_CONTAINER --format '{{range \$k,\$v := .NetworkSettings.Networks}}{{\$k}}{{end}}'" \
  | tr -d '[:space:]')
[ -n "$NET" ] || fail "could not discover compose network of $PG_CONTAINER"
pass "compose network: $NET"

# --- 2. Toxiproxy container on the cell network (idempotent) -------------------
gssh "$CELL_VM" "$CELL_ZONE" "sudo docker rm -f $TOXI_NAME >/dev/null 2>&1; \
  sudo docker run -d --name $TOXI_NAME --network $NET \
    -p 127.0.0.1:$TOXI_API_LOCAL:8474 -p 127.0.0.1:$TOXI_DATA_LOCAL:5432 \
    ghcr.io/shopify/toxiproxy:2.11.0 >/dev/null" \
  || fail "toxiproxy container start failed"
pass "toxiproxy running on $NET (api :$TOXI_API_LOCAL, data :$TOXI_DATA_LOCAL, VM-localhost only)"

# --- 3. Provision test role + database on the REAL cell postgres ---------------
ROLE_EXISTS=$(gssh "$CELL_VM" "$CELL_ZONE" "sudo docker exec $PG_CONTAINER psql -U $PG_ADMIN_USER -d postgres -tAc \
  \"SELECT 1 FROM pg_roles WHERE rolname='$TEST_USER'\"" | tr -d '[:space:]')
if [ "$ROLE_EXISTS" != "1" ]; then
  gssh "$CELL_VM" "$CELL_ZONE" "sudo docker exec $PG_CONTAINER psql -U $PG_ADMIN_USER -d postgres -c \
    \"CREATE ROLE $TEST_USER LOGIN PASSWORD '$TEST_PASS'\"" || fail "role create failed"
fi
EXISTS=$(gssh "$CELL_VM" "$CELL_ZONE" "sudo docker exec $PG_CONTAINER psql -U $PG_ADMIN_USER -d postgres -tAc \
  \"SELECT 1 FROM pg_database WHERE datname='$TEST_DB'\"" | tr -d '[:space:]')
if [ "$EXISTS" != "1" ]; then
  gssh "$CELL_VM" "$CELL_ZONE" "sudo docker exec $PG_CONTAINER psql -U $PG_ADMIN_USER -d postgres -c \
    \"CREATE DATABASE $TEST_DB OWNER $TEST_USER\"" || fail "database create failed"
fi
gssh "$CELL_VM" "$CELL_ZONE" "sudo docker exec $PG_CONTAINER psql -U $PG_ADMIN_USER -d $TEST_DB -c \
  \"GRANT CREATE ON SCHEMA public TO $TEST_USER\"" || fail "schema grant failed"
pass "test db $TEST_DB + role $TEST_USER ready on $PG_CONTAINER"

# --- 4. SSH tunnels: toxiproxy api + data --------------------------------------
nohup gcloud compute ssh "$CELL_VM" --zone="$CELL_ZONE" --quiet \
  --ssh-flag="-L $TOXI_API_LOCAL:localhost:$TOXI_API_LOCAL" \
  --ssh-flag="-L $TOXI_DATA_LOCAL:localhost:$TOXI_DATA_LOCAL" \
  --command="sleep 3600" </dev/null >/tmp/pa8-tunnel.log 2>&1 &
TUNNEL_PID=$!
sleep 8
kill -0 "$TUNNEL_PID" 2>/dev/null || fail "tunnel failed to start (see /tmp/pa8-tunnel.log)"
# Verify the tunnel really reaches toxiproxy (plink doesn't log bind lines
# through gcloud — probe the API instead).
VER=""
for i in 1 2 3 4 5; do
  VER=$(curl -s --max-time 5 "http://127.0.0.1:$TOXI_API_LOCAL/version" 2>/dev/null)
  [ -n "$VER" ] && break
  sleep 3
done
[ -n "$VER" ] || { echo "--- tunnel log ---"; cat /tmp/pa8-tunnel.log; fail "toxiproxy API unreachable via tunnel"; }
pass "SSH tunnel up (pid $TUNNEL_PID): toxiproxy api v$VER via 127.0.0.1:$TOXI_API_LOCAL"

# --- 5. Run T1–T6 against the cell stack ---------------------------------------
export EDGECELL_TOXIPROXY_API="http://127.0.0.1:$TOXI_API_LOCAL"
export EDGECELL_TOXIPROXY_UPSTREAM="postgres:5432"
export EDGECELL_ACCOUNTING_CS="Host=127.0.0.1;Port=$TOXI_DATA_LOCAL;Database=$TEST_DB;Username=$TEST_USER;Password=$TEST_PASS;Pooling=false;Timeout=10;Command Timeout=30"

echo "== dotnet test --filter EdgeCell (cell-stack mode) =="
dotnet test 6_Tests/VanAn.Integration.Tests \
  --filter "FullyQualifiedName~EdgeCell" \
  --logger "console;verbosity=normal" 2>&1 | tail -30
TEST_RC=${PIPESTATUS[0]}

# --- 6. Teardown ----------------------------------------------------------------
if [ "$KEEP" = "0" ]; then
  kill "$TUNNEL_PID" 2>/dev/null || true
  gssh "$CELL_VM" "$CELL_ZONE" "sudo docker rm -f $TOXI_NAME >/dev/null 2>&1" || true
  echo "  (toxiproxy removed; test db $TEST_DB kept for reruns — drop manually if needed)"
fi

[ "$TEST_RC" = "0" ] || fail "T1–T6 failed on cell stack (rc=$TEST_RC)"
echo "== PA-8 GATE: T1–T6 GREEN on real cell stack =="
