#!/usr/bin/env bash
# vps-fresh-migrate.sh — ONE-SHOT GCP → VPS Việt Nam migration (simple mode)
#
# Thay thế runbook 8-wave bằng 1 lần chạy: provision → deploy → copy data → verify.
# Trade-off: ~30–60 phút downtime 1 lần duy nhất (thay vì gần-0 downtime của wave plan).
# Data thật <50MB nên copy luôn được — KHÔNG cần bỏ dữ liệu.
#
# Usage:
#   ./scripts/vps-fresh-migrate.sh all          # chạy hết (mặc định copy data)
#   ./scripts/vps-fresh-migrate.sh --fresh all  # BỎ data — hệ thống rỗng (mất tenants/ví/kế toán!)
#   ./scripts/vps-fresh-migrate.sh provision    # chạy từng phase riêng
#
# Trước khi chạy (manual — KHÔNG script được):
#   1. Mua 9 VPS VN, ghi IP vào bảng HOSTS bên dưới
#   2. Khi tạo VPS: nhét SSH public key của máy này vào authorized_keys
#   3. Export .env bundles từ GCP về ./migrate-secrets/ (xem runbook §4.5)
#   4. export GHCR_PAT=<token read:packages>
#   5. gcloud auth + project vanan-prod (chỉ cần nếu copy data)
set -euo pipefail

# ════════════════════════════ CẤU HÌNH — SỬA TRƯỚC KHI CHẠY ════════════════════
SSH_USER="vanan-deploy"          # user trên VPS VN (script tự tạo nếu chưa có)
SSH_KEY="${SSH_KEY:-$HOME/.ssh/id_ed25519}"
SECRETS_DIR="./migrate-secrets"  # chứa .env.gateway .env.shoperp ... (KHÔNG commit)
GCP_PROJECT="vanan-prod"

# role|VN public IP|compose file|env file|WG ip
HOSTS=(
  "vn-gateway|CHANGEME_GW_IP|docker-compose.gateway.yml|.env.gateway|10.200.0.1"
  "vn-shop-a|CHANGEME_SHOP_IP|docker-compose.shoperp.yml|.env.shoperp|10.200.0.2"
  "vn-metering|CHANGEME_MET_IP|docker-compose.metering.yml|.env.metering|10.200.0.6"
  "vn-ai|CHANGEME_AI_IP|../9_TenantAI/vanan-ai/docker-compose.tenantai.yml|.env.tenantai|10.200.0.7"
  "vn-khachlink|CHANGEME_KL_IP|docker-compose.khachlink.yml|.env.khachlink|10.200.0.8"
  "vn-atrs|CHANGEME_ATRS_IP|docker-compose.atrs.yml|.env.atrs|10.200.0.9"
  "vn-voice|CHANGEME_VOICE_IP|docker-compose.voice.yml|.env.voice|10.200.0.10"
  "vn-live|CHANGEME_LIVE_IP|docker-compose.livestream.yml|.env.livestream|10.200.0.11"
  "vn-accounting|CHANGEME_ACC_IP|docker-compose.accounting.yml|.env.accounting|10.200.0.12"
)

# GCP nguồn (chỉ dùng khi copy data): role → "vm-name:zone"
GCP_SRC=(
  "vn-gateway|vanan-gateway:asia-southeast1-a"
  "vn-accounting|vanan-accounting:asia-southeast1-a"
  "vn-shop-a|vanan-shop-a:asia-southeast1-b"
  "vn-metering|vanan-metering:asia-southeast1-b"
  "vn-ai|vanan-ai:asia-southeast1-b"
  "vn-atrs|vanan-atrs:asia-southeast1-b"
  "vn-voice|vanan-voice:asia-southeast1-b"
)

