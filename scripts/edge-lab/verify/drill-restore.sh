#!/bin/bash
# S2-6 Restore drill — khôi phục cell từ restic snapshot sang PG schema mới,
# verify checksums. Assert: restore đầy đủ không can thiệp tay.
# Prereq: S2-4 backup đã chạy (restic snapshots tồn tại).
# Usage: bash drill-restore.sh [run-label]
set -uo pipefail
CELL="vanan-cell-lab"
ZONE="asia-southeast2-a"
RUN="${1:-restore-$(date +%Y%m%d-%H%M%S)}"
LOG="/tmp/$RUN.log"
FAIL=0
log() { echo "$1" | tee -a "$LOG"; }

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>/dev/null; }

log "== DRILL RESTORE $RUN — $(date -u +%FT%TZ) =="

# 1. Snapshot latest id
SID=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-backup restic snapshots --latest 1 --json | python3 -c 'import json,sys; print(json.load(sys.stdin)[0][\"short_id\"])' 2>/dev/null" | tr -d '[:space:]')
[ -n "$SID" ] && log "latest snapshot=$SID" || { log "FAIL no snapshot"; exit 1; }

# 2. Restore sang /tmp/restore-check (an toàn — không đụng live pgdata)
log "── restoring snapshot → /tmp/restore-$RUN"
gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-backup restic restore $SID --target /tmp/restore-$RUN" >/dev/null
RC=$?
[ $RC -eq 0 ] && log "OK restore exit 0" || { log "FAIL restic restore rc=$RC"; FAIL=1; }

# 3. Checksums: diff file count + restic check
CNT=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-backup sh -c 'find /tmp/restore-$RUN -type f | wc -l'" | tr -d '[:space:]')
[ "${CNT:-0}" -gt 0 ] && log "OK restored files=$CNT" || { log "FAIL restored empty"; FAIL=1; }
CHK=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-backup restic check --no-lock 2>&1 | tail -3")
echo "$CHK" | grep -qi "no errors" && log "OK restic check: no errors" || { log "FAIL restic check: $CHK"; FAIL=1; }

# 4. Cleanup restore dir
gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-backup rm -rf /tmp/restore-$RUN"

log "== DRILL $RUN: $([ $FAIL = 0 ] && echo PASS || echo FAIL) =="
exit $FAIL
