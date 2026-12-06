#!/usr/bin/env bash
# pa-3-hub-agent.sh — PA-3 verify: hub-agent reconcile adds a desired peer to
# wg0 runtime + wg0.conf on vanan-wg-hub, driven by a static-file stub
# (python3 -m http.server serving the wg-peers JSON).
#
# Asserts runtime peer + persisted block, then cleans the test peer back out.
# Usage: bash scripts/edge-lab/verify/pa-3-hub-agent.sh
set -euo pipefail
cd "$(dirname "$0")/../../.."
REPO_ROOT="$(pwd)"

PROJECT="${PROJECT:-vanan-prod}"
HUB_VM="${HUB_VM:-vanan-wg-hub}"
HUB_ZONE="${HUB_ZONE:-asia-southeast2-a}"

gssh() { gcloud compute ssh "$1" --zone="$2" --project="$PROJECT" --command="$3" --quiet; }
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; exit 1; }

echo "=== PA-3 verify: hub-agent reconcile on $HUB_VM (stub-driven) ==="

# 1. Stage agent + remote runner
gcloud compute scp "$REPO_ROOT/deploy/hub/hub-agent.sh" "$HUB_VM:/tmp/hub-agent.sh" \
    --zone="$HUB_ZONE" --project="$PROJECT" --quiet

cat > /tmp/pa3-run.sh <<'RUNNER'
set -euo pipefail
T=/tmp/hub-agent-test
rm -rf $T && mkdir -p $T/peers/api/v1/cells

# Desired peer set served by static file stub (GET path = file path)
TEST_PUB="$(wg genkey | wg pubkey)"
cat > $T/peers/api/v1/cells/wg-peers <<EOF
[{"pubkey":"$TEST_PUB","wgIp":"10.99.0.250"}]
EOF
echo "test pubkey: $TEST_PUB"
echo "$TEST_PUB" > $T/testpub
echo "dummy-key" > $T/key

cd $T/peers && python3 -m http.server 18779 >/dev/null 2>&1 &
STUB=$!
sleep 1

RUN_ONCE=1 PEERS_URL="http://127.0.0.1:18779/api/v1/cells/wg-peers" \
  KEY_FILE=$T/key bash /tmp/hub-agent.sh
kill $STUB 2>/dev/null || true

echo "--- asserts ---"
wg show wg0 peers | grep -qF "$TEST_PUB" && echo "A1 runtime peer added: OK" || echo "A1 runtime peer: MISSING"
wg show wg0 allowed-ips | grep -qF "10.99.0.250/32" && echo "A2 allowed-ips: OK" || echo "A2 allowed-ips: MISSING"
grep -qF "PublicKey = $TEST_PUB" /etc/wireguard/wg0.conf && echo "A3 persisted wg0.conf: OK" || echo "A3 persist: MISSING"
grep -qF "AllowedIPs = 10.99.0.250/32" /etc/wireguard/wg0.conf && echo "A4 conf allowed-ips: OK" || echo "A4: MISSING"

# cleanup — remove test peer (runtime + conf block)
wg set wg0 peer "$TEST_PUB" remove 2>/dev/null || true
python3 - <<PYEOF
import re
conf = open("/etc/wireguard/wg0.conf").read()
conf = re.sub(r"\n\[Peer\]\nPublicKey = $TEST_PUB\nAllowedIPs = 10\.99\.0\.250/32\n", "\n", conf)
open("/etc/wireguard/wg0.conf","w").write(conf)
PYEOF
wg show wg0 peers | grep -qF "$TEST_PUB" && echo "A5 cleanup: FAILED" || echo "A5 cleanup: OK"
grep -qF "$TEST_PUB" /etc/wireguard/wg0.conf && echo "A6 conf cleanup: FAILED" || echo "A6 conf cleanup: OK"
RUNNER
gcloud compute scp /tmp/pa3-run.sh "$HUB_VM:/tmp/pa3-run.sh" --zone="$HUB_ZONE" --project="$PROJECT" --quiet
gssh "$HUB_VM" "$HUB_ZONE" "sudo bash /tmp/pa3-run.sh" > /tmp/pa3-result.log 2>&1 || { cat /tmp/pa3-result.log; fail "remote run errored"; }
cat /tmp/pa3-result.log

grep -c ": OK" /tmp/pa3-result.log | xargs -I{} echo "asserts OK: {}/6"
grep "MISSING\|FAILED" /tmp/pa3-result.log && fail "assertions failed" || true
pass "PA-3 hub-agent verified — reconcile adds runtime+persisted peer"
echo "=== PA-3 verify: GREEN ==="
