#!/bin/bash
# S2-8 done-when: leaf buffer test — evidence messages flow + survive WAN loss.
# Flow: subscriber trên hub → publish trên cell → down WG → publish N → up WG →
# verify tất cả messages arrived trên hub (flush evidence).
# Prereq: nats CLI — dùng `nats` từ docker image exec (nats:2.10-alpine có `nats` binary? KHÔNG
# — dùng image natsio/nats-box hoặc nats CLI tool). Lab: chạy nats-box helper container.
set -euo pipefail
CELL="vanan-cell-lab"
ZONE="asia-southeast2-a"
HUB="vanan-wg-hub"
SUBJECT="edge.test.buffer"
RUN="run-$(date +%s)"

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3" 2>/dev/null; }

echo "== buffer-test $RUN =="

# Helper: nats-box ephemeral container để pub/sub (nats server image không kèm CLI)
NATSC='sudo docker run --rm --network host natsio/nats-box:0.14.3 nats'

# 1. Subscriber trên hub → background file
gssh "$HUB" "$ZONE" "rm -f /tmp/buf-$RUN.txt; nohup $NATSC sub $SUBJECT --server nats://127.0.0.1:4222 > /tmp/buf-$RUN.txt 2>&1 & echo started"
sleep 2

# 2. Publish 3 messages trên cell (leaf → hub qua tunnel)
for i in 1 2 3; do
  gssh "$CELL" "$ZONE" "$NATSC pub $SUBJECT 'pre-loss-$RUN-$i' --server nats://127.0.0.1:4222" >/dev/null
done
echo "published 3 pre-loss"

# 3. WAN loss simulation: down wg0 trên cell (60s)
gssh "$CELL" "$ZONE" "sudo wg-quick down wg0 && echo WG-DOWN"
for i in 4 5; do
  gssh "$CELL" "$ZONE" "$NATSC pub $SUBJECT 'during-loss-$RUN-$i' --server nats://127.0.0.1:4222" >/dev/null
done
echo "published 2 during-loss (buffered locally on leaf)"

# 4. Reconnect
gssh "$CELL" "$ZONE" "sudo wg-quick up wg0 && echo WG-UP"
sleep 15  # leaf reconnect_delay=5s + flush

# 5. Verify: 5 messages trên hub
sleep 5
GOT=$(gssh "$HUB" "$ZONE" "grep -c '$RUN' /tmp/buf-$RUN.txt 2>/dev/null || echo 0" | tr -d '[:space:]')
echo "received on hub: $GOT/5"
gssh "$HUB" "$ZONE" "pkill -f 'nats sub $SUBJECT' 2>/dev/null || true"
if [ "$GOT" = "5" ]; then
  echo "BUFFER-TEST: PASS (3 direct + 2 buffered flushed)"
  exit 0
fi
echo "BUFFER-TEST: FAIL — got $GOT/5"
exit 1
