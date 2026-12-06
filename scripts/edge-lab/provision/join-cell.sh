#!/bin/bash
# S2-3a orchestrator — chạy từ dev box với gcloud access.
# Join 1 cell vào WG hub: provision trên cell → capture pubkey → add peer trên hub
# → kiểm tra handshake. Idempotent end-to-end.
#
# Usage: bash scripts/edge-lab/provision/join-cell.sh [cell-code]   (default: cell-lab)
# Input: cells.json — resolve gcpInstance/gcpZone/wgIp theo cell code; hub từ section "hub".
#
# Design notes:
# - Cell chỉ reachable qua WG sau này — NHƯNG lần provision đầu cần ext IP của cell
#   (GCP ssh). Box thật sẽ do installer on-box tự join (S5) — lab dùng gcloud ssh.
# - Private keys sinh TRÊN VM, không rời máy.
# - plink/gcloud ssh host-key prompt lần đầu: workaround `echo y |` (learning S2-1).
set -euo pipefail

CELL_CODE="${1:-cell-lab}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
CELLS_JSON="$REPO_ROOT/cells.json"

json_get() { python -c "import json,sys; d=json.load(open(sys.argv[1])); print(eval(sys.argv[2]))" "$CELLS_JSON" "$1"; }

CELL_VM=$(json_get "[c['gcpInstance'] for c in d['cells'] if c['code']=='$CELL_CODE'][0]")
CELL_ZONE=$(json_get "[c['gcpZone'] for c in d['cells'] if c['code']=='$CELL_CODE'][0]")
CELL_WG_IP=$(json_get "[c['wgIp'] for c in d['cells'] if c['code']=='$CELL_CODE'][0]")
HUB_VM=$(json_get "d['hub']['gcpInstance']")
HUB_ZONE=$(json_get "d['hub']['gcpZone']")
HUB_PORT=$(json_get "d['hub']['listenPort']")

echo "== join-cell: $CELL_CODE ($CELL_VM@$CELL_ZONE wg=$CELL_WG_IP) → hub $HUB_VM@$HUB_ZONE =="

# 0. Hub endpoint = ext IP động (không hardcode — lab VM có thể recreate)
HUB_EXT=$(gcloud compute instances describe "$HUB_VM" --zone="$HUB_ZONE" \
  --format="get(networkInterfaces[0].accessConfigs[0].natIP)")
HUB_ENDPOINT="${HUB_EXT}:${HUB_PORT}"
echo "hub endpoint: $HUB_ENDPOINT"

# gcloud ssh wrapper — echo y | cho host-key prompt lần đầu mỗi host
gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3"; }

# 1. Fetch hub pubkey
HUB_PUBKEY=$(gssh "$HUB_VM" "$HUB_ZONE" 'sudo cat /etc/wireguard/hub-public.key' | tr -d '[:space:]')
[ -n "$HUB_PUBKEY" ] || { echo "ERROR: cannot read hub public key"; exit 1; }
echo "hub pubkey: ${HUB_PUBKEY:0:12}..."

# 2. Provision cell (scp script + chạy nohup on-box + poll log)
#    Long-lived plink SSH rất flaky trên dev box này — provision chạy nền trên
#    VM, ta chỉ poll log qua short commands.
gcloud compute scp "$SCRIPT_DIR/provision-cell.sh" "$CELL_VM:/tmp/provision-cell.sh" --zone="$CELL_ZONE" --quiet
gssh "$CELL_VM" "$CELL_ZONE" \
  "sudo CELL_WG_IP='$CELL_WG_IP' HUB_PUBKEY='$HUB_PUBKEY' HUB_ENDPOINT='$HUB_ENDPOINT' nohup bash /tmp/provision-cell.sh > /tmp/provision-cell.log 2>&1 & echo PROV-STARTED"
for i in $(seq 1 24); do
  sleep 10
  ST=$(gssh "$CELL_VM" "$CELL_ZONE" 'if grep -q "CELL-PUBKEY:" /tmp/provision-cell.log 2>/dev/null; then echo DONE; elif grep -q "ERROR" /tmp/provision-cell.log 2>/dev/null; then echo ERROR; else echo RUNNING; fi' | tr -d '[:space:]')
  echo "  provision status: $ST ($((i*10))s)"
  [ "$ST" = "DONE" ] && break
  [ "$ST" = "ERROR" ] && { gssh "$CELL_VM" "$CELL_ZONE" 'cat /tmp/provision-cell.log'; echo "ERROR: provision failed"; exit 1; }
done
OUT=$(gssh "$CELL_VM" "$CELL_ZONE" 'cat /tmp/provision-cell.log')
echo "$OUT"
CELL_PUBKEY=$(echo "$OUT" | awk '/CELL-PUBKEY:/{print $NF}')
[ -n "$CELL_PUBKEY" ] || { echo "ERROR: no CELL-PUBKEY from provision output"; exit 1; }
echo "cell pubkey: ${CELL_PUBKEY:0:12}..."

# 3. Register peer trên hub
gcloud compute scp "$SCRIPT_DIR/hub-add-peer.sh" "$HUB_VM:/tmp/hub-add-peer.sh" --zone="$HUB_ZONE" --quiet
gssh "$HUB_VM" "$HUB_ZONE" \
  "sudo PEER_PUBKEY='$CELL_PUBKEY' PEER_WG_IP='$CELL_WG_IP' bash /tmp/hub-add-peer.sh"

# 4. Handshake check (keepalive 25s — chờ tới 60s)
echo "== waiting handshake =="
for i in 1 2 3 4 5 6; do
  sleep 10
  HS=$(gssh "$CELL_VM" "$CELL_ZONE" 'sudo wg show wg0 latest-handshakes 2>/dev/null | awk "{print \$2}"' | tr -d '[:space:]')
  NOW=$(date +%s)
  if [ -n "$HS" ] && [ "$HS" != "0" ] && [ $((NOW - HS)) -lt 120 ]; then
    echo "handshake OK ($((NOW-HS))s ago)"
    echo "JOIN-CELL: done — $CELL_CODE joined $CELL_WG_IP"
    exit 0
  fi
  echo "  ...no handshake yet (attempt $i/6)"
done
echo "ERROR: no handshake after 60s — check hub firewall/endpoint"
exit 1
