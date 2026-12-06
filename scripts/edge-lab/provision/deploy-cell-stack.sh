#!/bin/bash
# S2-3b deploy — chạy từ dev box với gcloud access.
# Đưa stack cell lên VM: scp compose + render .env.cell (idempotent — secret
# không rotate lần 2) + enroll ShopInstance + compose up + đợi /health.
#
# Usage: bash scripts/edge-lab/provision/deploy-cell-stack.sh [cell-code]
#   env: IMAGE_TAG=<sha> (default latest)
#        CELL_ADMIN_JWT=<SystemAdmin JWT> — nếu thiếu, tự mint qua gateway ssh
#        (/tmp/mint-jwt.sh — secret không rời VPS)
#
# Idempotent: .env.cell đã có trên VM → reuse; ShopInstanceId đã có → skip enroll.
set -euo pipefail

CELL_CODE="${1:-cell-lab}"
IMAGE_TAG="${IMAGE_TAG:-latest}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
CELLS_JSON="$REPO_ROOT/cells.json"
GW_URL="${GW_URL:-https://api2.khachvip.online}"

json_get() { python -c "import json,sys; d=json.load(open(sys.argv[1])); print(eval(sys.argv[2]))" "$CELLS_JSON" "$1"; }

CELL_VM=$(json_get "[c['gcpInstance'] for c in d['cells'] if c['code']=='$CELL_CODE'][0]")
CELL_ZONE=$(json_get "[c['gcpZone'] for c in d['cells'] if c['code']=='$CELL_CODE'][0]")
CELL_DBID=$(json_get "[c['dbId'] for c in d['cells'] if c['code']=='$CELL_CODE'][0]")
HUB_VM=$(json_get "d['hub']['gcpInstance']")
HUB_ZONE=$(json_get "d['hub']['gcpZone']")

echo "== deploy-cell-stack: $CELL_CODE ($CELL_VM@$CELL_ZONE, dbId=$CELL_DBID, tag=$IMAGE_TAG) =="

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3"; }

# 1. Layout trên VM (compose mount ./nats-leafnode.conf + ./backup-sidecar.sh → scp cùng)
gssh "$CELL_VM" "$CELL_ZONE" 'sudo mkdir -p /opt/vanan-cell/secrets && sudo chmod 777 /opt/vanan-cell && sudo touch /opt/vanan-cell/secrets/sa.json'
gcloud compute scp "$REPO_ROOT/docker-compose.cell.yml" "$REPO_ROOT/deploy/cell/nats-leafnode.conf" "$REPO_ROOT/deploy/cell/backup-sidecar.sh" "$CELL_VM:/tmp/" --zone="$CELL_ZONE" --quiet
gssh "$CELL_VM" "$CELL_ZONE" 'sudo cp /tmp/docker-compose.cell.yml /tmp/nats-leafnode.conf /tmp/backup-sidecar.sh /opt/vanan-cell/ && sudo chmod +x /opt/vanan-cell/backup-sidecar.sh'

# 2. JWT cho enroll (mint on-box gateway nếu thiếu — secret không rời VPS)
JWT="${CELL_ADMIN_JWT:-}"
if [ -z "$JWT" ]; then
  JWT=$(gcloud compute ssh "$HUB_VM" --zone="$HUB_ZONE" --quiet \
    --command="bash /tmp/mint-jwt.sh" 2>/dev/null | tr -d '[:space:]') || true
fi
if [ -z "$JWT" ]; then
  # mint-jwt.sh nằm trên gateway VM, không phải hub — fallback qua vanan-gateway
  JWT=$(gcloud compute ssh vanan-gateway --zone=asia-southeast1-a --quiet \
    --command="bash /tmp/mint-jwt.sh" 2>/dev/null | tr -d '[:space:]') || true
fi
[ -n "$JWT" ] || { echo "ERROR: no admin JWT (set CELL_ADMIN_JWT or ensure /tmp/mint-jwt.sh on vanan-gateway)"; exit 1; }

# 3. Enroll ShopInstance nếu .env.cell chưa có SHOP_INSTANCE_ID
EXISTING_SID=$(gssh "$CELL_VM" "$CELL_ZONE" \
  'grep -E "^SHOP_INSTANCE_ID=" /opt/vanan-cell/.env.cell 2>/dev/null | cut -d= -f2' | tr -d '[:space:]')

if [ -n "$EXISTING_SID" ]; then
  echo "[skip] SHOP_INSTANCE_ID already in .env.cell: $EXISTING_SID"
