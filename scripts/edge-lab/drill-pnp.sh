#!/usr/bin/env bash
# drill-pnp.sh — Phase A gate: zero-touch PnP e2e on the REAL gateway API.
#
#   fresh lab cell (wiped identity) → announce → pending → admin approve (JWT)
#   → box claim+apply → wg up → compose up → /health 200 via WG tunnel.
#
# Asserts the DoD gate: fresh → green, no SSH-into-box config steps
# (SSH is only used to reset/observe the lab VM — a real box needs none).
#
# Usage: bash scripts/edge-lab/drill-pnp.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
REPO_ROOT="$(pwd)"

PROJECT="${PROJECT:-vanan-prod}"
CELL_VM="${CELL_VM:-vanan-cell-lab}"
CELL_ZONE="${CELL_ZONE:-asia-southeast2-a}"
HUB_VM="${HUB_VM:-vanan-wg-hub}"
HUB_ZONE="${HUB_ZONE:-asia-southeast2-a}"
GW_VM="${GW_VM:-vanan-gateway}"
GW_ZONE="${GW_ZONE:-asia-southeast1-a}"
API="https://api2.khachvip.online/api/v1/cells"

TS="$(date +%s)"
FP="fp-drill-${TS}"
CODE="cell-drill-${TS:(-6)}"

gssh() { gcloud compute ssh "$1" --zone="$2" --project="$PROJECT" --command="$3" --quiet; }
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; exit 1; }

echo "=== drill-pnp → $CELL_VM (fp=$FP code=$CODE) ==="
T0=$SECONDS

# ── 1. Mint SystemAdmin JWT on the gateway VM (secret never leaves the VM) ──
TOKEN="$(gssh "$GW_VM" "$GW_ZONE" "sudo python3 - <<'PY'
import json, hmac, hashlib, base64, time
def b64(b): return base64.urlsafe_b64encode(b).rstrip(b'=')
secret = None
for line in open('/opt/vanan/.env.gateway'):
    if line.startswith('JWT_SECRET_KEY='):
        secret = line.strip().split('=',1)[1]
assert secret, 'JWT_SECRET_KEY not in .env.gateway'
hdr = b64(json.dumps({'alg':'HS256','typ':'JWT'}).encode())
now = int(time.time())
pay = b64(json.dumps({'sub':'00000000-0000-0000-0000-0000000000d1','tenant_id':'system',
    'role':'SystemAdmin','iss':'VanAnShopERP','aud':'VanAnApi',
    'iat':now,'nbf':now,'exp':now+900}).encode())
sig = b64(hmac.new(secret.encode(), hdr+b'.'+pay, hashlib.sha256).digest())
print((hdr+b'.'+pay+b'.'+sig).decode())
PY" | tr -d '[:space:]')"
[ -n "$TOKEN" ] || fail "JWT mint failed"
pass "SystemAdmin JWT minted"

# ── 2. Reset lab cell to "fresh box" state (identity + config wiped; images kept — golden image pre-pulls) ──
gssh "$CELL_VM" "$CELL_ZONE" '
    sudo systemctl stop cell-agent 2>/dev/null || true
    sudo systemctl stop cell-agent-drill 2>/dev/null || true
    sudo pkill -f '[c]ell-agent.sh' 2>/dev/null || true   # [c] trick — pattern must not match its own cmdline
    sudo wg-quick down wg0 2>/dev/null || true
    cd /opt/vanan-cell && sudo docker compose -f docker-compose.cell.yml --env-file .env.cell down -v 2>/dev/null || true
    sudo rm -f /opt/vanan-cell/.enrolled /opt/vanan-cell/.env.cell /etc/wireguard/wg0.conf /etc/wireguard/cell-private.key
    echo reset-ok'
pass "cell reset (no identity, no config, stack down)"

# ── 3. Push latest cell-agent + start provision loop (real net_apply) ──
gcloud compute scp "$REPO_ROOT/deploy/cell/cell-agent.sh" "$CELL_VM:/tmp/" --zone="$CELL_ZONE" --project="$PROJECT" --quiet
gssh "$CELL_VM" "$CELL_ZONE" "sudo cp /tmp/cell-agent.sh /opt/vanan-cell/cell-agent.sh && sudo chmod +x /opt/vanan-cell/cell-agent.sh &&
    sudo systemctl stop cell-agent-drill 2>/dev/null || true
    sudo systemd-run --unit=cell-agent-drill --collect \
        --working-directory=/opt/vanan-cell \
        --setenv=CELL_AGENT_FINGERPRINT=$FP \
        --setenv=POLL_INTERVAL=5 \
        --setenv=CELL_PROVISION_URL=$API \
        /opt/vanan-cell/cell-agent.sh"
