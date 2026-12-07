#!/usr/bin/env bash
# pa-6-mdns.sh — PA-6: after enroll, cell-agent sets hostname = cell code →
# avahi publishes `cell-<code>.local` on the LAN; staff reach :5000 by name.
#
# Lab caveat (documented): GCE VPC does NOT forward multicast, so true mDNS
# wire-resolution between VMs cannot be exercised here. This verify asserts
# every link that IS testable on the lab:
#   1. hostname == CELL_CODE after agent runs          (mechanism)
#   2. avahi-daemon active + name self-resolves .local  (publishing works)
#   3. peer VM reaches http://<lan-ip>:5000/health      (LAN HTTP path)
# Cross-VM multicast resolution = Phase C hardware checklist item.
set -euo pipefail
cd "$(dirname "$0")/../../.."
REPO_ROOT="$(pwd)"

PROJECT="${PROJECT:-vanan-prod}"
CELL_VM="${CELL_VM:-vanan-cell-lab}"
CELL_ZONE="${CELL_ZONE:-asia-southeast2-a}"
HUB_VM="${HUB_VM:-vanan-wg-hub}"

gssh() { gcloud compute ssh "$1" --zone="$2" --project="$PROJECT" --command="$3" --quiet; }
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; exit 1; }

echo "=== pa-6-mdns → $CELL_VM ==="

# ── 0. Cell must be enrolled (drill-pnp leaves it so) ────────────────────────
CODE="$(gssh "$CELL_VM" "$CELL_ZONE" "sudo grep -E '^CELL_CODE=' /opt/vanan-cell/.env.cell | cut -d= -f2" | tr -d '[:space:]')"
[ -n "$CODE" ] || fail "cell not enrolled (no CELL_CODE) — run drill-pnp.sh first"
pass "enrolled cell code: $CODE"

# ── 1. Parity: avahi + nss-mdns (baked into golden image; lab box predates it) ─
gssh "$CELL_VM" "$CELL_ZONE" '
    dpkg -l avahi-daemon >/dev/null 2>&1 || {
        sudo apt-get update -qq && sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq avahi-daemon avahi-utils libnss-mdns >/dev/null 2>&1; }
    sudo systemctl enable --now avahi-daemon
    systemctl is-active avahi-daemon'
pass "avahi-daemon installed + enabled (image parity)"

# ── 2. Deploy agent + trigger the enrolled-path hostname set ─────────────────
gcloud compute scp "$REPO_ROOT/deploy/cell/cell-agent.sh" "$CELL_VM:/tmp/" --zone="$CELL_ZONE" --project="$PROJECT" --quiet
gssh "$CELL_VM" "$CELL_ZONE" "sudo cp /tmp/cell-agent.sh /opt/vanan-cell/cell-agent.sh && sudo chmod +x /opt/vanan-cell/cell-agent.sh &&
    sudo systemctl stop cell-agent-mdns-once 2>/dev/null || true
    sudo systemd-run --unit=cell-agent-mdns-once --collect \
        --setenv=CELL_AGENT_FINGERPRINT=mdns-verify-noop \
        --setenv=POLL_INTERVAL=3600 \
        /opt/vanan-cell/cell-agent.sh
    sleep 4"
HN="$(gssh "$CELL_VM" "$CELL_ZONE" 'hostname' | tr -d '[:space:]')"
[ "$HN" = "$CODE" ] || { gssh "$CELL_VM" "$CELL_ZONE" 'sudo journalctl -u cell-agent-mdns-once -n 15 --no-pager'; fail "hostname=$HN (expected $CODE)"; }
pass "hostname → $CODE (agent enrolled-path set)"

# ── 3. avahi publishes <code>.local — self-resolution via nss-mdns ───────────
RESOLVED="$(gssh "$CELL_VM" "$CELL_ZONE" "getent hosts $CODE.local 2>/dev/null | awk '{print \$1}' | head -1" | tr -d '[:space:]')"
[ -n "$RESOLVED" ] || fail "$CODE.local does not resolve on the box (nss-mdns/avahi broken)"
pass "$CODE.local resolves → $RESOLVED"

# ── 4. LAN HTTP path: peer VM → http://<cell-lan-ip>:5000/health ─────────────
LAN_IP="$(gssh "$CELL_VM" "$CELL_ZONE" "ip -4 -o addr show scope global | awk '{split(\$4,a,\"/\"); print a[1]; exit}'" | tr -d '[:space:]')"
[ -n "$LAN_IP" ] || fail "no LAN IP on cell"
HEALTH="$(gssh "$HUB_VM" "$CELL_ZONE" "curl -s -o /dev/null -w '%{http_code}' --max-time 5 http://$LAN_IP:5000/health" 2>/dev/null || true)"
[ "$HEALTH" = "200" ] || fail "hub → http://$LAN_IP:5000/health = $HEALTH (shoperp not LAN-reachable?)"
pass "LAN HTTP path live: hub → http://$LAN_IP:5000/health = 200"

# ── 5. cleanup the one-shot agent (leave box as found) ───────────────────────
gssh "$CELL_VM" "$CELL_ZONE" 'sudo systemctl stop cell-agent-mdns-once 2>/dev/null || true'

echo ""
echo "=== pa-6-mdns: GREEN — ${CODE}.local publishes + LAN HTTP reachable ==="
echo "    (cross-VM multicast resolution: Phase C hardware — GCE VPC blocks multicast)"
