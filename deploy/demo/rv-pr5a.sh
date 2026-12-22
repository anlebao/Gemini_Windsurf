#!/bin/bash
# RV PR5A credentials flow on demo host — dev-token window discipline (inline env only).
set -uo pipefail
cd ~/repo/deploy/demo
JWT_SECRET=$(grep '^JWT_SECRET_KEY=' .env.demo | cut -d= -f2-)
TENANT=$(grep '^SHOPERP_TENANT_ID=' .env.demo | cut -d= -f2-)
NGINX='http://127.0.0.1'
HGW='Host: api2-demo.timlathay.com'
HAPP='Host: app2-demo.timlathay.com'
COMPOSE='docker compose -f docker-compose.demo.yml --env-file .env.demo'

b64url() { openssl base64 -e -A | tr '+/' '-_' | tr -d '='; }
mint() {
  local h p s
  h=$(printf '{"alg":"HS256","typ":"JWT"}' | b64url)
  p=$(printf '%s' "$1" | b64url)
  s=$(printf '%s.%s' "$h" "$p" | openssl dgst -sha256 -hmac "$JWT_SECRET" -binary | b64url)
  printf '%s.%s.%s' "$h" "$p" "$s"
}
NOW=$(date +%s); EXP=$((NOW+3600))
SYSJWT=$(mint "{\"sub\":\"00000000-0000-0000-0000-00000000aaaa\",\"role\":\"SystemAdmin\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"exp\":$EXP}")

echo '=== [0] open dev-token window (inline env) ==='
DEVSEC=$(openssl rand -hex 24)
IMAGE_TAG=dev DEV_TOKEN_SECRET="$DEVSEC" $COMPOSE up -d --no-deps shoperp >/dev/null 2>&1
docker exec demo-nginx-1 nginx -s reload >/dev/null 2>&1
for i in $(seq 1 60); do
  st=$(docker inspect -f '{{.State.Status}}' demo-shoperp-1 2>/dev/null)
  hl=$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' demo-shoperp-1 2>/dev/null)
  [ "$st" = running ] && { [ "$hl" = healthy ] || [ "$hl" = none ]; } && break
  sleep 2
done
echo "shoperp: $(docker inspect -f '{{.State.Status}}/{{if .State.Health}}{{.State.Health.Status}}{{end}}' demo-shoperp-1 2>/dev/null)"
sleep 8
code=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "$HAPP" -H 'Content-Type: application/json' -d '{}' $NGINX/api/customer-identity/dev-token)
echo "dev-token probe without secret: $code (expect 401 = window open)"

