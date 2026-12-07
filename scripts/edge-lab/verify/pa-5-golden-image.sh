#!/usr/bin/env bash
# pa-5-golden-image.sh — PA-5 gate: boot a FRESH VM from the golden image and
# assert the whole PnP chain fires with ZERO SSH-into-box.
#
#   image-family vanan-cell → new VM → self-announce → pending → approve (API)
#   → claim+enroll (observed via API) → wg-peers diff → tunnel IP →
#   hub → http://<wgIp>:5000/health = 200.
#
# SSH is used ONLY on hub/gateway (our infra) — never on the box. That is the
# DoD claim being proven: a shipped box needs no console at the shop.
#
# Usage: bash scripts/edge-lab/verify/pa-5-golden-image.sh [--keep] [--version vX]
set -euo pipefail
cd "$(dirname "$0")/../../.."

PROJECT="${PROJECT:-vanan-prod}"
ZONE="${CELL_ZONE:-asia-southeast2-a}"
TEST_VM="${TEST_VM:-vanan-cell-pa5}"
HUB_VM="${HUB_VM:-vanan-wg-hub}"
HUB_ZONE="${HUB_ZONE:-asia-southeast2-a}"
GW_VM="${GW_VM:-vanan-gateway}"
GW_ZONE="${GW_ZONE:-asia-southeast1-a}"
API="https://api2.khachvip.online/api/v1/cells"
VERSION="pa5-golden-v1"
KEEP=0
while [ $# -gt 0 ]; do
    case "$1" in
        --keep) KEEP=1; shift;;
        --version) VERSION="$2"; shift 2;;
        *) echo "unknown arg: $1" >&2; exit 2;;
    esac
done

gssh() { gcloud compute ssh "$1" --zone="$2" --project="$PROJECT" --command="$3" --quiet; }
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; exit 1; }
cleanup() { [ "$KEEP" = "0" ] && gcloud compute instances delete "$TEST_VM" --zone="$ZONE" --project="$PROJECT" --quiet 2>/dev/null || true; }
trap cleanup EXIT

TS="$(date +%s)"
CODE="cell-pa5-${TS:(-6)}"
echo "=== pa-5-golden-image → $TEST_VM (image-family vanan-cell, version=$VERSION) ==="
T0=$SECONDS

# ── 1. Golden image must exist ───────────────────────────────────────────────
IMAGE="$(gcloud compute images describe-from-family vanan-cell --project="$PROJECT" --format='value(name)' 2>/dev/null || true)"
[ -n "$IMAGE" ] || fail "no image in family vanan-cell — run golden-image/build-gce-image.sh first"
pass "golden image resolved: $IMAGE"

# ── 2. Boot a fresh box from the image (this is the ONLY touch it ever gets) ─
gcloud compute instances delete "$TEST_VM" --zone="$ZONE" --project="$PROJECT" --quiet 2>/dev/null || true
gcloud compute instances create "$TEST_VM" --zone="$ZONE" --project="$PROJECT" \
    --machine-type=e2-small --image-family=vanan-cell --image-project="$PROJECT" \
    --tags=vanan-cell --quiet
pass "fresh VM created from golden image — self-booting (no provisioning SSH)"

# ── 3. Mint SystemAdmin JWT (gateway VM, secret never leaves it) ────────────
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
    'iat':now,'nbf':now,'exp':now+1800}).encode())
sig = b64(hmac.new(secret.encode(), hdr+b'.'+pay, hashlib.sha256).digest())
print((hdr+b'.'+pay+b'.'+sig).decode())
PY" | tr -d '[:space:]')"
[ -n "$TOKEN" ] || fail "JWT mint failed"
pass "SystemAdmin JWT minted"

