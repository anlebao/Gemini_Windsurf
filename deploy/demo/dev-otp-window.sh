#!/usr/bin/env bash
# dev-otp-window.sh <minutes> — temporary DevToken RV window on the demo host
# (dev-environment-plan.md §8; governance .devin/rules/dev-token-secret.md).
#
# Discipline (HARD STOP):
#   - Secret ONLY as inline env on `docker compose up` — NEVER written to .env.demo.
#   - Window auto-closes after <minutes> by recreating shoperp without the var.
#   - Verifies open (expect 401 on POST without X-Dev-Secret) and closed (expect 404).
#   - Appends a dated line to the RV gate log (task_card_04_dev_otp_gate.md pattern).
#
# Usage (on host):  ./dev-otp-window.sh 15

set -uo pipefail

MIN="${1:-10}"
REPO_DIR="${REPO_DIR:-$HOME/repo}"
COMPOSE_DIR="$REPO_DIR/deploy/demo"
COMPOSE_FILE="$COMPOSE_DIR/docker-compose.demo.yml"
ENV_FILE="$COMPOSE_DIR/.env.demo"
GATE_LOG="${GATE_LOG:-$HOME/dev-otp-window.log}"
# Probe via local nginx with Host header — works without internet (LAN-safe).
# ShopERP demo host = app2-demo.timlathay.com; override with VERIFY_URL for public probe.
VERIFY_URL="${VERIFY_URL:-http://127.0.0.1/api/customer-identity/dev-token}"
VERIFY_HOST="${VERIFY_HOST:-app2-demo.timlathay.com}"

if ! [[ "$MIN" =~ ^[0-9]+$ ]] || [ "$MIN" -lt 1 ] || [ "$MIN" -gt 120 ]; then
    echo "usage: $0 <minutes 1-120>" >&2
    exit 2
fi

probe() { # POST without secret -> 404 closed / 401 open / other = unexpected
    curl -sk -o /dev/null -w '%{http_code}' -X POST "$VERIFY_URL" \
        -H "Host: $VERIFY_HOST" -H 'Content-Type: application/json' -d '{}' || echo 000
}

probe_ready() { # retry while app is still booting (000/502/503); prints final code, up to ~150s
    local tries=30 code=000
    while [ "$tries" -gt 0 ]; do
        code="$(probe)"
        case "$code" in 000|502|503) ;; *) echo "$code"; return 0;; esac
        sleep 5; tries=$((tries - 1))
    done
    echo "$code"; return 1
}

stamp() { echo "$(date -Iseconds) $*" | tee -a "$GATE_LOG"; }

nginx_reload() { # demo nginx resolves proxy_pass hostnames once at start (O27) —
    # recreated container = new IP = 502 until reload.
    docker exec demo-nginx-1 nginx -s reload >> "$GATE_LOG" 2>&1 || \
        stamp "WARN nginx reload failed — public probe may 502"
}

wait_up() { # wait demo-shoperp-1 running+healthy (or no-healthcheck running) up to 120s
    local tries=60 status health
    while [ "$tries" -gt 0 ]; do
        status=$(docker inspect -f '{{.State.Status}}' demo-shoperp-1 2>/dev/null || echo missing)
        health=$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' demo-shoperp-1 2>/dev/null || echo none)
        [ "$status" = "running" ] && { [ "$health" = "healthy" ] || [ "$health" = "none" ]; } && return 0
        sleep 2; tries=$((tries - 1))
    done
    return 1
}

SECRET="$(openssl rand -hex 24)"

stamp "OPEN dev-token window ${MIN}m (secret: <redacted>)"
IMAGE_TAG="${IMAGE_TAG:-dev}" DEV_TOKEN_SECRET="$SECRET" docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" \
    up -d --no-deps shoperp >> "$GATE_LOG" 2>&1

nginx_reload
wait_up || { stamp "WARN shoperp not healthy after 120s — probing anyway"; }
code="$(probe_ready)"
if [ "$code" != "401" ]; then
    stamp "OPEN VERIFY unexpected HTTP $code (expected 401) — aborting window early"
    IMAGE_TAG="${IMAGE_TAG:-dev}" docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" up -d --no-deps shoperp >> "$GATE_LOG" 2>&1
    exit 1
fi
stamp "OPEN verified (POST dev-token -> 401 without X-Dev-Secret = endpoint live, gated)"

stamp "window active — sleeping ${MIN}m"
sleep "$((MIN * 60))"

IMAGE_TAG="${IMAGE_TAG:-dev}" docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" up -d --no-deps shoperp >> "$GATE_LOG" 2>&1
nginx_reload
wait_up || { stamp "WARN shoperp not healthy after 120s on close — probing anyway"; }
code="$(probe_ready)"
if [ "$code" = "404" ]; then
    stamp "CLOSED verified (POST dev-token -> 404) — governance OK"
    exit 0
fi
stamp "CLOSE VERIFY FAILED — HTTP $code (expected 404). MANUAL CHECK REQUIRED: docker exec demo-shoperp-1 printenv DevToken__Secret"
exit 1
