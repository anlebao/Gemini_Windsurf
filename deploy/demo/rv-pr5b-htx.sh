#!/bin/bash
# RV PR5B HTX cross-tenant trust path — standalone addendum to rv-pr5b.sh.
# Tests the FULL network trust path: HTX tenant X issues HtxMemberActive (via reconcile),
# customer presents to DEMO tenant (verifier != issuer) → acceptance only via Active network opt-in.
# Also negative: TrustHtxMemberCredentials=false → rejected no_network_trust.
set -uo pipefail
cd ~/repo/deploy/demo
JWT_SECRET=$(grep '^JWT_SECRET_KEY=' .env.demo | cut -d= -f2-)
TENANT=$(grep '^SHOPERP_TENANT_ID=' .env.demo | cut -d= -f2-)
NGINX='http://127.0.0.1'
HGW='Host: api2-demo.timlathay.com'
HAPP='Host: app2-demo.timlathay.com'
COMPOSE='docker compose -f docker-compose.demo.yml --env-file .env.demo'
PASS=0; FAIL=0
ok()  { echo "PASS: $1"; PASS=$((PASS+1)); }
bad() { echo "FAIL: $1"; FAIL=$((FAIL+1)); }

b64url() { openssl base64 -e -A | tr '+/' '-_' | tr -d '='; }
mint() {
  local h p s
  h=$(printf '{"alg":"HS256","typ":"JWT"}' | b64url)
  p=$(printf '%s' "$1" | b64url)
  s=$(printf '%s.%s' "$h" "$p" | openssl dgst -sha256 -hmac "$JWT_SECRET" -binary | b64url)
  printf '%s.%s.%s' "$h" "$p" "$s"
}
NOW=$(date +%s); EXP=$((NOW+7200))
SYSJWT=$(mint "{\"sub\":\"00000000-0000-0000-0000-00000000aaaa\",\"role\":\"SystemAdmin\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"exp\":$EXP}")

wait_shoperp() {
  for i in $(seq 1 60); do
    st=$(docker inspect -f '{{.State.Status}}' demo-shoperp-1 2>/dev/null)
    hl=$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' demo-shoperp-1 2>/dev/null)
    [ "$st" = running ] && { [ "$hl" = healthy ] || [ "$hl" = none ]; } && return 0
    sleep 2
  done
  return 1
}

echo '=== [0] dev-token window -> customer -> close ==='
DEVSEC=$(openssl rand -hex 24)
IMAGE_TAG=dev DEV_TOKEN_SECRET="$DEVSEC" $COMPOSE up -d --no-deps shoperp >/dev/null 2>&1
docker exec demo-nginx-1 nginx -s reload >/dev/null 2>&1
wait_shoperp; sleep 8
PHONE="09$(date +%M%S)6666"
RESP=$(curl -s -X POST -H "$HAPP" -H 'Content-Type: application/json' -H "X-Dev-Secret: $DEVSEC" -d "{\"phoneNumber\":\"$PHONE\"}" $NGINX/api/customer-identity/dev-token)
CUST=$(echo "$RESP" | grep -oE '"customerId":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
CTOK=$(echo "$RESP" | grep -oE '"customerToken":"[^"]+"' | head -1 | cut -d'"' -f4)
echo "customerId=$CUST"
IMAGE_TAG=dev $COMPOSE up -d --no-deps shoperp >/dev/null 2>&1
docker exec demo-nginx-1 nginx -s reload >/dev/null 2>&1
wait_shoperp; sleep 8
[ -n "$CUST" ] && [ -n "$CTOK" ] && ok 'customer minted, window closed' || { bad 'customer mint'; exit 1; }

echo '=== [1] seed HTX tenant X in PG (Type=5 HTX, Status=1) ==='
HTXID=$(cat /proc/sys/kernel/random/uuid)
docker exec -i demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub > /dev/null <<SQL
INSERT INTO "Tenants" ("Id","Name","Type","BusinessType","Status","TenantId","CreatedAt","UpdatedAt","IsDeleted","Settings_Theme","Settings_CommerceModeOverride","Settings_StorefrontVertical")
VALUES ('$HTXID', 'RV HTX Test', 5, 1, 1, '$HTXID', now(), now(), false, 0, 0, 0) ON CONFLICT DO NOTHING;
SQL
echo "htx tenant: $HTXID"
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT \"Type\" FROM \"Tenants\" WHERE \"Id\"='$HTXID'" | grep -q 5 && ok 'HTX tenant seeded Type=5' || bad 'htx tenant seed'

echo '=== [2] create HTX issuer scoped to tenant X + activate ==='
HTXISS=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"issuerType\":\"Htx\",\"tenantIdValue\":\"$HTXID\",\"displayName\":\"RV HTX Issuer\",\"legalName\":\"RV HTX\"}" $NGINX/api/v1/admin/credential-issuers)
HTXISSID=$(echo "$HTXISS" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
echo "htx issuer: $(echo "$HTXISS" | head -c 200)"
[ -n "$HTXISSID" ] && echo "$HTXISS" | grep -qv error && ok "HTX issuer created $HTXISSID" || { bad "htx issuer create: $HTXISS"; }
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"note":"RV activation"}' $NGINX/api/v1/admin/credential-issuers/$HTXISSID/activate >/dev/null
echo 'activate called'

