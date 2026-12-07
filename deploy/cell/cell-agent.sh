#!/usr/bin/env bash
# cell-agent.sh — VanAn Micro Edge Cell first-boot provisioning + heartbeat agent (PA-1).
#
# Consumes the PA-2 API contract (Gateway CellsController):
#   POST   /api/v1/cells/announce                     → pending (idempotent)
#   GET    /api/v1/cells/announce/{fp}/status         → provisionState
#   POST   /api/v1/cells/announce/{fp}/claim          → bundle JSON (once)
#
# Flow: no-identity → gen WG keypair + fingerprint → announce → poll (30s)
#       → approved → claim bundle → render wg0.conf/.env.cell/secrets
#       → wg-quick up → compose up → enrolled → heartbeat re-announce (5m).
#
# Idempotent: enrolled marker present → straight to heartbeat.
# Test hooks: CELL_AGENT_SKIP_NET_APPLY=1 (render files only),
#             CELL_AGENT_RUN_ONCE=1 (single provision pass, then exit).
set -euo pipefail

CELL_DIR="${CELL_DIR:-/opt/vanan-cell}"
SECRETS_DIR="$CELL_DIR/secrets"
ENROLLED_MARKER="$CELL_DIR/.enrolled"
ENV_FILE="$CELL_DIR/.env.cell"
ENV_TEMPLATE="$CELL_DIR/.env.cell.example"
COMPOSE_FILE="$CELL_DIR/docker-compose.cell.yml"
WG_DIR="${WG_DIR:-/etc/wireguard}"
WG_CONF="$WG_DIR/wg0.conf"
PROVISION_URL="${CELL_PROVISION_URL:-https://api2.khachvip.online/api/v1/cells}"
POLL_INTERVAL="${POLL_INTERVAL:-30}"
HEARTBEAT_INTERVAL="${HEARTBEAT_INTERVAL:-300}"
IMAGE_VERSION="$(cat /etc/vanan-cell-image 2>/dev/null || echo unknown)"

log() { echo "[cell-agent $(date '+%H:%M:%S')] $*" >&2; } # stderr — stdout is reserved for command-substitution returns

# Fingerprint = machine-id + primary NIC MAC — composite so a cloned golden image
# (identical /etc/machine-id) still yields unique fingerprints per box.
fingerprint() {
    # Test hook: CELL_AGENT_FINGERPRINT override (drill-pnp repeats on same box —
    # machine-id is stable so each drill run needs a fresh synthetic fingerprint).
    if [ -n "${CELL_AGENT_FINGERPRINT:-}" ]; then
        echo "$CELL_AGENT_FINGERPRINT" | tr -d '\r\n \t'
        return
    fi
    local mid mac
    mid="$(cat /etc/machine-id 2>/dev/null | tr -d '\r\n \t' || echo nomid)"
    local nic
    # Physical NIC only — virtual interfaces (docker bridge/veth/wg) have unstable
    # MACs that change across boots → fingerprint drift → box re-announces as new.
    nic="$(ls /sys/class/net 2>/dev/null \
        | grep -v -E '^(lo|br-|docker|veth|wg|tun|virbr)' | sort | head -1 || true)"
    mac="$(cat "/sys/class/net/${nic:-lo}/address" 2>/dev/null | tr -d '\r\n \t' || echo nomac)"
    echo "${mid}-${mac}"
}

ensure_keypair() {
    mkdir -p "$WG_DIR"; chmod 700 "$WG_DIR"
    if [ ! -f "$WG_DIR/cell-private.key" ]; then
        (umask 077; wg genkey > "$WG_DIR/cell-private.key")
        log "generated WG keypair ($WG_DIR/cell-private.key)"
    fi
    wg pubkey < "$WG_DIR/cell-private.key" | tr -d '\r\n'
}