# ufw inbound per role: "port/proto:source, ..."
UFW_RULES=(
  "vn-gateway|80/tcp:any,443/tcp:any,51820/udp:any,5432/tcp:10.200.0.0/24,4222/tcp:10.200.0.0/24,6379/tcp:10.200.0.0/24"
  "vn-shop-a|51820/udp:any,80/tcp:10.200.0.0/24"
  "vn-metering|51820/udp:any,5050/tcp:10.200.0.0/24"
  "vn-ai|51820/udp:any,5060/tcp:10.200.0.0/24"
  "vn-khachlink|51820/udp:any,80/tcp:10.200.0.0/24,5341/tcp:10.200.0.0/24"
  "vn-atrs|51820/udp:any,5080/tcp:any"
  "vn-voice|51820/udp:any,5070/tcp:any,3478:any,5349:any,49152-65535/udp:any"
  "vn-live|51820/udp:any,1935/tcp:any,80/tcp:any,443/tcp:any"
  "vn-accounting|51820/udp:any,5432/tcp:10.200.0.0/24"
)
# ══════════════════════════════ HẾT CẤU HÌNH ══════════════════════════════════

FRESH=0; [[ "${1:-}" == "--fresh" ]] && { FRESH=1; shift; }
PHASE="${1:-all}"
log() { echo -e "\n\033[1;34m=== $* ===\033[0m"; }
die() { echo "ERROR: $*" >&2; exit 1; }

host_field() { for h in "${HOSTS[@]}"; do IFS='|' read -r r ip cf ef wg <<<"$h"; [[ "$r" == "$1" ]] && eval "echo \$$2"; done; }
ssh_host() { ssh -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new "${SSH_USER}@$1" "${@:2}"; }
scp_host() { scp -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new "$1" "${SSH_USER}@$2:$3"; }
gssh() { gcloud compute ssh "$1" --zone "$2" --project "$GCP_PROJECT" --command "$3"; }

preflight() {
  log "PREFLIGHT"
  [[ "$GHCR_PAT" ]] || die "export GHCR_PAT trước"
  for h in "${HOSTS[@]}"; do IFS='|' read -r r ip cf ef wg <<<"$h"
    [[ "$ip" == CHANGEME* ]] && die "Chưa điền IP cho $r trong HOSTS"
    [[ -f "$SECRETS_DIR/$ef" ]] || die "Thiếu $SECRETS_DIR/$ef (export từ GCP trước — runbook §4.5)"
    ssh -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new -o ConnectTimeout=5 \
      "root@$ip" true 2>/dev/null || ssh_host "$ip" true \
      || die "Không SSH được $r ($ip) — nhét pubkey vào VPS khi tạo"
  done
  [[ "$FRESH" == 1 ]] && echo "⚠️  --fresh: BỎ TOÀN BỘ data — tenants/ví/kế toán/products sẽ RỖNG"
  echo "Preflight OK — ${#HOSTS[@]} hosts reachable"
}

