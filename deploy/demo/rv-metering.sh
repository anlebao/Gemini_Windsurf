#!/usr/bin/env bash
# rv-metering.sh — RV full-flow metering: topup → confirm → consume → dedupe → deny.
# Positive-data asserts (T4): mọi bước assert số dư CHÍNH XÁC, không chấp nhận 200 rỗng.
#
# Isolation: tenant test random mỗi run — KHÔNG đụng ví tenant demo thật.
#
# Chạy TRÊN HOST demo tại ~/repo:
#   bash ~/repo/deploy/demo/rv-metering.sh
set -euo pipefail

ENV_FILE="${METERING_ENV_FILE:-$HOME/repo/deploy/demo/.env.demo}"
CTR="${METERING_CTR:-demo-metering-1}"
BASE="http://localhost:5050"

ADMIN_LINE="$(grep -E '^METERING_ADMIN=' "$ENV_FILE" | head -1 | cut -d= -f2-)"
CALLER_ID="${ADMIN_LINE%%:*}"
CALLER_KEY="${ADMIN_LINE#*:}"

api() { # api <METHOD> <PATH> [json-body] [extra-header]
  local method="$1" path="$2" body="${3:-}" xhdr="${4:-}"
  local hdr=""
  [ -n "$xhdr" ] && hdr="-H '$xhdr'"
  if [ -n "$body" ]; then
    printf '%s' "$body" | docker exec -i "$CTR" sh -c \
      "curl -fsS -X '$method' -H 'X-Caller-Id: $CALLER_ID' -H 'X-Metering-Key: $CALLER_KEY' -H 'Content-Type: application/json' $hdr --data-binary @- '$BASE$path'" 2>/dev/null
  else
    docker exec -i "$CTR" sh -c \
      "curl -fsS -X '$method' -H 'X-Caller-Id: $CALLER_ID' -H 'X-Metering-Key: $CALLER_KEY' $hdr '$BASE$path'" 2>/dev/null
  fi
}

PASS=0; FAIL=0
ok()   { PASS=$((PASS+1)); echo "PASS [$1] $2"; }
bad()  { FAIL=$((FAIL+1)); echo "FAIL [$1] $2 — $3"; }

# assert_balance <step> <expected> — đọc ví, assert số dư chính xác
assert_balance() {
  local step="$1" expected="$2"
  local w; w="$(api GET "/v1/wallets/$TENANT")" || w=""
  local bal; bal="$(python3 -c "import json,sys; d=json.loads(sys.argv[1]); print(d.get('balance', -999))" "$w" 2>/dev/null)"
  if [ "$bal" = "$expected" ]; then ok "$step" "balance = $bal (đúng $expected)";
  else bad "$step" "balance" "mong $expected, thực $bal"; fi
}

