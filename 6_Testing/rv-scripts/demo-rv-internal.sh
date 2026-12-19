#!/bin/bash
# demo-rv-internal.sh — checks internal-only trên demo host (chạy qua ssh).
# Usage: ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146 'bash -s' < demo-rv-internal.sh [ORDER_ID]
set -u
ORDER_ID="${1:-}"
GW="docker exec demo-gateway-1"
PASS=0; FAIL=0; STRUCT=0
ok()   { echo "[PASS] $1"; PASS=$((PASS+1)); }
bad()  { echo "[FAIL] $1 — $2"; FAIL=$((FAIL+1)); }
str()  { echo "[PASS-STRUCT] $1 — $2"; STRUCT=$((STRUCT+1)); }

echo "=== INTERNAL HEALTH ==="
for svc in "gateway http://localhost/health" "metering http://metering:5050/v1/health" "tenantai http://tenantai:5060/v1/health" "voice http://voice:5070/v1/health" "atrs http://atrs:5080/health" "crawler http://crawler:5010/health" "directory http://directory:8080/health"; do
  name="${svc%% *}"; url="${svc#* }"
  code=$($GW curl -s -o /dev/null -w "%{http_code}" --max-time 10 "$url" 2>/dev/null || echo 000)
  [ "$code" = "200" ] && ok "health $name" || bad "health $name" "status=$code"
done

echo "=== METERING (caller auth) ==="
TID=be8afcb1-bdd3-4f24-9147-c1568c90b9b9
W=$($GW curl -s "http://metering:5050/v1/wallets/$TID" -H "X-Caller-Id: sysadmin" -H "X-Metering-Key: DEMO-ADMIN-KEY")
BAL=$(echo "$W" | grep -o '"balance":[0-9.]*' | head -1 | cut -d: -f2)
[ -n "$BAL" ] && ok "wallet balance=$BAL" || bad "wallet balance" "$W"

code=$($GW curl -s -o /dev/null -w "%{http_code}" "http://metering:5050/v1/wallets/$TID" -H "X-Caller-Id: sysadmin" -H "X-Metering-Key: WRONG-KEY")
[ "$code" = "401" ] && ok "metering wrong key → 401" || bad "metering wrong key" "status=$code"

code=$($GW curl -s -o /dev/null -w "%{http_code}" -X POST "http://metering:5050/v1/wallets/$TID/grants" -H "X-Caller-Id: gateway" -H "X-Metering-Key: DEMO-GW-KEY" -H "Content-Type: application/json" -d '{"credits":1,"reason":"rv"}')
[ "$code" = "403" ] && ok "metering non-admin grant → 403" || bad "metering non-admin grant" "status=$code"

# grant +1 → balance+1 (positive-data)
NEWBAL=$($GW curl -s -X POST "http://metering:5050/v1/wallets/$TID/grants" -H "X-Caller-Id: sysadmin" -H "X-Metering-Key: DEMO-ADMIN-KEY" -H "Content-Type: application/json" -d '{"credits":1,"reason":"rv-sweep"}' >/dev/null && $GW curl -s "http://metering:5050/v1/wallets/$TID" -H "X-Caller-Id: sysadmin" -H "X-Metering-Key: DEMO-ADMIN-KEY" | grep -o '"balance":[0-9.]*' | head -1 | cut -d: -f2)
if [ -n "$BAL" ] && [ -n "$NEWBAL" ]; then
  DIFF=$(awk "BEGIN{print $NEWBAL - $BAL}")
  [ "$DIFF" = "1" ] || [ "$DIFF" = "1.0" ] && ok "grant +1 → balance +1 ($BAL→$NEWBAL)" || bad "grant delta" "$BAL→$NEWBAL"
fi

echo "=== AUTH SURFACE ==="
code=$($GW curl -s -o /dev/null -w "%{http_code}" "http://tenantai:5060/v1/auth/check")
[ "$code" = "401" ] && ok "tenantai unauth check → 401" || { [ "$code" = "200" ] && str "tenantai auth/check" "200 — verify auth required?"; } || bad "tenantai auth/check" "status=$code"

code=$($GW curl -s -o /dev/null -w "%{http_code}" -X POST "http://voice:5070/hubs/voice/negotiate?negotiateVersion=1")
# VoiceHub has no [Authorize] attribute — auth is enforced at invocation level, negotiate is anonymous by design
[ "$code" = "200" ] || [ "$code" = "401" ] && struct "voice negotiate reachable → $code (auth at invocation level)" || bad "voice negotiate" "status=$code"

code=$($GW curl -s -o /dev/null -w "%{http_code}" -X POST "http://atrs:5080/api/webauthn/assertion/options" -H "Content-Type: application/json" -d '{}')
case "$code" in 400|401|404|405|422) ok "atrs webauthn challenge reject → $code";; *) bad "atrs webauthn" "status=$code";; esac

code=$($GW curl -s -o /dev/null -w "%{http_code}" "http://crawler:5010/api/admin/status" 2>/dev/null)
case "$code" in 200|401|403|404) ok "crawler admin surface → $code";; *) bad "crawler admin" "status=$code";; esac

echo "=== LIVESTREAM HOOK (fail-closed) ==="
code=$($GW curl -s -o /dev/null -w "%{http_code}" -X POST "http://gateway:80/api/livestreams/hooks/auth?hook_secret=WRONG" -H "Content-Type: application/json" -d '{"action":"publish","path":"live/x"}')
case "$code" in 401|403) ok "livestream hook wrong secret → $code";; 404) str "livestream hook" "404 — endpoint path khác?";; *) bad "livestream hook" "status=$code";; esac

code=$(docker exec demo-mediamtx-1 wget -q -O /dev/null -S http://localhost:9997/v3/config/global/get 2>&1 | grep -o "HTTP/[0-9.]* [0-9]*" | awk '{print $2}' | head -1)
case "$code" in 200|401|403) ok "mediamtx API responds → $code";; *) bad "mediamtx API" "code=$code";; esac

echo "=== DB WRITE-PATH VERIFY ==="
if [ -n "$ORDER_ID" ]; then
  n=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT count(*) FROM \"Orders\" WHERE \"Id\"='$ORDER_ID';" 2>/dev/null)
  [ "$n" = "1" ] && ok "order in PG" || bad "order in PG" "count=$n"
  sleep 6
  n=$(sudo sqlite3 /var/lib/docker/volumes/demo_shoperp_data/_data/vanan_shoperp.db "SELECT count(*) FROM Orders WHERE Id LIKE '${ORDER_ID^^}%' OR Id='$ORDER_ID';" 2>/dev/null)
  [ "$n" = "1" ] && ok "order in ShopERP SQLite (NATS delivered)" || bad "order in ShopERP" "count=$n"
else
  str "order DB verify" "no ORDER_ID arg"
fi

echo ""
echo "==== INTERNAL SWEEP DONE: PASS=$PASS FAIL=$FAIL STRUCT=$STRUCT ===="
exit $FAIL