provision() {
  log "PROVISION (docker + ufw + wireguard + user)"
  # sinh WG keypairs cho tất cả host 1 lần
  declare -A WG_PUB WG_PRIV
  for h in "${HOSTS[@]}"; do IFS='|' read -r r ip cf ef wg <<<"$h"
    WG_PRIV[$r]=$(wg genkey); WG_PUB[$r]=$(wg pubkey <<<"${WG_PRIV[$r]}")
  done
  for h in "${HOSTS[@]}"; do IFS='|' read -r r ip cf ef wg <<<"$h"
    echo "--- $r ($ip)"
    # peers = mọi host khác
    peers=""; for h2 in "${HOSTS[@]}"; do IFS='|' read -r r2 ip2 cf2 ef2 wg2 <<<"$h2"
      [[ "$r2" == "$r" ]] && continue
      peers+="\n[Peer]\nPublicKey = ${WG_PUB[$r2]}\nAllowedIPs = ${wg2}/32\nEndpoint = ${ip2}:51820\nPersistentKeepalive = 25\n"
    done
    ssh -i "$SSH_KEY" "root@$ip" bash -s <<REMOTE
set -e
id -u $SSH_USER &>/dev/null || { useradd -m -s /bin/bash $SSH_USER; usermod -aG sudo $SSH_USER; }
mkdir -p /home/$SSH_USER/.ssh && cat /root/.ssh/authorized_keys >> /home/$SSH_USER/.ssh/authorized_keys
chown -R $SSH_USER:$SSH_USER /home/$SSH_USER/.ssh && chmod 700 /home/$SSH_USER/.ssh && chmod 600 /home/$SSH_USER/.ssh/authorized_keys
export DEBIAN_FRONTEND=noninteractive
command -v docker >/dev/null || { apt-get update -qq && apt-get install -y -qq docker.io docker-compose-v2 sqlite3 ufw wireguard curl; }
usermod -aG docker $SSH_USER
mkdir -p /opt/vanan /backup && chown -R $SSH_USER:$SSH_USER /opt/vanan
ufw --force reset >/dev/null
ufw default deny incoming && ufw default allow outgoing
ufw allow from any to any port 22 proto tcp   # SSH — siết lại bằng admin IP sau
for rule in $(host_field $r 6 | tr ',' ' '); do IFS=':' read -r p src <<<"\$rule"; [[ "\$src" == any ]] && ufw allow "\$p" || ufw allow from "\$src" to any port "\${p%%/*}" proto "\${p##*/}"; done
ufw --force enable
cat > /etc/wireguard/wg0.conf <<WGEOF
[Interface]
PrivateKey = ${WG_PRIV[$r]}
Address = ${wg}/24
ListenPort = 51820
$(echo -e "$peers")
WGEOF
chmod 600 /etc/wireguard/wg0.conf
systemctl enable --now wg-quick@wg0
REMOTE
  done
}

push_config() {
  log "PUSH config + env (đổi IP nội bộ GCP 10.148.0.x → WG 10.200.0.x)"
  # map IP GCP cũ → WG mới (theo inventory runbook §2)
  declare -A IPMAP=(
    [10.148.0.2]=10.200.0.1  [10.148.0.3]=10.200.0.2  [10.148.0.4]=10.200.0.8
    [10.148.0.5]=10.200.0.6  [10.148.0.6]=10.200.0.7  [10.148.0.7]=10.200.0.10
    [10.148.0.8]=10.200.0.9  [10.148.0.9]=10.200.0.12 [10.148.0.10]=10.200.0.11
  )
  for h in "${HOSTS[@]}"; do IFS='|' read -r r ip cf ef wg <<<"$h"
    tmp=$(mktemp)
    cp "$SECRETS_DIR/$ef" "$tmp"
    for old in "${!IPMAP[@]}"; do sed -i "s/${old}/${IPMAP[$old]}/g" "$tmp"; done
    grep -q "10\.148\.0\." "$tmp" && echo "  ⚠ $ef còn IP GCP lạ — kiểm tra: $(grep -o '10\.148\.0\.[0-9]*' "$tmp" | sort -u)"
    scp_host "$tmp" "$ip" "/opt/vanan/$ef"; rm -f "$tmp"
    scp_host "$cf" "$ip" "/opt/vanan/$(basename "$cf")"
    ssh_host "$ip" "chmod 600 /opt/vanan/.env.*"
  done
}

deploy() {
  log "DEPLOY (pull GHCR + compose up — theo thứ tự phụ thuộc)"
  for r in vn-accounting vn-metering vn-ai vn-atrs vn-voice vn-live vn-khachlink vn-shop-a vn-gateway; do
    ip=$(host_field "$r" 2); cf=$(basename "$(host_field "$r" 4)"); ef=$(host_field "$r" 5)
    echo "--- $r"
    ssh_host "$ip" "cd /opt/vanan && echo '$GHCR_PAT' | docker login ghcr.io -u anlebao --password-stdin >/dev/null 2>&1; docker compose --env-file $ef -f $cf pull -q && docker compose --env-file $ef -f $cf up -d --wait 2>&1 | tail -3"
  done
}

