#!/usr/bin/env bash
# privacy-visibility-rv.sh — RV sweep cho Customer Privacy Visibility (PV1+PV2)
# trên DEMO stack (192.168.1.146). Chạy TRÊN demo host:
#   scp -i ~/.ssh/vanan_demo_key 6_Testing/rv-scripts/privacy-visibility-rv.sh vanan@192.168.1.146:/tmp/
#   ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146 "bash /tmp/privacy-visibility-rv.sh"
#
# Internal API keys đọc từ container env IN-SHELL — KHÔNG in ra, KHÔNG rời host.
# Positive-data asserts (T4): tenant name thật + actor label + grant round-trip.

set -u
GW="api2-demo.timlathay.com"
SHOP="app2-demo.timlathay.com"
KL="trading-demo.timlathay.com"
BASE="http://127.0.0.1"
TENANT="a5b6c7d8-1234-5678-9abc-def012345678"   # Vạn An Trading Co. (DN vừa TT 133)
ACTOR_UID="77777777-8888-9999-aaaa-bbbbbbbbbbbb" # test owner userId (UserTenants seeded below)

PASS=0; FAIL=0; STRUCT=0
ok()  { PASS=$((PASS+1));   echo "[PASS] $1"; }
st()  { STRUCT=$((STRUCT+1)); echo "[PASS-STRUCT] $1"; }
bad() { FAIL=$((FAIL+1));   echo "[FAIL] $1"; }

gw()  { curl -s -H "Host: $GW" "$@" ; }
gwT() { curl -s -H "Host: $GW" -H "X-Customer-Token: $TOKEN" "$@"; }

echo "=== RV sweep: customer privacy visibility (PV1+PV2) ==="

# ── S1: endpoint tồn tại, fail-closed khi không có token ──────────────────
code=$(curl -s -o /dev/null -w '%{http_code}' -H "Host: $GW" "$BASE/api/v1/priority/privacy/tenants")
[ "$code" = "401" ] && st "S1 GET /privacy/tenants no-token → 401" || bad "S1 → $code (expect 401 — 404 = chưa deploy)"

code=$(curl -s -o /dev/null -w '%{http_code}' -H "Host: $GW" "$BASE/api/v1/priority/privacy/access-history")
[ "$code" = "401" ] && st "S1b access-history no-token → 401" || bad "S1b → $code"

# ── S2: mint customer token qua ShopERP internal endpoint ────────────────
SKEY=$(docker exec demo-shoperp-1 sh -c 'printf %s "$InternalLoyalty__ApiKey"')
DEV_ID=$(cat /proc/sys/kernel/random/uuid)
resp=$(curl -s -H "Host: $SHOP" -H "X-Internal-Api-Key: $SKEY" -H 'Content-Type: application/json' \
  -X POST "$BASE/api/internal/customer-token/by-device" -d "{\"deviceId\":\"$DEV_ID\",\"tenantId\":\"$TENANT\"}")
TOKEN=$(echo "$resp" | jq -r '.customerToken // .CustomerToken // empty')
CID=$(echo "$resp" | jq -r '.customerId // .CustomerId // empty')
[ -n "$TOKEN" ] && [ -n "$CID" ] && ok "S2 customer token minted (customerId=${CID:0:8}…)" || { bad "S2 mint fail: $resp"; echo "RESULT: $FAIL FAIL"; exit 1; }

# ── S2b: đợi customer sync SQLite→PG (CustomerCreated outbox qua NATS) ────
inpg=0
for i in $(seq 1 20); do
  n=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -t -A -c \
    "SELECT count(*) FROM \"Customers\" WHERE \"Id\"='$CID'" 2>/dev/null | tr -d '[:space:]')
  [ "$n" = "1" ] && { inpg=1; break; }
  sleep 1
done
[ "$inpg" = "1" ] && ok "S2b customer synced SQLite→PG (CustomerCreated outbox)" || bad "S2b customer NOT in PG after 20s — outbox/sync relay fail"

# ── S3: opt-in 3 consents cho tenant ─────────────────────────────────────
resp=$(gwT -H 'Content-Type: application/json' -X POST "$BASE/api/v1/priority/opt-in" \
  -d "{\"tenantId\":\"$TENANT\",\"grants\":[{\"purpose\":\"IdentityProcessing\",\"accepted\":true},{\"purpose\":\"Presence\",\"accepted\":true},{\"purpose\":\"ProfileSharing\",\"accepted\":true}],\"idempotencyKey\":\"rv-pv-$(date +%s)\"}")
