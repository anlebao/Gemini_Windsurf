#!/usr/bin/env bash
# PA-3: deploy hub-agent lên vanan-wg-hub — scp agent + systemd unit + internal
# API key file, enable service. Idempotent.
#
# Key: InternalLoyalty__ApiKey đọc từ .env.gateway trên vanan-gateway (cùng
# X-Internal-Api-Key contract); lưu /opt/vanan-hub/internal-api-key (600).
#
# Usage: bash scripts/edge-lab/provision/deploy-hub-agent.sh
set -euo pipefail
cd "$(dirname "$0")/../../.."
REPO_ROOT="$(pwd)"

PROJECT="${PROJECT:-vanan-prod}"
HUB_VM="${HUB_VM:-vanan-wg-hub}"
HUB_ZONE="${HUB_ZONE:-asia-southeast2-a}"
GW_VM="${GW_VM:-vanan-gateway}"
GW_ZONE="${GW_ZONE:-asia-southeast1-a}"

gssh() { gcloud compute ssh "$1" --zone="$2" --project="$PROJECT" --command="$3" --quiet; }
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; exit 1; }

echo "=== deploy-hub-agent → $HUB_VM ==="

# 1. Internal API key from gateway env (shared X-Internal-Api-Key contract).
# .env.gateway uses single-underscore name INTERNAL_LOYALTY_API_KEY; the app maps
# it to config InternalLoyalty:ApiKey (InternalApiKeyAttribute reads that key).
API_KEY="$(gssh "$GW_VM" "$GW_ZONE" \
    "sudo grep -E '^(INTERNAL_LOYALTY_API_KEY|InternalLoyalty__ApiKey)=' /opt/vanan/.env.gateway | head -1 | cut -d= -f2-" | tr -d '[:space:]')"
[ -n "$API_KEY" ] || fail "internal API key not found in .env.gateway"
pass "fetched internal API key (${#API_KEY} chars)"

# 2. Stage agent + unit + key
gcloud compute scp "$REPO_ROOT/deploy/hub/hub-agent.sh" "$REPO_ROOT/deploy/hub/hub-agent.service" \
    "$HUB_VM:/tmp/" --zone="$HUB_ZONE" --project="$PROJECT" --quiet
gssh "$HUB_VM" "$HUB_ZONE" "sudo mkdir -p /opt/vanan-hub &&
    sudo mv /tmp/hub-agent.sh /opt/vanan-hub/hub-agent.sh &&
    sudo mv /tmp/hub-agent.service /etc/systemd/system/hub-agent.service &&
    sudo chmod +x /opt/vanan-hub/hub-agent.sh &&
    echo '$API_KEY' | sudo tee /opt/vanan-hub/internal-api-key >/dev/null &&
    sudo chmod 600 /opt/vanan-hub/internal-api-key &&
    sudo systemctl daemon-reload &&
    sudo systemctl enable hub-agent &&
    sudo systemctl restart hub-agent"
pass "agent + unit + key installed, service enabled"

# 3. Verify running
gssh "$HUB_VM" "$HUB_ZONE" "sudo systemctl is-active hub-agent && sudo journalctl -u hub-agent -n 5 --no-pager"
pass "hub-agent active on $HUB_VM"
echo "=== deploy-hub-agent: done ==="