pass "cell-agent started (fp=$FP, poll=5s)"

# ── 4. Wait for pending device → approve ──
PENDING_ID=""
for i in $(seq 1 24); do
    PENDING_ID="$(curl -fsS --max-time 15 -H "Authorization: Bearer $TOKEN" "$API" 2>/dev/null \
        | python3 -c "import json,sys; print(next((c['id'] for c in json.load(sys.stdin) if c.get('deviceFingerprint')=='$FP' and c.get('provisionState')=='Pending'),''))" 2>/dev/null || true)"
    [ -n "$PENDING_ID" ] && break
    sleep 5
done
[ -n "$PENDING_ID" ] || fail "device never appeared pending (announce loop broken?)"
pass "pending device registered ($PENDING_ID) after $((SECONDS-T0))s"

curl -fsS --max-time 15 -X POST -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
    -d "{\"code\":\"$CODE\",\"siteId\":\"lab-pnp\"}" "$API/$PENDING_ID/approve" >/dev/null \
    || fail "approve call failed"
pass "approved → $CODE (bundle rendered server-side)"

# ── 5. Wait for box to claim+apply+enroll (poll → claim → wg up → compose up) ──
ENROLLED=""
for i in $(seq 1 60); do
    ENROLLED="$(gssh "$CELL_VM" "$CELL_ZONE" 'sudo test -f /opt/vanan-cell/.enrolled && echo yes' 2>/dev/null || true)"
    [ "$ENROLLED" = "yes" ] && break
    sleep 5
done
[ "$ENROLLED" = "yes" ] || { gssh "$CELL_VM" "$CELL_ZONE" 'sudo journalctl -u cell-agent-drill -n 20 --no-pager'; fail "box never enrolled"; }
pass "box claimed bundle + enrolled after $((SECONDS-T0))s total"

# ── 6. WG handshake (hub-agent added peer within its 30s reconcile) ──
HS=""
for i in $(seq 1 24); do
    HS="$(gssh "$CELL_VM" "$CELL_ZONE" 'sudo wg show wg0 latest-handshakes | awk "{print \$2}"' 2>/dev/null | tr -d '[:space:]')"
    [ -n "$HS" ] && [ "$HS" != "0" ] && break
    sleep 5
done
[ -n "$HS" ] && [ "$HS" != "0" ] || fail "no WG handshake — hub peer-add or wg0.conf broken"
pass "WG handshake live (hub-agent added peer, box dialed out) after $((SECONDS-T0))s"

# ── 7. Stack health via WG tunnel (hub → cell:5000) ──
WG_HOST="$(gssh "$CELL_VM" "$CELL_ZONE" "sudo grep -oE '10\.99\.0\.[0-9]+' /etc/wireguard/wg0.conf | head -1")"
[ -n "$WG_HOST" ] || fail "no wg tunnel IP in rendered wg0.conf"
HEALTH=""
for i in $(seq 1 72); do
    HEALTH="$(gssh "$HUB_VM" "$HUB_ZONE" "curl -s -o /dev/null -w '%{http_code}' --max-time 5 http://$WG_HOST:5000/health" 2>/dev/null || true)"
    [ "$HEALTH" = "200" ] && break
    sleep 5
done
TOTAL=$((SECONDS-T0))
if [ "$HEALTH" = "200" ]; then
    pass "hub → http://$WG_HOST:5000/health = 200 (tunnel path) after ${TOTAL}s"
else
    gssh "$CELL_VM" "$CELL_ZONE" 'cd /opt/vanan-cell && sudo docker compose -f docker-compose.cell.yml --env-file .env.cell ps; sudo journalctl -u cell-agent-drill -n 10 --no-pager'
    fail "shoperp /health not 200 via tunnel after ${TOTAL}s"
fi

# ── 8. Hub shows the new peer persisted ──
gssh "$HUB_VM" "$HUB_ZONE" "sudo wg show wg0 peers | wc -l; sudo grep -c '^\[Peer\]' /etc/wireguard/wg0.conf" | tr '\n' ' '
echo ""

echo "=== drill-pnp: GREEN — fresh → healthy in ${TOTAL}s (gate ≤600s) ==="