echo "$resp" | jq -e . >/dev/null 2>&1 && ok "S3 opt-in accepted" || bad "S3 opt-in: $resp"

# ── S4: sharing grant BasicProfile ───────────────────────────────────────
resp=$(gwT -H 'Content-Type: application/json' -X POST "$BASE/api/v1/priority/sharing/grants" \
  -d "{\"tenantId\":\"$TENANT\",\"dataCategory\":\"BasicProfile\",\"idempotencyKey\":\"rv-pv-grant-$(date +%s)\"}")
GRANT_ID=$(echo "$resp" | jq -r '.grantId // .GrantId // empty')
[ -n "$GRANT_ID" ] && ok "S4 grant BasicProfile created (${GRANT_ID:0:8}…)" || bad "S4 grant: $resp"

# ── S5: matrix positive — tenant name + category states ──────────────────
resp=$(gwT "$BASE/api/v1/priority/privacy/tenants")
name=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .tenants // [])[] | select((.tenantId // .TenantId) == $t) | (.tenantName // .TenantName // "")')
cat_state=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .tenants // [])[] | select((.tenantId // .TenantId) == $t) | (.categories // .Categories // [])[] | select((.category // .Category) == "BasicProfile") | (.state // .State // "")')
cat_state2=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .tenants // [])[] | select((.tenantId // .TenantId) == $t) | (.categories // .Categories // [])[] | select((.category // .Category) == "ContactInfo") | (.state // .State // "")')
[ -n "$name" ] && echo "$name" | grep -qi "Trading" && ok "S5 matrix: tenant name resolved → \"$name\"" || bad "S5 tenantName: ${name:-<empty>} raw=$(echo "$resp" | head -c 400)"
[ "$cat_state" = "granted" ] && ok "S5 matrix: BasicProfile=granted" || bad "S5 BasicProfile state=$cat_state"
[ "$cat_state2" = "no_grant" ] && ok "S5 matrix: ContactInfo=no_grant" || bad "S5 ContactInfo state=$cat_state2"

# ── S6: seed UserTenants owner + internal shared-profile với actorUserId ──
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -q -c \
  "INSERT INTO \"UserTenants\" (\"Id\",\"UserId\",\"TenantIdValue\",\"Role\",\"AssignedAt\",\"IsActive\",\"TenantId\",\"CreatedAt\",\"UpdatedAt\",\"IsDeleted\") VALUES (gen_random_uuid(),'$ACTOR_UID','$TENANT',1,now(),true,'$TENANT',now(),now(),false) ON CONFLICT DO NOTHING" 2>/dev/null

GKEY=$(docker exec demo-gateway-1 sh -c 'printf %s "$InternalLoyalty__ApiKey"')
resp=$(curl -s -H "Host: $GW" -H "X-Internal-Api-Key: $GKEY" \
  "$BASE/api/internal/priority/shared-profile?customerId=$CID&accessorTenantId=$TENANT&categories=BasicProfile&actorUserId=$ACTOR_UID")
echo "$resp" | jq -e '.customerId // .CustomerId // .profile // .Profile' >/dev/null 2>&1 && ok "S6 internal shared-profile +actorUserId → profile" || bad "S6 shared-profile: $(echo "$resp" | head -c 300)"

# ── S7: audit row enriched — ActorUserId ghi + tenant name + actor label ──
sleep 1
row=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -t -A -c \
  "SELECT \"ActorUserId\",\"Outcome\",\"Action\" FROM \"DataAccessAudits\" WHERE \"CustomerId\"='$CID' AND \"AccessorTenantId\"='$TENANT' ORDER BY \"AccessedAt\" DESC LIMIT 1")
aud_uid=$(echo "$row" | cut -d'|' -f1); aud_out=$(echo "$row" | cut -d'|' -f2)
[ "$aud_uid" = "$ACTOR_UID" ] && ok "S7 audit row: ActorUserId=$ACTOR_UID outcome=$aud_out" || bad "S7 audit row ActorUserId=${aud_uid:-<null>} (outcome=$aud_out)"

resp=$(gwT "$BASE/api/v1/priority/privacy/access-history?page=1&pageSize=10")
al=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .Items // [])[] | select((.accessorTenantId // .AccessorTenantId) == $t) | (.actorLabel // .ActorLabel // "")' | head -1)
tn=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .Items // [])[] | select((.accessorTenantId // .AccessorTenantId) == $t) | (.accessorTenantName // .AccessorTenantName // "")' | head -1)
[ "$al" = "Chủ shop" ] && ok "S7 history: actorLabel=\"Chủ shop\" (owner role resolved)" || bad "S7 actorLabel=${al:-<empty>} raw=$(echo "$resp" | head -c 400)"
[ -n "$tn" ] && echo "$tn" | grep -qi "Trading" && ok "S7 history: accessorTenantName=\"$tn\"" || bad "S7 accessorTenantName=${tn:-<empty>}"

