#!/bin/bash
# S2-2 verify: public traffic reaches cell through relay on control plane via WG tunnel.
set -uo pipefail
FAIL=0
RELAY_HOST="${1:-api-labcell.khachvip.online}"

echo "== [1/2] relay public endpoint returns cell /health =="
CODE=$(curl -s -o /dev/null -w '%{http_code}' --max-time 15 "https://$RELAY_HOST/health" 2>/dev/null || echo 000)
if [ "$CODE" = "200" ]; then echo "  OK https://$RELAY_HOST/health=200"; else echo "  FAIL code=$CODE"; FAIL=1; fi

echo "== [2/2] latency measurement relay+WG (D-3 evidence) =="
LAT=$(curl -s -o /dev/null -w '%{time_total}' --max-time 15 "https://$RELAY_HOST/health" 2>/dev/null || echo "0")
echo "  latency_total=${LAT}s (record in task card evidence)"
if [ "$CODE" != "200" ]; then FAIL=1; fi

echo ""
if [ "$FAIL" = "0" ]; then echo "VERIFY-S2-2: GREEN latency=${LAT}s"; else echo "VERIFY-S2-2: RED"; fi
exit $FAIL
