#!/usr/bin/env bash
# hub-agent.sh — runs ON vanan-wg-hub (PA-3). Reconcile loop: poll the desired
# WG peer set from Gateway internal API → add missing peers to wg0 runtime +
# persist blocks to /etc/wireguard/wg0.conf. ADD-ONLY (revoke/fencing = Phase B).
#
# Replaces manual `hub-add-peer.sh` invocation — approve action on /admin/cells
# is picked up here within POLL_INTERVAL, no SSH needed.
#
# Env:
#   PEERS_URL      — default https://api2.khachvip.online/api/v1/cells/wg-peers
#   KEY_FILE       — default /opt/vanan-hub/internal-api-key (X-Internal-Api-Key)
#   POLL_INTERVAL  — default 30s
#   RUN_ONCE       — "1" = single reconcile pass then exit (test hook)
set -euo pipefail

API_URL="${PEERS_URL:-https://api2.khachvip.online/api/v1/cells/wg-peers}"
KEY_FILE="${KEY_FILE:-/opt/vanan-hub/internal-api-key}"
WG_CONF="${WG_CONF:-/etc/wireguard/wg0.conf}"
POLL_INTERVAL="${POLL_INTERVAL:-30}"

log() { echo "[hub-agent $(date '+%H:%M:%S')] $*" >&2; }

reconcile() {
    local key peers desired current pub ip added=0
    key="$(cat "$KEY_FILE")"

    peers="$(curl -fsS --max-time 20 -H "X-Internal-Api-Key: $key" "$API_URL")" \
        || { log "peers fetch failed ($API_URL)"; return 1; }

    desired="$(echo "$peers" | python3 -c '
import json, sys
try:
    data = json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))
    for p in data:
        print(p["pubkey"], p["wgIp"])
except Exception as e:
    print(f"peers parse error: {e}", file=sys.stderr)
    sys.exit(2)
')" || { log "peers response not valid JSON (endpoint not deployed yet?)"; return 1; }

    current="$(wg show wg0 peers)"

    while read -r pub ip; do
        [ -z "${pub:-}" ] && continue
        if echo "$current" | grep -qF "$pub"; then
            continue # already a runtime peer
        fi
        wg set wg0 peer "$pub" allowed-ips "${ip}/32"
        if grep -qF "PublicKey = $pub" "$WG_CONF" 2>/dev/null; then
            :
        else
            cat <<WGC >> "$WG_CONF"

[Peer]
PublicKey = $pub
AllowedIPs = $ip/32
WGC
        fi
        added=$((added+1))
        log "added peer $ip (${pub:0:12}…)"
    done <<< "$desired"

    [ "$added" -gt 0 ] && log "reconcile: +$added peer(s)" || true
    return 0
}

main() {
    log "starting (peers_url=$API_URL poll=${POLL_INTERVAL}s add-only)"
    while true; do
        reconcile || true
        [ "${RUN_ONCE:-0}" = "1" ] && exit 0
        sleep "$POLL_INTERVAL"
    done
}

main "$@"