else
  echo "[enroll] POST /api/v1/cells/$CELL_DBID/enroll-instance"
  RESP=$(curl -s -w "\n%{http_code}" -X POST "$GW_URL/api/v1/cells/$CELL_DBID/enroll-instance" \
    -H "Authorization: Bearer $JWT" -H 'Content-Type: application/json' \
    -d "{\"label\":\"$CELL_CODE ShopERP\"}")
  BODY=$(echo "$RESP" | head -n -1); CODE=$(echo "$RESP" | tail -1)
  if [ "$CODE" = "200" ]; then
    SHOP_INSTANCE_ID=$(echo "$BODY" | python -c "import json,sys; print(json.load(sys.stdin)['id'])")
    echo "  enrolled ShopInstanceId=$SHOP_INSTANCE_ID"
  elif [ "$CODE" = "409" ]; then
    # đã bound trước đó — boundInstances chỉ trả labels → match label trong shop-instances
    SHOP_INSTANCE_ID=$(curl -s -H "Authorization: Bearer $JWT" "$GW_URL/api/v1/shop-instances" \
      | python -c "import json,sys; ds=json.load(sys.stdin); print([i['id'] for i in ds if i['label']=='$CELL_CODE ShopERP'][0])")
    echo "  already enrolled, ShopInstanceId=$SHOP_INSTANCE_ID"
  else
    echo "ERROR enroll: HTTP $CODE — $BODY"; exit 1
  fi
fi

# 4. Render .env.cell trên VM (first-run) — secrets sinh/đọc ON-BOX
#    NOTE: gssh pipe `echo y` chiếm stdin → KHÔNG dùng heredoc; scp render script.
gcloud compute scp "$REPO_ROOT/deploy/cell/.env.cell.example" "$CELL_VM:/tmp/.env.cell.example" --zone="$CELL_ZONE" --quiet
cat > /tmp/render-env-cell.sh <<'REMOTE'
SID="$1"; TAG="$2"
ENV=/opt/vanan-cell/.env.cell
if [ ! -f "$ENV" ]; then
  cp /tmp/.env.cell.example "$ENV"
  chmod 600 "$ENV"
  echo "[create] .env.cell from template"
fi
# Fill placeholders idempotent — secrets sinh lần đầu rồi preserve
grep -q "^POSTGRES_PASSWORD=__" "$ENV" && \
  sed -i "s/^POSTGRES_PASSWORD=.*/POSTGRES_PASSWORD=$(openssl rand -hex 16)/" "$ENV"
sed -i "s/^SHOP_INSTANCE_ID=.*/SHOP_INSTANCE_ID=$SID/" "$ENV"
sed -i "s/^IMAGE_TAG=.*/IMAGE_TAG=$TAG/" "$ENV"
echo "[render] .env.cell updated"
REMOTE
gcloud compute scp /tmp/render-env-cell.sh "$CELL_VM:/tmp/render-env-cell.sh" --zone="$CELL_ZONE" --quiet
gssh "$CELL_VM" "$CELL_ZONE" "sudo bash /tmp/render-env-cell.sh '$SHOP_INSTANCE_ID' '$IMAGE_TAG'"

# JWT secret phải lấy từ gateway .env.gateway — fetch + inject (không in ra output)
JWT_SECRET=$(gcloud compute ssh vanan-gateway --zone=asia-southeast1-a --quiet \
  --command="grep -E '^JWT_SECRET_KEY=' /opt/vanan/.env.gateway | cut -d= -f2-" 2>/dev/null | tr -d '[:space:]')
[ -n "$JWT_SECRET" ] || { echo "ERROR: cannot read JWT_SECRET_KEY from vanan-gateway"; exit 1; }
gssh "$CELL_VM" "$CELL_ZONE" \
  "sudo sed -i \"s|^JWT_SECRET_KEY=.*|JWT_SECRET_KEY=$JWT_SECRET|\" /opt/vanan-cell/.env.cell"

# 5. Pull + up + wait health
gssh "$CELL_VM" "$CELL_ZONE" '
  cd /opt/vanan-cell
  sudo docker compose -f docker-compose.cell.yml --env-file .env.cell pull -q shoperp 2>/dev/null || true
  sudo docker compose -f docker-compose.cell.yml --env-file .env.cell up -d
'
echo "== waiting /health on localhost:5000 (max 180s) =="
for i in $(seq 1 18); do
  sleep 10
  H=$(gssh "$CELL_VM" "$CELL_ZONE" "curl -s -o /dev/null -w '%{http_code}' http://localhost:5000/health 2>/dev/null || echo 000" | tr -d '[:space:]')
  if [ "$H" = "200" ]; then
    echo "DEPLOY-CELL-STACK: done — /health=200"
    exit 0
  fi
  echo "  .../health=$H ($((i*10))s)"
done
echo "ERROR: /health not 200 after 180s — check 'docker compose -f docker-compose.cell.yml logs' on $CELL_VM"
exit 1