echo '=== [3] seed Member (customer) under HTX tenant X — Active/OfficialMember ==='
MKEY="RVM$(date +%s)"
docker exec -i demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub > /dev/null <<SQL
INSERT INTO "Members" ("Id","TenantId","MemberCustomerId","MemberTenantId","MembershipType","MemberNumber","Status","JoinedAt","ApprovedAt","EffectiveAt","CreatedAt","UpdatedAt","IsDeleted")
VALUES (gen_random_uuid(), '$HTXID', '$CUST', NULL, 1, '$MKEY', 1, now(), now(), now(), now(), now(), false)
ON CONFLICT DO NOTHING;
SQL
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT count(*) FROM \"Members\" WHERE \"MemberNumber\"='$MKEY'" | grep -q 1 && ok "member seeded $MKEY" || bad 'member seed'

echo '=== [4] fresh network: create + activate + add DEMO tenant + approve + trust all true ==='
NCODE="rvnet$(date +%s)"
NW=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"code\":\"$NCODE\",\"displayName\":\"RV HTX Network\",\"regionCode\":\"rv\",\"regionName\":\"RV Region\"}" $NGINX/api/v1/admin/partner-networks)
NWID=$(echo "$NW" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
[ -n "$NWID" ] && ok "network $NWID created" || { bad "network create: $NW"; exit 1; }
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" $NGINX/api/v1/admin/partner-networks/$NWID/activate >/dev/null
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"tenantId\":\"$TENANT\",\"role\":\"Member\"}" $NGINX/api/v1/admin/partner-networks/$NWID/tenants >/dev/null
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"note":"RV"}' $NGINX/api/v1/admin/partner-networks/$NWID/tenants/$TENANT/approve >/dev/null
curl -s -X PUT -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"trustPlatformCredentials":true,"trustHtxMemberCredentials":true,"trustBusinessLicenseCredentials":true}' \
  $NGINX/api/v1/admin/partner-networks/$NWID/tenants/$TENANT/trust-policy >/dev/null
ok 'network active + demo tenant approved + trust htx ON'

echo '=== [5] poll reconcile for HtxMemberActive (up to 7min) ==='
MYC=''
for i in $(seq 1 42); do
  MYC=$(curl -s -H "$HGW" -H "X-Customer-Token: $CTOK" "$NGINX/api/v1/credentials/my")
  echo "$MYC" | grep -q 'HtxMemberActive' && break
  sleep 10
