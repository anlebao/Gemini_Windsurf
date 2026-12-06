#!/usr/bin/env bash
# pa-1-cell-agent.sh — PA-1 verify: cell-agent first-boot → announce → approve → claim
# → bundle applied, WITHOUT touching real WG/compose (SKIP_NET_APPLY=1).
# Runs on the lab cell VM against a local provision-stub (no prod API needed yet —
# gateway endpoints deploy separately).
#
# Usage: bash scripts/edge-lab/verify/pa-1-cell-agent.sh
# Exit 0 = all assertions pass.
set -euo pipefail
cd "$(dirname "$0")/../../.."
REPO_ROOT="$(pwd)"

CELL_VM="${CELL_VM:-vanan-cell-lab}"
CELL_ZONE="${CELL_ZONE:-asia-southeast2-a}"
PROJECT="${PROJECT:-vanan-prod}"
STUB_PORT=18777
T=/tmp/cell-agent-test

gssh() { gcloud compute ssh "$1" --zone="$2" --project="$PROJECT" --command="$3" --quiet; }
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; exit 1; }

echo "=== PA-1 verify: cell-agent on $CELL_VM (stub-driven) ==="

# 1. Stage agent + stub + env template + compose on the VM (single scp)
gcloud compute scp "$REPO_ROOT/deploy/cell/cell-agent.sh" \
    "$REPO_ROOT/scripts/edge-lab/test/provision-stub.py" \
    "$REPO_ROOT/deploy/cell/.env.cell.example" \
    "$REPO_ROOT/docker-compose.cell.yml" \
    "$CELL_VM:/tmp/" --zone="$CELL_ZONE" --project="$PROJECT" --quiet
gssh "$CELL_VM" "$CELL_ZONE" "sudo rm -rf $T && mkdir -p $T && mv /tmp/cell-agent.sh /tmp/provision-stub.py /tmp/.env.cell.example /tmp/docker-compose.cell.yml $T/ && chmod +x $T/cell-agent.sh"
pass "staged agent + stub + template + compose on $CELL_VM"

# 3. Render remote runner locally → scp → execute (S2 lesson: no heredoc through gssh)
cat > /tmp/pa1-run.sh <<'RUNNER'
set -euo pipefail
T=/tmp/cell-agent-test
cd $T

python3 provision-stub.py --port 18777 --pending-polls 1 &
STUB=$!
sleep 1

CELL_DIR=$T WG_DIR=$T/wg \
  CELL_PROVISION_URL="http://127.0.0.1:18777/api/v1/cells" \
  CELL_AGENT_SKIP_NET_APPLY=1 POLL_INTERVAL=1 HEARTBEAT_INTERVAL=60 \
  timeout 60 bash $T/cell-agent.sh > $T/agent.log 2>&1 &
AGENT=$!

# wait for enrolled marker (max 45s)
for i in $(seq 1 45); do [ -f $T/.enrolled ] && break; sleep 1; done
kill $AGENT $STUB 2>/dev/null || true

echo "--- agent log ---"; cat $T/agent.log
echo "--- asserts ---"
[ -f $T/.enrolled ]                      && echo "A1 enrolled-marker: OK" || echo "A1 enrolled-marker: MISSING"
[ -f $T/wg/wg0.conf ]                    && echo "A2 wg0.conf: OK" || echo "A2 wg0.conf: MISSING"
grep -q "Address = 10.99.0.11/24" $T/wg/wg0.conf 2>/dev/null && echo "A3 wg address: OK" || echo "A3 wg address: BAD"
grep -q "PrivateKey" $T/wg/wg0.conf      && echo "A4 box privkey in wg0.conf: OK" || echo "A4: BAD"
grep -q "STUBHUBPUBLICKEY" $T/wg/wg0.conf && echo "A5 hub pubkey from bundle: OK" || echo "A5: BAD"
grep -q "^SHOP_INSTANCE_ID=22222222" $T/.env.cell && echo "A6 env SHOP_INSTANCE_ID: OK" || echo "A6: BAD"
grep -q "^RESTIC_PASSWORD=stub-restic-pw" $T/.env.cell && echo "A7 restic pw: OK" || echo "A7: BAD"
grep -q "^RESTIC_REPOSITORY=gs:vanan-edge-lab-backup:/restic/cell-stub-01" $T/.env.cell && echo "A8 restic repo: OK" || echo "A8: BAD"
grep -q "stub" $T/secrets/sa.json 2>/dev/null && echo "A9 sa.json: OK" || echo "A9 sa.json: MISSING"
RUNNER
gcloud compute scp /tmp/pa1-run.sh "$CELL_VM:/tmp/pa1-run.sh" --zone="$CELL_ZONE" --project="$PROJECT" --quiet
gssh "$CELL_VM" "$CELL_ZONE" "sudo bash /tmp/pa1-run.sh" > /tmp/pa1-result.log 2>&1 || { cat /tmp/pa1-result.log; fail "remote run errored"; }

grep -c "^A[0-9].*: OK" /tmp/pa1-result.log | xargs -I{} echo "asserts OK: {}/9"
grep "^A[0-9].*MISSING\|^A[0-9].*BAD" /tmp/pa1-result.log && fail "assertions failed" || true
pass "PA-1 cell-agent verified — announce→poll→claim→apply all stages OK"
echo "=== PA-1 verify: GREEN ==="