# ── S8: revoke grant → matrix flips no_grant + next access Denied ────────
resp=$(gwT -X DELETE "$BASE/api/v1/priority/sharing/grants/$GRANT_ID" -o /dev/null -w '%{http_code}')
[ "$resp" = "200" ] || [ "$resp" = "204" ] && ok "S8 DELETE grant → $resp" || bad "S8 DELETE → $resp"
resp=$(gwT "$BASE/api/v1/priority/privacy/tenants")
cat_state=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .tenants // [])[] | select((.tenantId // .TenantId) == $t) | (.categories // .Categories // [])[] | select((.category // .Category) == "BasicProfile") | (.state // .State // "")')
[ "$cat_state" = "no_grant" ] && ok "S8 matrix after revoke: BasicProfile=no_grant" || bad "S8 state=$cat_state"

resp=$(curl -s -w '\n%{http_code}' -H "Host: $GW" -H "X-Internal-Api-Key: $GKEY" \
  "$BASE/api/internal/priority/shared-profile?customerId=$CID&accessorTenantId=$TENANT&categories=BasicProfile&actorUserId=$ACTOR_UID")
rcode=$(echo "$resp" | tail -1)
[ "$rcode" = "404" ] && ok "S8 fail-closed: post-revoke shared-profile → 404 not_shared" || bad "S8 post-revoke HTTP=$rcode body=$(echo "$resp" | head -c 200)"
row=""
for i in 1 2 3; do
  sleep 1
  row=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -t -A -c \
    "SELECT \"Outcome\" FROM \"DataAccessAudits\" WHERE \"CustomerId\"='$CID' ORDER BY \"AccessedAt\" DESC LIMIT 1")
  [ "$(echo "$row" | tr -d '[:space:]')" = "2" ] && break
done
[ "$(echo "$row" | tr -d '[:space:]')" = "2" ] && ok "S8 fail-closed: post-revoke access → audit Denied(2)" || bad "S8 post-revoke outcome=$row"

# ── S9: re-grant → matrix granted lại (round-trip) ───────────────────────
resp=$(gwT -H 'Content-Type: application/json' -X POST "$BASE/api/v1/priority/sharing/grants" \
  -d "{\"tenantId\":\"$TENANT\",\"dataCategory\":\"BasicProfile\",\"idempotencyKey\":\"rv-pv-regrant-$(date +%s)\"}")
resp=$(gwT "$BASE/api/v1/priority/privacy/tenants")
cat_state=$(echo "$resp" | jq -r --arg t "$TENANT" '(.items // .tenants // [])[] | select((.tenantId // .TenantId) == $t) | (.categories // .Categories // [])[] | select((.category // .Category) == "BasicProfile") | (.state // .State // "")')
[ "$cat_state" = "granted" ] && ok "S9 re-grant → BasicProfile=granted (round-trip)" || bad "S9 state=$cat_state"

# ── L2: WASM marker — code mới thật sự trên khachlink image ─────────────
curl -s -H "Host: $KL" "$BASE/_framework/VanAn.KhachLink.wasm" -o /tmp/kl.wasm 2>/dev/null
if grep -qc "GetTenantMatrixAsync" /tmp/kl.wasm 2>/dev/null; then
  ok "L2 WASM chứa GetTenantMatrixAsync (PV2 client deployed)"
else
  bad "L2 WASM thiếu marker GetTenantMatrixAsync"
fi
curl -s -H "Host: $KL" "$BASE/privacy" -o /tmp/kl_privacy.html 2>/dev/null
grep -q 'id="app"' /tmp/kl_privacy.html && st "L2 /privacy route 200 (WASM shell)" || bad "L2 /privacy page"

# ── Cleanup: xóa UserTenants test row (customer stub+grants giữ — data khách hợp lệ) ──
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -q -c \
  "DELETE FROM \"UserTenants\" WHERE \"UserId\"='$ACTOR_UID'" 2>/dev/null
echo "(cleanup) UserTenants test row removed"

echo "=== RESULT: $PASS PASS · $STRUCT PASS-STRUCT · $FAIL FAIL ==="
[ "$FAIL" = "0" ]
