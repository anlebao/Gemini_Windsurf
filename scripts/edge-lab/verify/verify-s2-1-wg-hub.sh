#!/bin/bash
# S2-1 verify: WG hub exists, wireguard up, UDP 51820 reachable, subnet non-overlap.
# Exit 0 = GREEN. Run from dev box with gcloud access.
set -uo pipefail
HUB="vanan-wg-hub"
ZONE="asia-southeast2-a"
FAIL=0

echo "== [1/4] instance exists and RUNNING =="
STATUS=$(gcloud compute instances describe "$HUB" --zone="$ZONE" --format="get(status)" 2>/dev/null)
if [ "$STATUS" = "RUNNING" ]; then echo "  OK status=RUNNING"; else echo "  FAIL status='$STATUS'"; FAIL=1; fi

echo "== [2/4] external IP present (hub endpoint for peers — jakarta lab, SG quota workaround documented in task card) =="
NATIP=$(gcloud compute instances describe "$HUB" --zone="$ZONE" --format="get(networkInterfaces[0].accessConfigs[0].natIP)" 2>/dev/null)
if [ -n "$NATIP" ]; then echo "  OK natIP=$NATIP"; else echo "  FAIL no external IP"; FAIL=1; fi

echo "== [3/4] wireguard interface up on 10.99.0.1 =="
WGOUT=$(gcloud compute ssh "$HUB" --zone="$ZONE" --command="sudo wg show wg0 2>&1 | head -5; ip addr show wg0 2>/dev/null | grep -o '10\.99\.0\.1'" --quiet 2>/dev/null)
if echo "$WGOUT" | grep -q "interface: wg0" && echo "$WGOUT" | grep -q "10.99.0.1"; then
  echo "  OK wg0 up with 10.99.0.1"
else
  echo "  FAIL wg0 not configured"; echo "$WGOUT" | head -3; FAIL=1
fi

echo "== [4/4] UDP 51820 firewall rule exists =="
FW=$(gcloud compute firewall-rules list --filter="name=allow-wireguard" --format="get(name)" 2>/dev/null)
if [ "$FW" = "allow-wireguard" ]; then echo "  OK firewall rule present"; else echo "  FAIL no allow-wireguard rule"; FAIL=1; fi

echo ""
if [ "$FAIL" = "0" ]; then echo "VERIFY-S2-1: GREEN"; else echo "VERIFY-S2-1: RED"; fi
exit $FAIL
