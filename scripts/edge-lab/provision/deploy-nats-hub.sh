#!/bin/bash
# S2-8 deploy: NATS edge hub trên vanan-wg-hub — scp compose+conf → up → check leaf listen.
# Idempotent. Chạy từ dev box.
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
CELLS_JSON="$REPO_ROOT/cells.json"
# Windows Python không resolve path /c/ — chuyển sang native khi có cygpath
command -v cygpath >/dev/null 2>&1 && CELLS_JSON="$(cygpath -w "$CELLS_JSON")"

HUB_VM=$(python -c "import json; print(json.load(open('$CELLS_JSON'))['hub']['gcpInstance'])")
HUB_ZONE=$(python -c "import json; print(json.load(open('$CELLS_JSON'))['hub']['gcpZone'])")
HUB_WGIP=$(python -c "import json; print(json.load(open('$CELLS_JSON'))['hub']['wgIp'])")

echo "== deploy-nats-hub: $HUB_VM@$HUB_ZONE leaf@$HUB_WGIP:7422 =="

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3"; }

# 0. Docker + compose v2 trên hub (idempotent — provision-wg-hub.sh chỉ cài WG)
gssh "$HUB_VM" "$HUB_ZONE" '
  if ! command -v docker >/dev/null 2>&1; then
    sudo apt-get update -qq && sudo apt-get install -y -qq docker.io >/dev/null 2>&1
    sudo systemctl enable --now docker >/dev/null 2>&1
  fi
  if ! docker compose version >/dev/null 2>&1; then
    sudo mkdir -p /usr/local/libexec/docker/cli-plugins
    sudo curl -fsSL "https://github.com/docker/compose/releases/download/v2.30.3/docker-compose-linux-x86_64" \
      -o /usr/local/libexec/docker/cli-plugins/docker-compose
    sudo chmod +x /usr/local/libexec/docker/cli-plugins/docker-compose
  fi
  docker compose version | head -1
'

gssh "$HUB_VM" "$HUB_ZONE" 'sudo mkdir -p /opt/vanan-edge-hub && sudo chmod 777 /opt/vanan-edge-hub'
gcloud compute scp "$REPO_ROOT/deploy/hub/docker-compose.nats-hub.yml" "$REPO_ROOT/deploy/hub/nats-hub-leaf.conf" \
  "$HUB_VM:/tmp/" --zone="$HUB_ZONE" --quiet
gssh "$HUB_VM" "$HUB_ZONE" '
  sudo cp /tmp/docker-compose.nats-hub.yml /tmp/nats-hub-leaf.conf /opt/vanan-edge-hub/
  cd /opt/vanan-edge-hub
  sudo docker compose -f docker-compose.nats-hub.yml up -d
'
# leaf listener check — trên WG IP
sleep 5
gssh "$HUB_VM" "$HUB_ZONE" "sudo ss -tlnp | grep 7422 || echo 'WARN: leaf port not listening'; sudo docker ps --format '{{.Names}} {{.Status}}'"
echo "DEPLOY-NATS-HUB: done"
