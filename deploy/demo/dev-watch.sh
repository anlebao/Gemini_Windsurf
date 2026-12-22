#!/usr/bin/env bash
# dev-watch.sh — pull-based CD agent for the demo/dev host (dev-environment-plan.md §3).
#
# Runs on the host via systemd timer (deploy/demo/systemd/dev-watch.timer, every 2 min).
# For each app image it compares the remote GHCR `:dev` manifest digest against the
# locally pulled digest; on drift it pulls + recreates that service with IMAGE_TAG=dev.
#
# Idempotent, flock-protected, logs to ~/dev-deploy.log (rotated at 1MB).
# GHCR auth: `docker login ghcr.io` must be done once per host (read:packages PAT),
# stored in ~/.docker/config.json — never commit credentials.

set -uo pipefail

REPO_DIR="${REPO_DIR:-$HOME/repo}"
COMPOSE_FILE="${COMPOSE_FILE:-$REPO_DIR/deploy/demo/docker-compose.demo.yml}"
ENV_FILE="${ENV_FILE:-$REPO_DIR/deploy/demo/.env.demo}"
IMAGE_PREFIX="${IMAGE_PREFIX:-ghcr.io/anlebao}"
WATCH_TAG="${WATCH_TAG:-dev}"
LOG_FILE="${DEV_WATCH_LOG:-$HOME/dev-deploy.log}"
LOCK_FILE="${LOCK_FILE:-/tmp/dev-watch.lock}"
PROJECT="demo"

# image name -> compose service name (vanan-ai image serves the tenantai service)
PAIRS="vanan-gateway:gateway vanan-shoperp:shoperp vanan-khachlink:khachlink \
vanan-metering:metering vanan-directory:directory vanan-ai:tenantai \
vanan-voice:voice vanan-atrs:atrs vanan-crawler:crawler"

log() { echo "$(date -Iseconds) dev-watch $*" >> "$LOG_FILE"; }

# Rotate: keep the last ~512KB once the log exceeds 1MB.
if [ -f "$LOG_FILE" ] && [ "$(stat -c%s "$LOG_FILE" 2>/dev/null || echo 0)" -gt 1048576 ]; then
    tail -c 524288 "$LOG_FILE" > "$LOG_FILE.tmp" && mv "$LOG_FILE.tmp" "$LOG_FILE"
    log "log rotated"
fi

exec 9>"$LOCK_FILE"
if ! flock -n 9; then
    log "SKIP — another dev-watch run in progress"
    exit 0
fi

remote_digest() {
    # Top-level manifest (list) digest of the remote tag; empty on failure.
    docker buildx imagetools inspect "$IMAGE_PREFIX/$1:$WATCH_TAG" 2>/dev/null \
        | awk '/^Digest:/{print $2; exit}'
}

local_digest() {
    docker image inspect --format '{{range .RepoDigests}}{{println .}}{{end}}' \
        "$IMAGE_PREFIX/$1:$WATCH_TAG" 2>/dev/null \
        | grep -o 'sha256:[a-f0-9]\{64\}' | head -1
}

wait_healthy() {
    # Wait up to ~60s for `demo-<svc>-1` to be running and, if a healthcheck is
    # defined, healthy. Returns non-zero on timeout (caller logs WARN, no abort).
    local svc="$1" tries=30 status health
    local cname="${PROJECT}-${svc}-1"
    while [ "$tries" -gt 0 ]; do
        status=$(docker inspect -f '{{.State.Status}}' "$cname" 2>/dev/null || echo missing)
        health=$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$cname" 2>/dev/null || echo none)
        if [ "$status" = "running" ] && { [ "$health" = "healthy" ] || [ "$health" = "none" ]; }; then
            return 0
        fi
        sleep 2
        tries=$((tries - 1))
    done
    return 1
}

if [ ! -f "$COMPOSE_FILE" ] || [ ! -f "$ENV_FILE" ]; then
    log "FAIL — compose ($COMPOSE_FILE) or env ($ENV_FILE) missing"
    exit 1
fi

updated=0
for pair in $PAIRS; do
    img="${pair%%:*}"
    svc="${pair##*:}"

    rd="$(remote_digest "$img")"
    if [ -z "$rd" ]; then
        log "SKIP $svc ($img) — cannot read remote digest for :$WATCH_TAG (tag missing or auth fail)"
        continue
    fi

    ld="$(local_digest "$img")"
    if [ "$rd" = "$ld" ]; then
        continue
    fi

    log "UPDATE $svc ($img) local=${ld:-none} remote=$rd"
    if ! IMAGE_TAG="$WATCH_TAG" docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" pull "$svc" >>"$LOG_FILE" 2>&1; then
        log "FAIL pull $svc — keeping current container"
        continue
    fi
    if ! IMAGE_TAG="$WATCH_TAG" docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" up -d --no-deps "$svc" >>"$LOG_FILE" 2>&1; then
        log "FAIL up $svc — check docker compose output above"
        continue
    fi
    if wait_healthy "$svc"; then
        log "OK $svc -> $rd"
        updated=$((updated + 1))
    else
        log "WARN $svc updated to $rd but not healthy within 60s — investigate manually"
        updated=$((updated + 1))
    fi
done

if [ "$updated" -gt 0 ]; then
    # Demo nginx resolves proxy_pass hostnames once at start (O27) — recreated
    # containers get new IPs → 502 until reload. One reload covers all updates.
    if docker exec demo-nginx-1 nginx -s reload >> "$LOG_FILE" 2>&1; then
        log "nginx reloaded after $updated update(s)"
    else
        log "WARN nginx reload failed"
    fi
fi

log "done (updated=$updated)"
exit 0