api_announce() { # fp pubkey → 202
    curl -fsS --max-time 20 -X POST "$PROVISION_URL/announce" \
        -H 'Content-Type: application/json' \
        -d "{\"fingerprint\":\"$1\",\"wgPubkey\":\"$2\",\"imageVersion\":\"$IMAGE_VERSION\"}"
}

api_status() { curl -fsS --max-time 20 "$PROVISION_URL/announce/$1/status"; }
api_claim()  { curl -fsS --max-time 20 -X POST "$PROVISION_URL/announce/$1/claim"; }

# Render wg0.conf + .env.cell + secrets from the claimed bundle (python3 for JSON).
apply_bundle() {
    local bundle="$1"
    mkdir -p "$CELL_DIR" "$SECRETS_DIR" "$WG_DIR"
    chmod 700 "$SECRETS_DIR" "$WG_DIR"
    [ -f "$ENV_TEMPLATE" ] || cp /dev/null "$ENV_TEMPLATE" 2>/dev/null || true

    CELL_DIR="$CELL_DIR" SECRETS_DIR="$SECRETS_DIR" WG_DIR="$WG_DIR" BUNDLE="$bundle" python3 - <<'PY'
import json, os, secrets, sys

b = json.loads(os.environ["BUNDLE"])
cell_dir  = os.environ["CELL_DIR"]
secrets_d = os.environ["SECRETS_DIR"]
wg_dir    = os.environ["WG_DIR"]

# wg0.conf — box keeps its own private key; bundle supplies peer + address.
priv = open(os.path.join(wg_dir, "cell-private.key")).read().strip()
wg = f"""[Interface]
PrivateKey = {priv}
Address = {b["wgTunnelIp"]}

[Peer]
PublicKey = {b["hubPublicKey"]}
Endpoint = {b["hubEndpoint"]}
AllowedIPs = {b["allowedIps"]}
PersistentKeepalive = 25
"""
with open(os.path.join(wg_dir, "wg0.conf"), "w") as f:
    f.write(wg)
os.chmod(os.path.join(wg_dir, "wg0.conf"), 0o600)

# .env.cell — template fields + provisioned values (idempotent overwrite).
env_path = os.path.join(cell_dir, ".env.cell")
existing = {}
if os.path.exists(env_path):
    for line in open(env_path):
        if "=" in line and not line.startswith("#"):
            k, _, v = line.partition("=")
            existing[k.strip()] = v.strip()

s = b.get("secrets", {})
existing.update({
    "CELL_ID": b["cellId"],
    "CELL_CODE": b["cellCode"],
    "SHOP_INSTANCE_ID": b["shopInstanceId"],
    "POSTGRES_PASSWORD": existing.get("POSTGRES_PASSWORD") or secrets.token_urlsafe(24),
    "JWT_SECRET_KEY": s.get("jwtSecretKey") or existing.get("JWT_SECRET_KEY", ""),
    "RESTIC_REPOSITORY": b["resticRepository"],
    "RESTIC_PASSWORD": s["resticPassword"],
    "GATEWAY_BASE_URL": b.get("gatewayBaseUrl") or existing.get("GATEWAY_BASE_URL", ""),
})
with open(env_path, "w") as f:
    for k, v in existing.items():
        f.write(f"{k}={v}\n")
os.chmod(env_path, 0o600)

if s.get("saJson"):
    with open(os.path.join(secrets_d, "sa.json"), "w") as f:
        f.write(s["saJson"])
    os.chmod(os.path.join(secrets_d, "sa.json"), 0o600)

PY
    log "applied bundle → wg0.conf + .env.cell + secrets (cellCode rendered)"
}

# Enrolled marker written ONLY after net_apply succeeded — otherwise the box
# would look enrolled-without-tunnel forever (bundle is claim-once, unrecoverable).
mark_enrolled() {
    cat > "$ENROLLED_MARKER" <<EOF
enrolledAt=$(date -Is)
EOF
    chmod 600 "$ENROLLED_MARKER"
}

