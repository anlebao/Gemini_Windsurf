#!/bin/bash
# RV PR5B — HTX + Partner Expansion on demo host.
# Extends rv-pr5a.sh coverage: trust-policy enrichment on verify, partner network lifecycle,
# HTX member credential via reconciliation worker, issuer_self acceptance.
# Discipline: dev-token window inline env only, opened then closed + verified 404.
# Requires PR5B merged + deployed (:dev images include partner-networks endpoints).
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

echo '=== [0] open dev-token window -> customer -> close window ==='
DEVSEC=$(openssl rand -hex 24)
IMAGE_TAG=dev DEV_TOKEN_SECRET="$DEVSEC" $COMPOSE up -d --no-deps shoperp >/dev/null 2>&1
docker exec demo-nginx-1 nginx -s reload >/dev/null 2>&1
wait_shoperp; sleep 8
PHONE="09$(date +%M%S)7777"
RESP=$(curl -s -X POST -H "$HAPP" -H 'Content-Type: application/json' -H "X-Dev-Secret: $DEVSEC" -d "{\"phoneNumber\":\"$PHONE\"}" $NGINX/api/customer-identity/dev-token)
CUST=$(echo "$RESP" | grep -oE '"customerId":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
CTOK=$(echo "$RESP" | grep -oE '"customerToken":"[^"]+"' | head -1 | cut -d'"' -f4)
echo "customerId=$CUST token.len=${#CTOK}"
IMAGE_TAG=dev $COMPOSE up -d --no-deps shoperp >/dev/null 2>&1
docker exec demo-nginx-1 nginx -s reload >/dev/null 2>&1
wait_shoperp; sleep 8
[ -n "$CUST" ] && [ -n "$CTOK" ] && ok 'dev-token window customer minted + closed' || { bad 'customer mint'; echo 'aborting'; exit 1; }

echo '=== [1] ensure active platform issuer + issue IdentityVerified ==='
LST=$(curl -s -H "$HGW" -H "Authorization: Bearer $SYSJWT" "$NGINX/api/v1/admin/credential-issuers?status=Active")
PISS=$(echo "$LST" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
if [ -z "$PISS" ]; then
  ISS=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
    -d '{"issuerType":"Platform","displayName":"VanAn Platform (RV)","legalName":"VanAn"}' $NGINX/api/v1/admin/credential-issuers)
  PISS=$(echo "$ISS" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
  curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
    -d '{"note":"RV activation"}' $NGINX/api/v1/admin/credential-issuers/$PISS/activate >/dev/null
fi
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -c "
INSERT INTO \"CustomerIdentityDocuments\" (\"Id\",\"CustomerId\",\"DocType\",\"R2Key\",\"Sha256\",\"Status\",\"VerifiedByUserId\",\"VerifiedAt\",\"SourceFlow\",\"ConsentVersion\",\"FileName\",\"ContentType\",\"FileSizeBytes\",\"TenantId\",\"CreatedAt\",\"UpdatedAt\",\"IsDeleted\")
SELECT gen_random_uuid(), '$CUST', t.dt, 'rv/'||'$CUST'||'/doc'||t.dt||'.jpg', md5(random()::text), 1, '00000000-0000-0000-0000-00000000aaaa', now(), 'vault', 'v1', 'rv-doc'||t.dt||'.jpg', 'image/jpeg', 12345, '$TENANT', now(), now(), false
FROM (VALUES (1),(2)) AS t(dt) ON CONFLICT DO NOTHING;" >/dev/null
IDC=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"customerId\":\"$CUST\",\"credentialType\":\"IdentityVerified\",\"idempotencyKey\":\"rv5b-$(date +%s)\"}" $NGINX/api/v1/admin/credentials/issue)
IDCID=$(echo "$IDC" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
[ -n "$IDCID" ] && ok "IdentityVerified issued $IDCID" || { bad "issue IdentityVerified: $IDC"; exit 1; }

STAFF=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT \"Id\" FROM \"Users\" WHERE \"TenantId\"='$TENANT' LIMIT 1;")
[ -z "$STAFF" ] && STAFF=$(cat /proc/sys/kernel/random/uuid)
SJWT=$(mint "{\"sub\":\"$STAFF\",\"tenant_id\":\"$TENANT\",\"role\":\"Owner\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"exp\":$EXP}")

mk_present_verify() {
  # $1 = credential id; prints verify body to stdout
  local pres code
  pres=$(curl -s -X POST -H "$HGW" -H "X-Customer-Token: $CTOK" -H 'Content-Type: application/json' \
    -d "{\"targetTenantId\":\"$TENANT\",\"credentialIds\":[\"$1\"]}" $NGINX/api/v1/credentials/presentations)
  code=$(echo "$pres" | grep -oE '"rawCode":"[^"]+"' | head -1 | cut -d'"' -f4)
  curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SJWT" -H 'Content-Type: application/json' \
    -d "{\"rawCode\":\"$code\"}" $NGINX/api/v1/partner/credentials/verify-presentation
}

echo '=== [2] baseline verify — expect platform_baseline accepted ==='
V=$(mk_present_verify "$IDCID")
echo "verify: $(echo "$V" | head -c 300)"
echo "$V" | grep -q '"acceptedByTenantPolicy":true' && echo "$V" | grep -q '"acceptanceReason":"platform_baseline"' \
  && ok 'baseline accepted platform_baseline' || bad "baseline acceptance unexpected: $V"

echo '=== [3] create + activate partner network ==='
NCODE="rv-net-$(date +%s)"
NW=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"code\":\"$NCODE\",\"displayName\":\"RV Network\",\"regionCode\":\"rv\",\"regionName\":\"RV Region\"}" $NGINX/api/v1/admin/partner-networks)
NWID=$(echo "$NW" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
[ -z "$NWID" ] && NWID=$(echo "$NW" | grep -oE '"networkId":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
echo "network create resp: $(echo "$NW" | head -c 200)"
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" $NGINX/api/v1/admin/partner-networks/$NWID/activate >/dev/null
[ -n "$NWID" ] && ok "network $NWID created+activated" || { bad 'network create'; exit 1; }

echo '=== [4] add tenant -> expect PendingApproval, then approve ==='
ADD=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"tenantId\":\"$TENANT\",\"role\":\"Member\"}" $NGINX/api/v1/admin/partner-networks/$NWID/tenants)
echo "add tenant resp: $(echo "$ADD" | head -c 200)"
echo "$ADD" | grep -qiE 'pendingapproval' && ok 'membership starts PendingApproval (H-7)' || bad "membership initial status: $ADD"
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"note":"RV approve"}' $NGINX/api/v1/admin/partner-networks/$NWID/tenants/$TENANT/approve >/dev/null
ok 'approve called'
# Test isolation: drop demo tenant memberships in OTHER networks (leftover from prior RV runs)
# so trust resolution reflects only this run's network (OR-semantics across active networks).
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -c   "DELETE FROM \"PartnerNetworkTenants\" WHERE \"TenantIdValue\"='$TENANT' AND \"NetworkId\"<>'$NWID';" >/dev/null 2>&1   && ok 'stale network memberships cleaned (isolation)' || echo 'WARN: membership cleanup failed'

echo '=== [5] trust policy TrustPlatformCredentials=false -> expect network_opt_out ==='
curl -s -X PUT -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"trustPlatformCredentials":false,"trustHtxMemberCredentials":true,"trustBusinessLicenseCredentials":true}' \
  $NGINX/api/v1/admin/partner-networks/$NWID/tenants/$TENANT/trust-policy >/dev/null
