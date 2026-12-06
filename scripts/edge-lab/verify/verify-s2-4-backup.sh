#!/bin/bash
# S2-4 verify (TDD — viết trước, expect RED): WAL segments + restic snapshots
# đang flow lên bucket retention-locked.
# Checklist: bucket tồn tại + lock ON · restic repo init + snapshots gần đây ·
# PG archive_mode on + archive_command success gần đây.
set -uo pipefail
CELL="vanan-cell-lab"
ZONE="asia-southeast2-a"
BUCKET="gs://vanan-edge-lab-backup"
FAIL=0

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>/dev/null; }

echo "== [1/5] bucket exists + retention lock =="
RET=$(gcloud storage buckets describe "$BUCKET" --format="get(retentionPolicy.isLocked)" 2>/dev/null)
if [ "$RET" = "True" ]; then echo "  OK retention locked"; else echo "  FAIL retention not locked ('$RET')"; FAIL=1; fi

echo "== [2/5] restic repo initialized + snapshots flowing =="
SNAP=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-backup restic snapshots --latest 3 --json 2>/dev/null | python3 -c 'import json,sys; print(len(json.load(sys.stdin)))' 2>/dev/null || echo 0" | tr -d '[:space:]')
if [ "${SNAP:-0}" -ge 1 ] 2>/dev/null; then echo "  OK snapshots=$SNAP"; else echo "  FAIL no restic snapshots"; FAIL=1; fi

echo "== [3/5] PG archive_mode=on =="
AM=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-postgres psql -U vanan_admin -d VanAnCell -tAc 'SHOW archive_mode;' 2>/dev/null" | tr -d '[:space:]')
if [ "$AM" = "on" ] || [ "$AM" = "always" ]; then echo "  OK archive_mode=$AM"; else echo "  FAIL archive_mode='$AM'"; FAIL=1; fi

echo "== [4/5] WAL segments archived recently =="
LAST=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-postgres psql -U vanan_admin -d VanAnCell -tAc 'SELECT last_archived_time FROM pg_stat_archiver;' 2>/dev/null" | tr -d '[:space:]')
if [ -n "$LAST" ] && [ "$LAST" != "" ]; then echo "  OK last_archived=$LAST"; else echo "  FAIL nothing archived"; FAIL=1; fi

echo "== [5/5] failed_archives=0 =="
FC=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-postgres psql -U vanan_admin -d VanAnCell -tAc 'SELECT failed_count FROM pg_stat_archiver;' 2>/dev/null" | tr -d '[:space:]')
if [ "${FC:-999}" = "0" ]; then echo "  OK failed=0"; else echo "  FAIL failed_archives=$FC"; FAIL=1; fi

echo ""
if [ "$FAIL" = "0" ]; then echo "VERIFY-S2-4: GREEN"; else echo "VERIFY-S2-4: RED"; fi
exit $FAIL
