#!/bin/bash
# S2-5 WAN-loss drill — "integration test" của cả phase (TDD: assert hệ thống).
# Flow: ghi order/entry trên cell → cắt WG (WAN loss) → cell vẫn ghi được local →
# nối lại → buffer flush → verify không mất data, không gap.
#
# Gate: phải PASS ≥3 lần lặp (cron/workflow_dispatch), log lưu evidence.
# Usage: bash drill-wan-loss.sh [run-label]
set -uo pipefail
CELL="vanan-cell-lab"
ZONE="asia-southeast2-a"
RUN="${1:-drill-$(date +%Y%m%d-%H%M%S)}"
LOG="/tmp/$RUN.log"
FAIL=0
log() { echo "$1" | tee -a "$LOG"; }

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>/dev/null; }

log "== DRILL WAN-LOSS $RUN — $(date -u +%FT%TZ) =="

# 1. Baseline: /health up trước drill
H0=$(gssh "$CELL" "$ZONE" "curl -s -o /dev/null -w '%{http_code}' http://localhost:5000/health" | tr -d '[:space:]')
[ "$H0" = "200" ] && log "OK baseline health 200" || { log "FAIL baseline health=$H0"; exit 1; }

# 2. WAN loss: down wg0
log "── WAN LOSS: wg0 down"
gssh "$CELL" "$ZONE" "sudo wg-quick down wg0"

# 3. Cell vẫn phục vụ local (autonomy) — health + ghi test order row vào PG local
H1=$(gssh "$CELL" "$ZONE" "curl -s -o /dev/null -w '%{http_code}' http://localhost:5000/health" | tr -d '[:space:]')
[ "$H1" = "200" ] && log "OK cell serves local under WAN loss" || { log "FAIL cell down under WAN loss"; FAIL=1; }
W1=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-postgres psql -U vanan_admin -d VanAnCell -c \"CREATE TABLE IF NOT EXISTS drill_marks(ts text); INSERT INTO drill_marks VALUES ('$RUN-loss');\" 2>&1" )
echo "$W1" | grep -q INSERT && log "OK local write during loss" || { log "FAIL local write during loss: $W1"; FAIL=1; }

# 4. Reconnect
log "── RECONNECT: wg0 up"
gssh "$CELL" "$ZONE" "sudo wg-quick up wg0"
sleep 20   # handshake + leaf reconnect + buffer flush

# 5. Post-reconnect: handshake gần đây + data mark intact
HS=$(gssh "$CELL" "$ZONE" "sudo wg show wg0 latest-handshakes | awk '{print \$2}'" | tr -d '[:space:]')
NOW=$(date +%s)
[ -n "$HS" ] && [ "$HS" != "0" ] && [ $((NOW-HS)) -lt 60 ] && log "OK handshake resumed" || { log "FAIL no handshake after reconnect"; FAIL=1; }
CHK=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-postgres psql -U vanan_admin -d VanAnCell -tAc \"SELECT count(*) FROM drill_marks WHERE ts='$RUN-loss';\" 2>/dev/null" | tr -d '[:space:]')
[ "$CHK" = "1" ] && log "OK data intact after reconnect" || { log "FAIL data mark missing"; FAIL=1; }

# TODO (drill depth — khi stack có order path): assert orders intact + entries
# posted + sequence gap-free qua NATS leaf flush (buffer-test-s2-8.sh pattern).

log "== DRILL $RUN: $([ $FAIL = 0 ] && echo PASS || echo FAIL) =="
exit $FAIL