migrate_data() {
  [[ "$FRESH" == 1 ]] && { log "SKIP data (--fresh)"; return; }
  log "FREEZE nguồn + COPY DATA (<50MB, vài phút)"
  echo "⏸  Đóng ghi tại GCP (stop gateway app) — downtime bắt đầu"
  gssh vanan-gateway asia-southeast1-a "cd /opt/vanan && docker compose --env-file .env.gateway -f docker-compose.gateway.yml stop gateway crawler"
  tmpdir=$(mktemp -d); trap 'rm -rf "$tmpdir"' EXIT
  for pair in "${GCP_SRC[@]}"; do IFS='|' read -r r src <<<"$pair"; IFS=':' read -r vm z <<<"$src"
    case "$r" in
      vn-gateway)
        gssh "$vm" "$z" "docker exec vanan-postgres-1 pg_dump -U vanan_admin -Fc VanAnCoreHub > /tmp/hub.dump && tar -czf /tmp/nats.tar.gz -C /var/lib/docker/volumes/vanan_nats_data/_data . 2>/dev/null; tar -czf /tmp/gwkeys.tar.gz -C /var/lib/docker/volumes/vanan_gateway_keys/_data . 2>/dev/null; tar -czf /tmp/certbot.tar.gz -C /var/lib/docker/volumes/vanan_certbot_conf/_data . 2>/dev/null; true"
        gcloud compute scp "$vm":/tmp/{hub.dump,nats.tar.gz,gwkeys.tar.gz,certbot.tar.gz} "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" ;;
      vn-accounting) gssh "$vm" "$z" "docker exec vanan-accounting-postgres pg_dump -U vanan_admin -Fc postgres > /tmp/acc.dump"; gcloud compute scp "$vm":/tmp/acc.dump "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" ;;
      vn-shop-a)     gssh "$vm" "$z" "tar -czf /tmp/shopdata.tar.gz -C /var/lib/docker/volumes/vanan-shoperp_shoperp_data/_data ."; gcloud compute scp "$vm":/tmp/shopdata.tar.gz "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" ;;
      vn-metering)   gssh "$vm" "$z" "sqlite3 /opt/vanan/metering-data/metering.db \".backup '/tmp/metering.db'\""; gcloud compute scp "$vm":/tmp/metering.db "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" ;;
      vn-ai)         gssh "$vm" "$z" "docker exec vanan-ai-pg-1 pg_dump -U postgres -Fc tenantai > /tmp/ai.dump 2>/dev/null || docker exec vanan-ai-pg-1 pg_dumpall -U postgres > /tmp/ai.dump"; gcloud compute scp "$vm":/tmp/ai.dump "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" ;;
      vn-atrs)       gssh "$vm" "$z" "docker exec atrs-postgres-1 pg_dump -U postgres -Fc postgres > /tmp/atrs.dump 2>/dev/null || true"; gcloud compute scp "$vm":/tmp/atrs.dump "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" || true ;;
      vn-voice)      gssh "$vm" "$z" "sqlite3 /opt/voice/voice.db \".backup '/tmp/voice.db'\" 2>/dev/null || true"; gcloud compute scp "$vm":/tmp/voice.db "$tmpdir/" --zone "$z" --project "$GCP_PROJECT" || true ;;
    esac
  done
  echo "--- Restore lên VN"
  ip=$(host_field vn-gateway 2)
  scp_host "$tmpdir/hub.dump" "$ip" /tmp/; ssh_host "$ip" "docker exec -i vanan-postgres-1 pg_restore -U vanan_admin -d VanAnCoreHub --clean --if-exists /tmp/hub.dump || cat /tmp/hub.dump | docker exec -i vanan-postgres-1 psql -U vanan_admin VanAnCoreHub"
  # nats/keys/certbot volumes: stop → restore → start
  ssh_host "$ip" "cd /opt/vanan && docker compose --env-file .env.gateway -f docker-compose.gateway.yml stop nats"
  for v in nats:vanan_nats_data gwkeys:vanan_gateway_keys certbot:vanan_certbot_conf; do IFS=':' read -r f vol <<<"$v"
    [[ -f "$tmpdir/$f.tar.gz" ]] && { scp_host "$tmpdir/$f.tar.gz" "$ip" /tmp/; ssh_host "$ip" "docker volume create $vol >/dev/null; docker run --rm -v $vol:/d -v /tmp:/s alpine tar -xzf /s/$f.tar.gz -C /d"; }
  done
  ip=$(host_field vn-accounting 2); [[ -f "$tmpdir/acc.dump" ]] && { scp_host "$tmpdir/acc.dump" "$ip" /tmp/; ssh_host "$ip" "docker exec -i vanan-accounting-postgres pg_restore -U vanan_admin -d postgres --clean --if-exists /tmp/acc.dump || cat /tmp/acc.dump | docker exec -i vanan-accounting-postgres psql -U vanan_admin postgres"; }
  ip=$(host_field vn-shop-a 2); [[ -f "$tmpdir/shopdata.tar.gz" ]] && { scp_host "$tmpdir/shopdata.tar.gz" "$ip" /tmp/; ssh_host "$ip" "docker run --rm -v vanan-shoperp_shoperp_data:/d -v /tmp:/s alpine tar -xzf /s/shopdata.tar.gz -C /d"; }
  ip=$(host_field vn-metering 2); [[ -f "$tmpdir/metering.db" ]] && { scp_host "$tmpdir/metering.db" "$ip" /tmp/; ssh_host "$ip" "mkdir -p /opt/vanan/metering-data && cp /tmp/metering.db /opt/vanan/metering-data/"; }
  echo "▶  Restart stack đích sau restore"
  for r in vn-gateway vn-shop-a vn-metering; do ip=$(host_field "$r" 2); cf=$(basename "$(host_field "$r" 4)"); ef=$(host_field "$r" 5)
    ssh_host "$ip" "cd /opt/vanan && docker compose --env-file $ef -f $cf up -d --wait"; done
}

