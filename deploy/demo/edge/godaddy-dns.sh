#!/usr/bin/env bash
# deploy/demo/edge/godaddy-dns.sh — tạo DNS records demo trên GoDaddy.
# GoDaddy API auth: header "Authorization: sso-key <KEY>:<SECRET>"
#   export GODADDY_CREDS="<key>:<secret>"   # GH secret GODADDY_API_KEY là write-only,
#                                          # cần cung cấp giá trị 1 lần cho session.
# Usage: bash godaddy-dns.sh <EDGE_PUBLIC_IP> [domain] [subdomain-prefix]
# Mặc định: tạo *.demo + demo A records cho khachvip.online → <EDGE_PUBLIC_IP>
set -euo pipefail

EDGE_IP="${1:?usage: godaddy-dns.sh <edge-ip> [domain] [prefix]}"
DOMAIN="${2:-khachvip.online}"
PREFIX="${3:-demo}"
: "${GODADDY_CREDS:?export GODADDY_CREDS=<key>:<secret> trước}"

API="https://api.godaddy.com/v1/domains/${DOMAIN}/records"
AUTH="Authorization: sso-key ${GODADDY_CREDS}"

put_record() { # <type> <name> <ip>
  curl -fsS -X PUT "${API}/$1/$2" -H "$AUTH" -H 'Content-Type: application/json' \
    --data "[{\"data\":\"$3\",\"ttl\":600}]" && echo "  → $1 $2 = $3"
}

echo "== A records ${PREFIX}.${DOMAIN} + *.${PREFIX}.${DOMAIN} → ${EDGE_IP} =="
put_record A "${PREFIX}" "${EDGE_IP}"
put_record A "*.${PREFIX}" "${EDGE_IP}"
echo "Done. Verify: dig +short api2.${PREFIX}.${DOMAIN}"
