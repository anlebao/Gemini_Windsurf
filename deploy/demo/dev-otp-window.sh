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
VERIFY_URL="${VERIFY_URL:-https://shoperp-demo.timlathay.com/api/customer-identity/dev-token}"

if ! [[ "$MIN" =~ ^[0-9]+$ ]] || [ "$MIN" -lt 1 ] || [ "$MIN" -gt 120 ]; then
    echo "usage: $0 <minutes 1-120>" >&2
    exit 2
fi

probe() { # POST without secret -> 404 closed / 401 open / other = unexpected
    curl -sk -o /dev/null -w '%{http_code}' -X POST "$VERIFY_URL" \
        -H 'Content-Type: application/json' -d '{}' || echo 000
}

stamp() { echo "$(date -Iseconds) $*" | tee -a "$GATE_LOG"; }

SECRET="$(openssl rand -hex 24)"

stamp "OPEN dev-token window ${MIN}m (secret: <redacted>)"
DEV_TOKEN_SECRET="$SECRET" docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" \
    up -d --no-deps shoperp >> "$GATE_LOG" 2>&1

sleep 8
code="$(probe)"
if [ "$code" != "401" ]; then
    stamp "OPEN VERIFY unexpected HTTP $code (expected 401) — aborting window early"
    docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" up -d --no-deps shoperp >> "$GATE_LOG" 2>&1
    exit 1
fi
stamp "OPEN verified (POST dev-token -> 401 without X-Dev-Secret = endpoint live, gated)"

stamp "window active — sleeping ${MIN}m"
sleep "$((MIN * 60))"

docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" up -d --no-deps shoperp >> "$GATE_LOG" 2>&1
sleep 8
code="$(probe)"
if [ "$code" = "404" ]; then
    stamp "CLOSED verified (POST dev-token -> 404) — governance OK"
    exit 0
fi
stamp "CLOSE VERIFY FAILED — HTTP $code (expected 404). MANUAL CHECK REQUIRED: docker exec demo-shoperp-1 printenv DevToken__Secret"
exit 1