verify() {
  log "VERIFY health"
  gw=$(host_field vn-gateway 2); kl=$(host_field vn-khachlink 2); sh=$(host_field vn-shop-a 2)
  check() { code=$(curl -sk -o /dev/null -w '%{http_code}' --max-time 8 "$1"); echo "  $([ "$code" == "$2" ] && echo ✅ || echo ❌) $1 → $code (expect $2)"; }
  check "http://$gw/health" 200
  check "http://$sh/health" 200
  check "http://$(host_field vn-metering 2):5050/v1/health" 200 || true   # port fleet-only qua ufw → fail từ ngoài là BÌNH THƯỜNG
  echo "  (internal :5050/:5060/:5070 check qua WG hoặc trên host — ufw chặn public by design)"
}

next_steps() {
  gw=$(host_field vn-gateway 2); lv=$(host_field vn-live 2)
  cat <<EOF

════════ VIỆC TAY CÒN LẠI (~10 phút) ════════
1. DNS — đổi A records (TTL nên hạ 300s từ hôm trước):
     *.khachvip.online + timlathay.com + *.timlathay.com → $gw
     live.timlathay.com                                  → $lv
2. Brevo dashboard → IP whitelist: thêm $gw + $(host_field vn-shop-a 2)
3. GitHub repo secrets → sửa VPS_*_HOST + *_REMOTE_HOST theo bảng §8 runbook
4. Giữ GCP VMs poweroff (KHÔNG xóa) 14 ngày — rollback = đổi DNS về + boot lại
5. Sau 14 ngày OK: xóa GCP, cập nhật project_state.md
═══════════════════════════════════════════════
EOF
}

for p in preflight provision push_config deploy migrate_data verify; do
  [[ "$PHASE" == "all" || "$PHASE" == "$p" ]] && $p
done
[[ "$PHASE" == "all" || "$PHASE" == "verify" ]] && next_steps
