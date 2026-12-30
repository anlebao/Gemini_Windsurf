#!/usr/bin/env bash
# qc-upgrade.sh — nâng cấp CÓ KIỂM SOÁT QC host lên :latest mới nhất từ main.
#
# QC KHÔNG tự update (không dev-watch). QC lead chạy script này khi quyết định
# nâng lên build mới — thường sau khi main deploy xong và smoke-pass trên prod.
#
# Chạy trên QC host từ repo copy:
#   bash deploy/qc/qc-upgrade.sh [--yes]
set -euo pipefail

QC_DIR="$(cd "$(dirname "$0")" && pwd)"
COMPOSE="docker compose -f $QC_DIR/generated/docker-compose.qc.yml --env-file $QC_DIR/.env.qc"
LOG="$HOME/qc-upgrade.log"

echo "== $(date -Iseconds) qc-upgrade start ==" | tee -a "$LOG"

# 0. pre-flight: backup trước khi nâng (an toàn rollback data)
if [ -f "$QC_DIR/../demo/dev-backup.sh" ]; then
  echo "-- backup trước upgrade..." | tee -a "$LOG"
  bash "$QC_DIR/../demo/dev-backup.sh" >>"$LOG" 2>&1 || echo "WARN backup fail — xem log" | tee -a "$LOG"
fi

# 1. pull tất cả images :latest mới
echo "-- pulling :latest..." | tee -a "$LOG"
$COMPOSE pull 2>&1 | tail -5 | tee -a "$LOG"

# 2. recreate chỉ containers có image mới
echo "-- up -d..." | tee -a "$LOG"
$COMPOSE up -d 2>&1 | tail -10 | tee -a "$LOG"

# 3. health verify — chờ tối đa 90s
echo "-- health check..." | tee -a "$LOG"
sleep 10
UNHEALTHY=$(docker ps --filter health=unhealthy --format '{{.Names}}' | tr '\n' ' ')
STARTING=$(docker ps --filter health=starting --format '{{.Names}}' | tr '\n' ' ')
for i in 1 2 3 4; do
  [ -z "$STARTING" ] && break
  sleep 20
  STARTING=$(docker ps --filter health=starting --format '{{.Names}}' | tr '\n' ' ')
done
UNHEALTHY=$(docker ps --filter health=unhealthy --format '{{.Names}}' | tr '\n' ' ')

# 4. end-to-end smoke qua tunnel
SMOKE=$(curl -sf -o /dev/null -w '%{http_code}' --max-time 15 https://api2-qc.timlathay.com/health || echo "FAIL")
echo "-- api2-qc /health: $SMOKE" | tee -a "$LOG"

if [ -n "$UNHEALTHY" ] || [ "$SMOKE" != "200" ]; then
  echo "❌ UPGRADE ISSUE — unhealthy: ${UNHEALTHY:-none}, smoke: $SMOKE" | tee -a "$LOG"
  echo "   Xem: docker logs qc-gateway-1 --tail 50 (hoặc service tương ứng)" | tee -a "$LOG"
  exit 1
fi

# 5. prune images cũ (giữ disk — laptop QC)
docker image prune -f >/dev/null 2>&1 || true

echo "== ✅ qc-upgrade done $(date -Iseconds) — digest hiện tại:" | tee -a "$LOG"
docker images --format '{{.Repository}}:{{.Tag}} {{.ID}}' | grep 'vanan-.*latest' | head -10 | tee -a "$LOG"