echo '=== [1] dev-token -> customer token ==='
PHONE="09$(date +%M%S)8888"
RESP=$(curl -s -X POST -H "$HAPP" -H 'Content-Type: application/json' -H "X-Dev-Secret: $DEVSEC" -d "{\"phoneNumber\":\"$PHONE\"}" $NGINX/api/customer-identity/dev-token)
echo "dev-token resp: $RESP" | head -c 400; echo
CUST=$(echo "$RESP" | grep -oE '"customerId":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
CTOK=$(echo "$RESP" | grep -oE '"customerToken":"[^"]+"' | head -1 | cut -d'"' -f4)
echo "customerId=$CUST token.len=${#CTOK}"

echo '=== [2] close dev-token window ==='
IMAGE_TAG=dev $COMPOSE up -d --no-deps shoperp >/dev/null 2>&1
docker exec demo-nginx-1 nginx -s reload >/dev/null 2>&1
for i in $(seq 1 60); do
  st=$(docker inspect -f '{{.State.Status}}' demo-shoperp-1 2>/dev/null)
  hl=$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' demo-shoperp-1 2>/dev/null)
  [ "$st" = running ] && { [ "$hl" = healthy ] || [ "$hl" = none ]; } && break
  sleep 2
done
sleep 10
echo 'window close recreate done, shoperp healthy'

echo '=== [3] get-or-create active platform issuer ==='
LST=$(curl -s -H "$HGW" -H "Authorization: Bearer $SYSJWT" "$NGINX/api/v1/admin/credential-issuers?status=Active")
ISSID=$(echo "$LST" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
if [ -z "$ISSID" ]; then
  ISS=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
    -d '{"issuerType":"Platform","displayName":"VanAn Platform (RV)","legalName":"VanAn"}' $NGINX/api/v1/admin/credential-issuers)
  ISSID=$(echo "$ISS" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)
  curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
    -d '{"note":"RV activation"}' $NGINX/api/v1/admin/credential-issuers/$ISSID/activate >/dev/null
fi
echo "issuerId=$ISSID (active)"

echo '=== [4b] seed verified vault docs (IdCardFront+Back) ==='
docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -c "
INSERT INTO \"CustomerIdentityDocuments\" (\"Id\",\"CustomerId\",\"DocType\",\"R2Key\",\"Sha256\",\"Status\",\"VerifiedByUserId\",\"VerifiedAt\",\"SourceFlow\",\"ConsentVersion\",\"FileName\",\"ContentType\",\"FileSizeBytes\",\"TenantId\",\"CreatedAt\",\"UpdatedAt\",\"IsDeleted\")
SELECT gen_random_uuid(), '$CUST', t.dt, 'rv/'||'$CUST'||'/doc'||t.dt||'.jpg', md5(random()::text), 1, '00000000-0000-0000-0000-00000000aaaa', now(), 'vault', 'v1', 'rv-doc'||t.dt||'.jpg', 'image/jpeg', 12345, '$TENANT', now(), now(), false
FROM (VALUES (1),(2)) AS t(dt);" && echo 'docs seeded: IdCardFront + IdCardBack (Verified)'

echo '=== [5] issue IdentityVerified credential ===' 
CRED=$(curl -s -X POST -H "$HGW" -H "Authorization: Bearer $SYSJWT" -H 'Content-Type: application/json' \
  -d "{\"customerId\":\"$CUST\",\"credentialType\":\"IdentityVerified\",\"idempotencyKey\":\"rv-$(date +%s)\"}" $NGINX/api/v1/admin/credentials/issue)
echo "credential: $CRED" | head -c 400; echo
CREDID=$(echo "$CRED" | grep -oE '"id":"[a-f0-9-]+"' | head -1 | cut -d'"' -f4)

echo '=== [6] customer creates presentation (VPC- code) ==='
PRES=$(curl -s -X POST -H "$HGW" -H "X-Customer-Token: $CTOK" -H 'Content-Type: application/json' \
  -d "{\"targetTenantId\":\"$TENANT\",\"credentialIds\":[\"$CREDID\"]}" $NGINX/api/v1/credentials/presentations)
echo "presentation: $PRES" | head -c 400; echo
CODE=$(echo "$PRES" | grep -oE '"rawCode":"[^"]+"' | head -1 | cut -d'"' -f4)

echo '=== [7] staff verify (1st — expect valid) ==='
STAFF=$(docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub -tAc "SELECT \"Id\" FROM \"Users\" WHERE \"TenantId\"='$TENANT' LIMIT 1;")
[ -z "$STAFF" ] && STAFF=$(cat /proc/sys/kernel/random/uuid)
SJWT=$(mint "{\"sub\":\"$STAFF\",\"tenant_id\":\"$TENANT\",\"role\":\"Owner\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"exp\":$EXP}")
V1=$(curl -s -w '\nHTTP:%{http_code}' -X POST -H "$HGW" -H "Authorization: Bearer $SJWT" -H 'Content-Type: application/json' -d "{\"rawCode\":\"$CODE\"}" $NGINX/api/v1/partner/credentials/verify-presentation)
echo "verify1: $V1"

echo '=== [8] staff verify (2nd same code — expect invalid/consumed) ==='
V2=$(curl -s -w '\nHTTP:%{http_code}' -X POST -H "$HGW" -H "Authorization: Bearer $SJWT" -H 'Content-Type: application/json' -d "{\"rawCode\":\"$CODE\"}" $NGINX/api/v1/partner/credentials/verify-presentation)
echo "verify2: $V2"

echo '=== [9] PII check on verify1 payload ==='
echo "$V1" | grep -icE 'phone|email|fullName|r2Key|sha256|memberNumber|customerId' && echo 'PII-FIELDS-FOUND' || echo 'no PII fields (only counts/type/issuer)'

echo '=== [10] dev-token closed verify (expect 404) ==='
for i in $(seq 1 30); do
  c=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "$HAPP" -H 'Content-Type: application/json' -d '{}' $NGINX/api/customer-identity/dev-token)
  case "$c" in 000|502|503) sleep 5;; *) break;; esac
done
echo "dev-token closed probe: $c"