jval() { python3 -c "
import json,sys
try:
    d=json.loads(sys.argv[1]); print(eval('d' + sys.argv[2]))
except Exception:
    print('')" "$1" "$2" 2>/dev/null || true; }

TENANT="$(python3 -c "import uuid; print(uuid.uuid4())")"
NOW="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
echo "=== RV METERING full-flow — tenant test $TENANT ==="

# ── [1] Topup create bằng package goi-starter ────────────────────────────────
IDEM_TOPUP="rv-topup-$(date +%s)-$$"
TOPUP_RESP="$(api POST /v1/topups "{\"tenantId\":\"$TENANT\",\"packageCode\":\"goi-starter\"}" "Idempotency-Key: $IDEM_TOPUP")"
TOPUP_ID="$(jval "$TOPUP_RESP" "['id']")"
if [ -n "$TOPUP_ID" ] && [ "$TOPUP_ID" != "None" ]; then
  ok 1 "topup created id=${TOPUP_ID:0:8}…"
else
  bad 1 "topup create" "response: ${TOPUP_RESP:0:120}"
fi

# ── [2] Admin confirm → grant đúng credits của gói ──────────────────────────
CONFIRM_RESP="$(api POST "/v1/topups/$TOPUP_ID/confirm" '{"credits":1000,"note":"rv-metering test"}')"
ST="$(jval "$CONFIRM_RESP" "['status']")"
[ "$ST" = "confirmed" ] && ok 2 "confirm → status=confirmed" || bad 2 "confirm" "status=$ST resp=${CONFIRM_RESP:0:120}"
assert_balance 2b 1000

# ── [3] Confirm replay — idempotent, không double-grant ─────────────────────
REPLAY_RESP="$(api POST "/v1/topups/$TOPUP_ID/confirm" '{"credits":1000}' || echo 'CONFLICT')"
assert_balance 3 1000

# ── [4] Consume concierge.chat ×1 → trừ đúng 2 credits ──────────────────────
IDEM1="rv-use1-$(date +%s)-$$"
EV1="$(api POST /v1/usage/events "{\"tenantId\":\"$TENANT\",\"serviceCode\":\"concierge.chat\",\"quantity\":1,\"unit\":\"message\",\"occurredAtUtc\":\"$NOW\"}" "Idempotency-Key: $IDEM1")"
EV1_ID="$(jval "$EV1" "['eventId']")"
[ -n "$EV1_ID" ] && [ "$EV1_ID" != "None" ] && ok 4 "usage ingest accepted" || bad 4 "usage ingest" "resp=${EV1:0:120}"
assert_balance 4b 998

# ── [5] Replay cùng idempotency-key → không trừ lần 2 ───────────────────────
EV1R="$(api POST /v1/usage/events "{\"tenantId\":\"$TENANT\",\"serviceCode\":\"concierge.chat\",\"quantity\":1,\"unit\":\"message\",\"occurredAtUtc\":\"$NOW\"}" "Idempotency-Key: $IDEM1")"
IS_REPLAY="$(jval "$EV1R" "['idempotentReplay']")"
[ "$IS_REPLAY" = "True" ] && ok 5 "dedupe trả replay=true" || echo "warn: replay flag = $IS_REPLAY"
assert_balance 5b 998

# ── [6] Consume voice.call ×2 phút → trừ đúng 6 credits ─────────────────────
api POST /v1/usage/events "{\"tenantId\":\"$TENANT\",\"serviceCode\":\"voice.call\",\"quantity\":2,\"unit\":\"minute\",\"occurredAtUtc\":\"$NOW\"}" "Idempotency-Key: rv-use2-$(date +%s)-$$" >/dev/null
assert_balance 6 992

# ── [7] MeterOnly không bao giờ deny ────────────────────────────────────────
CHK="$(api GET "/v1/wallets/$TENANT/check?serviceCode=store.visit&estimate=99999")"
DENY="$(jval "$CHK" "['deny']")"
ENF="$(jval "$CHK" "['enforcement']")"
if [ "$DENY" = "False" ] && [ "$ENF" = "MeterOnly" ]; then ok 7 "store.visit MeterOnly → deny=false với estimate khổng lồ";
else bad 7 "MeterOnly semantics" "deny=$DENY enforcement=$ENF"; fi

# ── [8] Deny khi estimate vượt balance ───────────────────────────────────────
CHK2="$(api GET "/v1/wallets/$TENANT/check?serviceCode=einvoice.issue&estimate=2000")"
DENY2="$(jval "$CHK2" "['deny']")"
REQ2="$(jval "$CHK2" "['required']")"
if [ "$DENY2" = "True" ] && [ "$REQ2" = "2000.0" ]; then ok 8 "einvoice Deny → deny=true khi cần 2000 > có 992";
else bad 8 "Deny semantics" "deny=$DENY2 required=$REQ2"; fi

# ── [9] Over-consume: applied=min(required,balance), về đúng 0 ──────────────
api POST /v1/usage/events "{\"tenantId\":\"$TENANT\",\"serviceCode\":\"concierge.chat\",\"quantity\":500,\"unit\":\"message\",\"occurredAtUtc\":\"$NOW\"}" "Idempotency-Key: rv-use3-$(date +%s)-$$" >/dev/null
assert_balance 9 0

# ── [10] Hết credit → deny thật ─────────────────────────────────────────────
CHK3="$(api GET "/v1/wallets/$TENANT/check?serviceCode=concierge.chat&estimate=1")"
DENY3="$(jval "$CHK3" "['deny']")"
[ "$DENY3" = "True" ] && ok 10 "balance=0 → concierge.chat deny=true" || bad 10 "depleted deny" "deny=$DENY3"

# ── [11] Ledger positive-assert: có entries grant + deduct ──────────────────
LEDGER="$(api GET "/v1/wallets/$TENANT/ledger")"
N_ENTRIES="$(python3 -c "import json,sys; d=json.loads(sys.argv[1]); print(len(d.get('items', d if isinstance(d,list) else [])))" "$LEDGER" 2>/dev/null)"
if [ "${N_ENTRIES:-0}" -ge 4 ]; then ok 11 "ledger có $N_ENTRIES entries (grant + deductions)";
else bad 11 "ledger entries" "chỉ có ${N_ENTRIES:-0}, mong >=4"; fi

echo ""
echo "=== RV METERING: $PASS PASS · $FAIL FAIL ==="
[ "$FAIL" = 0 ] && echo "ALL PASS" || exit 1