# ── 4. Wait for the box to announce itself (fingerprint unknown — imageVersion
#       is the marker the agent baked into /etc/vanan-cell-image) ─────────────
PENDING_ID=""
for i in $(seq 1 96); do
    PENDING_ID="$(curl -fsS --max-time 15 -H "Authorization: Bearer $TOKEN" "$API" 2>/dev/null \
        | python3 -c "import json,sys; cs=[c for c in json.load(sys.stdin) if c.get('imageVersion')=='$VERSION' and c.get('provisionState')=='Pending']; print(sorted(cs,key=lambda c:c.get('announcedAt') or '',reverse=True)[0]['id'] if cs else '')" 2>/dev/null || true)"
    [ -n "$PENDING_ID" ] && break
    sleep 5
done
[ -n "$PENDING_ID" ] || fail "box never announced (cell-agent not enabled in image? check /etc/systemd/system/cell-agent.service)"
pass "box self-announced → pending ($PENDING_ID) after $((SECONDS-T0))s — zero SSH used"

# ── 5. Snapshot desired peers, approve, wait for server-side Enrolled ────────
IKEY="$(gssh "$GW_VM" "$GW_ZONE" "grep -E '^INTERNAL_LOYALTY_API_KEY=' /opt/vanan/.env.gateway | cut -d= -f2" | tr -d '[:space:]')"
[ -n "$IKEY" ] || fail "INTERNAL_LOYALTY_API_KEY unreadable"
KNOWN_IPS="$(curl -fsS --max-time 15 -H "X-Internal-Api-Key: $IKEY" "$API/wg-peers" \
    | python3 -c 'import json,sys; print(" ".join(p["wgIp"] for p in json.load(sys.stdin)))')"

curl -fsS --max-time 15 -X POST -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
    -d "{\"code\":\"$CODE\",\"siteId\":\"lab-pnp\"}" "$API/$PENDING_ID/approve" >/dev/null \
    || fail "approve call failed"
pass "approved → $CODE after $((SECONDS-T0))s"

STATE=""
for i in $(seq 1 72); do
    STATE="$(curl -fsS --max-time 15 -H "Authorization: Bearer $TOKEN" "$API" 2>/dev/null \
        | python3 -c "import json,sys; c=next((c for c in json.load(sys.stdin) if c['id']=='$PENDING_ID'),{}); print(c.get('provisionState',''))" 2>/dev/null || true)"
    [ "$STATE" = "Enrolled" ] && break
    sleep 5
done
[ "$STATE" = "Enrolled" ] || fail "box never claimed/enrolled (state=$STATE)"
pass "box claimed bundle + enrolled after $((SECONDS-T0))s — API-observed only"

# ── 6. New peer's tunnel IP = diff of wg-peers before/after ─────────────────
WG_IP=""
for i in $(seq 1 24); do
    WG_IP="$(curl -fsS --max-time 15 -H "X-Internal-Api-Key: $IKEY" "$API/wg-peers" \
        | python3 -c "import json,sys; print(next((p['wgIp'] for p in json.load(sys.stdin) if p['wgIp'] not in '''$KNOWN_IPS'''.split()),''))" 2>/dev/null || true)"
    [ -n "$WG_IP" ] && break
    sleep 5
done
[ -n "$WG_IP" ] || fail "no new peer in wg-peers — box claimed but WG IP never registered"
pass "hub-agent reconciled new peer → tunnel IP $WG_IP after $((SECONDS-T0))s"

# ── 7. Health through the WG tunnel (hub side only) ─────────────────────────
HEALTH=""
for i in $(seq 1 72); do
    HEALTH="$(gssh "$HUB_VM" "$HUB_ZONE" "curl -s -o /dev/null -w '%{http_code}' --max-time 5 http://$WG_IP:5000/health" 2>/dev/null || true)"
    [ "$HEALTH" = "200" ] && break
    sleep 5
done
TOTAL=$((SECONDS-T0))
[ "$HEALTH" = "200" ] || fail "shoperp /health not 200 via tunnel after ${TOTAL}s"
pass "hub → http://$WG_IP:5000/health = 200 after ${TOTAL}s"

echo ""
echo "=== pa-5-golden-image: GREEN — image boot → healthy in ${TOTAL}s, ZERO SSH on box ==="
[ "$KEEP" = "1" ] && echo "(--keep: $TEST_VM left running)" || true