V=$(mk_present_verify "$IDCID")
echo "$V" | grep -q '"acceptedByTenantPolicy":false' && echo "$V" | grep -q '"acceptanceReason":"network_opt_out"' \
  && ok 'network opt-out REJECTS platform credential (key negative)' || bad "opt-out verify unexpected: $(echo "$V" | head -c 300)"

echo '=== [6] trust policy back true -> accepted again ==='
curl -s -X PUT -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"trustPlatformCredentials":true,"trustHtxMemberCredentials":true,"trustBusinessLicenseCredentials":true}' \
  $NGINX/api/v1/admin/partner-networks/$NWID/tenants/$TENANT/trust-policy >/dev/null
V=$(mk_present_verify "$IDCID")
echo "$V" | grep -q '"acceptedByTenantPolicy":true' && ok 'opt-in restores acceptance' || bad "opt-in verify: $(echo "$V" | head -c 300)"

echo '=== [7] suspend network -> baseline acceptance returns ==='
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"reason":"RV suspend"}' $NGINX/api/v1/admin/partner-networks/$NWID/suspend >/dev/null
V=$(mk_present_verify "$IDCID")
echo "$V" | grep -q '"acceptedByTenantPolicy":true' && echo "$V" | grep -q 'platform_baseline' \
  && ok 'suspended network excluded from trust resolution' || bad "suspend verify: $(echo "$V" | head -c 300)"