# PA-6: hostname = cell code → avahi (baked in image) auto-publishes
# `cell-<code>.local` on the LAN — staff browse http://cell-<code>.local:5000.
set_cell_hostname() {
    [ "${CELL_AGENT_SKIP_NET_APPLY:-0}" = "1" ] && return 0
    local code
    code="$(grep -E '^CELL_CODE=' "$ENV_FILE" 2>/dev/null | cut -d= -f2 | tr -d '[:space:]')"
    [ -n "$code" ] || return 0
    if [ "$(hostname)" != "$code" ]; then
        if hostnamectl set-hostname "$code" 2>/dev/null; then
            log "hostname → $code (mDNS: ${code}.local)"
            systemctl try-restart avahi-daemon >/dev/null 2>&1 || true
        else
            log "WARN: hostnamectl failed — ${code}.local will not resolve"
        fi
    fi
}

net_apply() {
    if [ "${CELL_AGENT_SKIP_NET_APPLY:-0}" = "1" ]; then
        log "SKIP_NET_APPLY=1 — files rendered, wg/compose skipped (test mode)"
        return 0
    fi
    if ! wg show wg0 >/dev/null 2>&1; then
        if wg-quick up wg0; then
            log "wg0 up"
        else
            log "ERROR: wg-quick up wg0 failed — check $WG_CONF"
            return 1
        fi
    else
        log "wg0 already up"
    fi
    (cd "$CELL_DIR" && docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" up -d) \
        && log "compose up — stack starting"
}

provision_pass() {
    local fp pub
    fp="$(fingerprint)"
    pub="$(ensure_keypair)"

    if api_announce "$fp" "$pub" >/dev/null; then
        log "announced (fp=${fp:0:12}…)"
    else
        log "announce failed — provision API unreachable, retry next poll"
        return 1
    fi

    local st state
    st="$(api_status "$fp")" || { log "status poll failed"; return 1; }
    state="$(echo "$st" | python3 -c 'import json,sys; print(json.load(sys.stdin).get("provisionState","?"))')"
    log "provisionState=$state"

    if [ "$state" = "Approved" ]; then
        local bundle
        bundle="$(api_claim "$fp")" || { log "claim failed"; return 1; }
        apply_bundle "$bundle"
        net_apply && mark_enrolled && set_cell_hostname \
            || { log "net_apply failed — retry next poll (wg0.conf/.env.cell kept)"; return 1; }
        log "ENROLLED — switching to heartbeat mode"
    elif [ "$state" = "Enrolled" ] && [ ! -f "$ENROLLED_MARKER" ]; then
        # Recovery: bundle was claimed but net_apply failed earlier — files are
        # already rendered on disk; retry the apply (bundle itself is claim-once).
        net_apply && mark_enrolled && set_cell_hostname \
            || { log "net_apply retry failed"; return 1; }
        log "ENROLLED (recovered) — switching to heartbeat mode"
    fi
}

main() {
    log "starting (provision_url=$PROVISION_URL image=$IMAGE_VERSION)"
    # One-shot on start: enrolled boxes also get mDNS hostname (covers fleet
    # enrolled before PA-6 — heartbeat mode never re-enters provision_pass).
    [ -f "$ENROLLED_MARKER" ] && set_cell_hostname || true
    while true; do
        if [ -f "$ENROLLED_MARKER" ]; then
            api_announce "$(fingerprint)" "$(wg pubkey < "$WG_DIR/cell-private.key" | tr -d '\r\n')" >/dev/null 2>&1 \
                && log "heartbeat ok" || log "heartbeat failed"
            sleep "$HEARTBEAT_INTERVAL"
        else
            provision_pass || true
            [ "${CELL_AGENT_RUN_ONCE:-0}" = "1" ] && exit 0
            sleep "$POLL_INTERVAL"
        fi
    done
}

main "$@"
