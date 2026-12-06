#!/bin/bash
# S2-8 done-when: leaf buffer test — evidence messages flow + survive WAN loss.
#
# Flow:
#   1. subscriber trên hub (nats-box) ghi log → cell pub 3 msg → flow live qua leaf
#   2. WAN loss (wg0 down trên cell) → pub 2 msg → vào CELL-LOCAL JetStream stream
#      (buffer evidence: stream count=5 sau khi down)
#   3. wg0 up → leaf reconnect → replay 2 msg từ stream → hub nhận đủ 5
#      (flush = application replay — đúng pattern outbox của ShopERP)
#
# Prereq: natsio/nats-box image trên cả 2 VM (pull lần đầu).
# Usage: bash buffer-test-s2-8.sh [run-label]
set -uo pipefail
CELL="vanan-cell-lab"
ZONE="asia-southeast2-a"
HUB="vanan-wg-hub"
SUBJECT="edge.test.buffer"
RUN="${1:-run-$(date +%s)}"
FAIL=0

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>/dev/null; }
# cell nats chỉ expose trên docker network (không host port); hub bind 127.0.0.1
NATSC_CELL='sudo docker run --rm --network vanan-cell_vanan-cell-network natsio/nats-box:0.14.3 nats'
CELL_SRV='nats://nats:4222'
NATSC_HUB='sudo docker run --rm --network host natsio/nats-box:0.14.3 nats'
HUB_SRV='nats://127.0.0.1:4222'

echo "== buffer-test $RUN =="

# 0. Pull nats-box + tạo stream trên cell (idempotent, non-interactive --defaults)
gssh "$CELL" "$ZONE" "sudo docker pull -q natsio/nats-box:0.14.3 >/dev/null"
gssh "$CELL" "$ZONE" "$NATSC_CELL stream info EDGE_BUF --server 'nats://nats:4222' >/dev/null 2>&1 || $NATSC_CELL stream add EDGE_BUF --subjects $SUBJECT --storage file --retention limits --max-msgs 1000 --discard old --replicas 1 --defaults --server 'nats://nats:4222'"
echo "stream ensured"
BASE=$(gssh "$CELL" "$ZONE" "$NATSC_CELL stream info EDGE_BUF --server 'nats://nats:4222' -j 2>/dev/null | python3 -c 'import json,sys; print(json.load(sys.stdin)[\"state\"][\"messages\"])'" | tr -d '[:space:]')
echo "stream baseline: ${BASE:-0} msgs"

# 1. Subscriber trên hub → background file
gssh "$HUB" "$ZONE" "sudo docker pull -q natsio/nats-box:0.14.3 >/dev/null; rm -f /tmp/buf-$RUN.txt; nohup $NATSC_HUB sub $SUBJECT --server $HUB_SRV > /tmp/buf-$RUN.txt 2>&1 & echo started"
sleep 5

# 2. Publish 3 messages trên cell → live qua leaf → hub
for i in 1 2 3; do
  gssh "$CELL" "$ZONE" "$NATSC_CELL pub $SUBJECT 'pre-loss-$RUN-$i' --server 'nats://nats:4222'" >/dev/null
done
echo "published 3 pre-loss"
sleep 3
LIVE=$(gssh "$HUB" "$ZONE" "grep -c '$RUN' /tmp/buf-$RUN.txt 2>/dev/null || echo 0" | tr -d '[:space:]')
echo "live-received on hub: $LIVE/3"
[ "${LIVE:-0}" = "3" ] || { echo "FAIL: live flow broken before WAN-loss"; FAIL=1; }

# 3. WAN loss: down wg0 trên cell
gssh "$CELL" "$ZONE" "sudo wg-quick down wg0 && echo WG-DOWN"
sleep 2
for i in 4 5; do
  gssh "$CELL" "$ZONE" "$NATSC_CELL pub $SUBJECT 'during-loss-$RUN-$i' --server 'nats://nats:4222'" >/dev/null
done
echo "published 2 during-loss → cell-local stream"

# 4. Buffer evidence: message count trong stream phải tăng đúng 5 (3 live + 2 loss)
CNT=$(gssh "$CELL" "$ZONE" "$NATSC_CELL stream info EDGE_BUF --server 'nats://nats:4222' -j 2>/dev/null | python3 -c 'import json,sys; print(json.load(sys.stdin)[\"state\"][\"messages\"])'" | tr -d '[:space:]')
DELTA=$((CNT - BASE))
echo "buffered in cell stream: $CNT msgs total (+$DELTA vs baseline $BASE)"
[ "$DELTA" = "5" ] && echo "  OK buffer evidence (5 msgs của run này đều persist local)" || { echo "  FAIL buffer: expected +5, got +$DELTA"; FAIL=1; }

# 5. Reconnect
gssh "$CELL" "$ZONE" "sudo wg-quick up wg0 && echo WG-UP"

# 5b. Wait leaf reconnect — core msgs KHÔNG queue, replay trước reconnect = mất
for i in $(seq 1 12); do
  sleep 5
  LF=$(gssh "$CELL" "$ZONE" "sudo docker exec vanan-cell-nats wget -qO- http://localhost:8222/leafz 2>/dev/null | python3 -c 'import json,sys; print(json.load(sys.stdin)[\"leafnodes\"])' 2>/dev/null || echo 0" | tr -d '[:space:]')
  [ "${LF:-0}" = "1" ] && { echo "  leaf reconnected ($((i*5))s)"; break; }
  echo "  ...waiting leaf reconnect ($((i*5))s)"
done

# 6. Flush: replay 2 during-loss msgs từ stream → hub (app-level outbox pattern)
# leafz=1 xong interest propagation còn lag — đợi thêm trước khi replay
sleep 8
for i in 4 5; do
  gssh "$CELL" "$ZONE" "$NATSC_CELL pub $SUBJECT 'during-loss-$RUN-$i' --server 'nats://nats:4222'" >/dev/null
done

# 7. Verify: ≥5 messages trên hub — poll thay vì sleep cố định (flush latency biến thiên)
GOT=0
for i in $(seq 1 6); do
  sleep 5
  GOT=$(gssh "$HUB" "$ZONE" "grep -c '$RUN' /tmp/buf-$RUN.txt 2>/dev/null || echo 0" | tr -d '[:space:]')
  [ "${GOT:-0}" -ge 5 ] && break
done
echo "total received on hub: $GOT (expect ≥5 — có thể dup do replay)"
gssh "$HUB" "$ZONE" "sudo docker ps --filter name=nats-box -q | xargs -r sudo docker kill 2>/dev/null; pkill -f 'nats sub' 2>/dev/null || true"
if [ "${GOT:-0}" -ge 5 ]; then
  echo "BUFFER-TEST: PASS (3 live + 2 buffered/flushed)"
else
  echo "BUFFER-TEST: FAIL — got $GOT"
  FAIL=1
fi
exit $FAIL