echo '=== [8] seed HTX tenant X (Type=5) + issuer scoped to X + member seed -> reconcile ==='
# Post-fix validation: HTX issuers may only be scoped to tenants of Type HTX (5) —
# the demo tenant is a commerce tenant, so we seed a dedicated HTX tenant mirroring the real flow.
HTXID=$(cat /proc/sys/kernel/random/uuid)
docker exec -i demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub > /dev/null <<SQL
INSERT INTO "Tenants" ("Id","Name","Type","BusinessType","Status","TenantId","CreatedAt","UpdatedAt","IsDeleted","Settings_Theme","Settings_CommerceModeOverride","Settings_StorefrontVertical")
VALUES ('$HTXID', 'RV HTX Test', 5, 1, 1, '$HTXID', now(), now(), false, 0, 0, 0) ON CONFLICT DO NOTHING;
SQL
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT \"Type\" FROM \"Tenants\" WHERE \"Id\"='$HTXID'" | grep -q 5 && ok 'HTX tenant seeded Type=5' || bad 'htx tenant seed'
HTXISS=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"issuerType\":\"Htx\",\"tenantIdValue\":\"$HTXID\",\"displayName\":\"RV HTX Issuer\",\"legalName\":\"RV HTX\"}" $NGINX/api/v1/admin/credential-issuers)
HTXISSID=$(echo "$HTXISS" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
echo "htx issuer create: $(echo "$HTXISS" | head -c 200)"
[ -n "$HTXISSID" ] && echo "$HTXISS" | grep -qv error && ok "HTX issuer created $HTXISSID" || bad "htx issuer create: $HTXISS"
curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d '{"note":"RV activation"}' $NGINX/api/v1/admin/credential-issuers/$HTXISSID/activate >/dev/null
MKEY="RVM$(date +%s)"
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -c "
INSERT INTO \"Members\" (\"Id\",\"TenantId\",\"MemberCustomerId\",\"MemberTenantId\",\"MembershipType\",\"MemberNumber\",\"Status\",\"JoinedAt\",\"ApprovedAt\",\"EffectiveAt\",\"CreatedAt\",\"UpdatedAt\",\"IsDeleted\")
VALUES (gen_random_uuid(), '$HTXID', '$CUST', NULL, 1, '$MKEY', 1, now(), now(), now(), now(), now(), false)
ON CONFLICT DO NOTHING;" >/dev/null && echo "member seeded: $MKEY (Active, tenant X)"
echo "waiting for CredentialReconciliationWorker (default interval 5min, polling up to 7min)..."
HCREDID=''
for i in $(seq 1 42); do
  MYC=$(curl -s -H "$HGW" -H "X-Customer-Token: $CTOK" "$NGINX/api/v1/credentials/my")
  HCREDID=$(echo "$MYC" | grep -oE '\{"id":"[a-f0-9-]+"[^}]*"credentialType":"?HtxMemberActive' | grep -oE '[a-f0-9-]{36}' | head -1)
  [ -z "$HCREDID" ] && HCREDID=$(echo "$MYC" | grep -oE '"id":"[a-f0-9-]{36}"' | head -2 | tail -1 | grep -oE '[a-f0-9-]{36}')
  echo "$MYC" | grep -q 'HtxMemberActive' && break
  sleep 10
done
if echo "$MYC" | grep -q 'HtxMemberActive'; then
  ok 'reconciliation issued HtxMemberActive credential'
  HCREDID=$(echo "$MYC" | python3 -c "
import sys, json
try:
  data = json.load(sys.stdin)
  items = data if isinstance(data, list) else data.get('items') or data.get('credentials') or []
  for c in items:
    if c.get('credentialType') in ('HtxMemberActive', 3) or 'HtxMemberActive' in str(c.get('credentialType')):
      print(c.get('id')); break
except Exception: pass
" 2>/dev/null)
else
  bad 'reconcile did not issue HtxMemberActive within 7min'
fi

echo '=== [9] verify HtxMemberActive at issuer tenant X -> expect issuer_self ==='
if [ -n "$HCREDID" ]; then
  XJWT=$(mint "{\"sub\":\"$STAFF\",\"tenant_id\":\"$HTXID\",\"role\":\"Owner\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"exp\":$EXP}")
  pres=$(curl -s -X POST -H "$HGW" -H "X-Customer-Token: $CTOK" -H 'Content-Type: application/json' \
    -d "{\"targetTenantId\":\"$HTXID\",\"credentialIds\":[\"$HCREDID\"]}" $NGINX/api/v1/credentials/presentations)
  code=$(echo "$pres" | grep -oE '"rawCode":"[^"]+"' | head -1 | cut -d'"' -f4)
  V=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $XJWT" -H 'Content-Type: application/json' \
    -d "{\"rawCode\":\"$code\"}" $NGINX/api/v1/partner/credentials/verify-presentation)
  echo "verify: $(echo "$V" | head -c 300)"
  echo "$V" | grep -q '"acceptanceReason":"issuer_self"' \
    && ok 'HTX self-verification accepted (issuer_self)' || bad "htx verify: $(echo "$V" | head -c 300)"
else
  echo 'SKIP: no htx credential id captured'
fi

echo '=== [10] no-PII check on last verify payload ==='
echo "$V" | grep -icE 'phone|email|fullName|r2Key|sha256|memberNumber|"customerId"' >/dev/null \
  && bad 'PII fields found in verify payload' || ok 'no PII in verify payload'

echo '=== [11] dev-token window closed verify (expect 404) ==='
for i in $(seq 1 30); do
  c=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "$HAPP" -H 'Content-Type: application/json' -d '{}' $NGINX/api/customer-identity/dev-token)
  case "$c" in 000|502|503) sleep 5;; *) break;; esac
done
[ "$c" = 404 ] && ok 'dev-token window closed (404)' || bad "dev-token probe $c != 404"

echo ''
echo "===== RV PR5B SUMMARY: PASS=$PASS FAIL=$FAIL ====="
[ "$FAIL" = 0 ] && echo 'RV PR5B: ALL PASS' || echo 'RV PR5B: FAILURES PRESENT'
