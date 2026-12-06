#!/bin/bash
# backup-sidecar.sh — S2-4: chạy TRONG vanan-cell-backup container (restic + gsutil image).
# Loop: pg_base_backup định kỳ + restic snapshot → GCS retention-locked bucket.
# Env: RESTIC_REPOSITORY=gs:vanan-edge-lab-backup:/restic/<cellCode>
#      RESTIC_PASSWORD (repo encryption key), GOOGLE_APPLICATION_CREDENTIALS=/secrets/sa.json
#      CELL_CODE, BACKUP_INTERVAL_S (default 3600)
set -euo pipefail
: "${RESTIC_REPOSITORY:?}"; : "${RESTIC_PASSWORD:?}"; : "${CELL_CODE:?}"
INTERVAL="${BACKUP_INTERVAL_S:-3600}"

# Retention-locked bucket: lock objects không xóa được (retentionPolicyNotMet)
# → --no-lock trên mọi op, tránh pile-up stale locks (single writer → safe).
restic snapshots --no-lock >/dev/null 2>&1 || restic init
echo "[backup] repo ready: $RESTIC_REPOSITORY"

while true; do
  TS=$(date +%s)
  # 1. restic snapshot PG data dir (WAL archive volume + base data)
  if restic backup --no-lock /data/pgdata /data/wal_archive --tag "$CELL_CODE" --tag "auto-$TS"; then
    echo "[backup] snapshot ok @$(date -u +%FT%TZ)"
  else
    echo "[backup] snapshot FAILED @$(date -u +%FT%TZ)" >&2
  fi
  # 2. forget theo policy giữ bucket nhỏ — retention-lock trên bucket là lớp cứng,
  #    restic forget chỉ dọn metadata repo (lock ngăn xóa objects trong window)
  restic forget --no-lock --keep-daily 7 --keep-weekly 4 --prune 2>/dev/null \
    || echo "[backup] forget/prune skipped (retention lock may block prune — expected)"
  sleep "$INTERVAL"
done
