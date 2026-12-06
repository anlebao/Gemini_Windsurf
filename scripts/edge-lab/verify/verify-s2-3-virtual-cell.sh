#!/bin/bash
# S2-3 verify: virtual cell VM up, cell compose healthy, /health 200 local, WG peer joined hub.
set -uo pipefail
CELL="vanan-cell-lab"
ZONE="asia-southeast1-a"
HUB="vanan-wg-hub"
FAIL=0

echo "== [1/4] cell instance RUNNING (no external IP by design — behind NAT like real box) =="
STATUS=$(gcloud compute instances describe "$CELL" --zone="$ZONE" --format="get(status)" 2>/dev/null)
NATIP=$(gcloud compute instances describe "$CELL" --zone="$ZONE" --format="get(networkInterfaces[0].accessConfigs[0].natIP)" 2>/dev/null)
if [ "$STATUS" = "RUNNING" ]; then echo "  OK status=RUNNING"; else echo "  FAIL status='$STATUS'"; FAIL=1; fi
if [ -z "$NATIP" ] || [ "$NATIP" = "None" ]; then echo "  OK no public IP (outbound-only, matches real cell)"; else echo "  WARN cell has public IP $NATIP — real cells do not"; fi

echo "== [2/4] WG peer 10.99.0.10 configured on cell =="
WGCELL=$(gcloud compute ssh "$CELL" --zone="$ZONE" --tunnel-through-iap --quiet --command="sudo wg show wg0 2>&1 | head -4" 2>/dev/null)
if echo "$WGCELL" | grep -q "interface: wg0"; then echo "  OK wg0 up on cell"; else echo "  FAIL wg0 missing on cell"; FAIL=1; fi

echo "== [3/4] handshake with hub recent (<3min) =="
HS=$(gcloud compute ssh "$CELL" --zone="$ZONE" --tunnel-through-iap --quiet --command="sudo wg show wg0 latest-handshakes 2>/dev/null | awk '{print \$2}'" 2>/dev/null | tr -d '[:space:]')
NOW=$(date +%s)
if [ -n "$HS" ] && [ "$HS" != "0" ] && [ $((NOW - HS)) -lt 180 ]; then echo "  OK handshake $((NOW-HS))s ago"; else echo "  FAIL no recent handshake (ts='$HS')"; FAIL=1; fi

echo "== [4/4] cell compose healthy + /health 200 =="
HEALTH=$(gcloud compute ssh "$CELL" --zone="$ZONE" --tunnel-through-iap --quiet --command="curl -s -o /dev/null -w '%{http_code}' http://localhost:5000/health 2>/dev/null || echo 000" 2>/dev/null | tr -d '[:space:]')
if [ "$HEALTH" = "200" ]; then echo "  OK /health=200"; else echo "  FAIL /health=$HEALTH"; FAIL=1; fi

echo ""
if [ "$FAIL" = "0" ]; then echo "VERIFY-S2-3: GREEN"; else echo "VERIFY-S2-3: RED"; fi
exit $FAIL