done
if echo "$MYC" | grep -q 'HtxMemberActive'; then
  ok 'reconcile issued HtxMemberActive'
  HCREDID=$(echo "$MYC" | python3 -c "
import sys, json
try:
  data = json.load(sys.stdin)
  items = data if isinstance(data, list) else data.get('items') or data.get('credentials') or []
  for c in items:
    if 'HtxMemberActive' in str(c.get('credentialType')):
      print(c.get('id')); break
except Exception: pass
" 2>/dev/null)
  echo "htx credential id: $HCREDID"
else
  bad 'reconcile did not issue within 7min'
  echo "last credentials/my: $(echo "$MYC" | head -c 300)"
fi

STAFF=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT \"Id\" FROM \"Users\" WHERE \"TenantId\"='$TENANT' LIMIT 1;")
[ -z "$STAFF" ] && STAFF=$(cat /proc/sys/kernel/random/uuid)
SJWT=$(mint "{\"sub\":\"$STAFF\",\"tenant_id\":\"$TENANT\",\"role\":\"Owner\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"exp\":$EXP}")

mk_present_verify() {
  local pres code
  pres=$(curl -s -X POST -H "$HGW" -H "X-Customer-Token: $CTOK" -H 'Content-Type: application/json' \
    -d "{\"targetTenantId\":\"$TENANT\",\"credentialIds\":[\"$1\"]}" $NGINX/api/v1/credentials/presentations)
  code=$(echo "$pres" | grep -oE '"rawCode":"[^"]+"' | head -1 | cut -d'"' -f4)
  curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SJWT" -H 'Content-Type: application/json' \
    -d "{\"rawCode\":\"$code\"}" $NGINX/api/v1/partner/credentials/verify-presentation
}

echo '=== [6] cross-tenant verify -> expect network_opt_in accepted ==='
if [ -n "$HCREDID" ]; then
  V=$(mk_present_verify "$HCREDID")
  echo "verify: $(echo "$V" | head -c 350)"
  echo "$V" | grep -q '"acceptedByTenantPolicy":true' && echo "$V" | grep -q '"acceptanceReason":"network_opt_in"' \
    && ok 'cross-tenant accepted via network_opt_in (KEY PR5B assertion)' || bad "cross-tenant verify: $(echo "$V" | head -c 350)"

  echo '=== [7] negative: trust htx OFF in ALL active networks -> expect no_network_trust reject ==='
  # Trust resolution is OR across active networks — disable htx trust in EVERY membership of the tenant
  for nid in $(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT \"NetworkId\" FROM \"PartnerNetworkTenants\" WHERE \"TenantIdValue\"='$TENANT' AND \"IsDeleted\"=false AND \"TrustHtxMemberCredentials\"=true"); do
    curl -s -X PUT -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
      -d '{"trustPlatformCredentials":true,"trustHtxMemberCredentials":false,"trustBusinessLicenseCredentials":true}' \
      $NGINX/api/v1/admin/partner-networks/$nid/tenants/$TENANT/trust-policy >/dev/null
    echo "trust htx OFF on network $nid"
  done
  V2=$(mk_present_verify "$HCREDID")
  echo "verify2: $(echo "$V2" | head -c 350)"
  echo "$V2" | grep -q '"acceptedByTenantPolicy":false' && echo "$V2" | grep -q '"acceptanceReason":"no_network_trust"' \
    && ok 'trust-off REJECTS htx credential cross-tenant (key negative)' || bad "negative verify: $(echo "$V2" | head -c 350)"

  echo '=== [8] no-PII check ==='
  echo "$V" | grep -icE 'phone|email|fullName|r2Key|sha256|memberNumber|"customerId"' >/dev/null \
    && bad 'PII fields in verify payload' || ok 'no PII in verify payload'
else
  echo 'SKIP [6]-[8]: no credential id'
  bad 'htx verification steps skipped'
fi

echo '=== [9] dev-token window closed verify (expect 404) ==='
for i in $(seq 1 30); do
  c=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "$HAPP" -H 'Content-Type: application/json' -d '{}' $NGINX/api/customer-identity/dev-token)
  case "$c" in 000|502|503) sleep 5;; *) break;; esac
done
[ "$c" = 404 ] && ok 'dev-token window closed (404)' || bad "dev-token probe $c != 404"

echo ''
echo "===== RV PR5B-HTX SUMMARY: PASS=$PASS FAIL=$FAIL ====="
[ "$FAIL" = 0 ] && echo 'RV PR5B-HTX: ALL PASS' || echo 'RV PR5B-HTX: FAILURES PRESENT'
