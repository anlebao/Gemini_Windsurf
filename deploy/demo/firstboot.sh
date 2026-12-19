#!/usr/bin/env bash
# firstboot.sh — vanan-demo host, chạy 1 lần lúc boot đầu tiên sau cài/clone.
# Việc: hostname unique + .env.demo secrets riêng + docker login + compose up + register.
# Cài bằng preseed late_command HOẶC nướng trong golden image + systemd firstboot.service.
set -euo pipefail
exec > >(tee -a /var/log/vanan-firstboot.log) 2>&1

REPO=/opt/vanan-demo/repo
COMPOSE="docker compose -f $REPO/deploy/demo/docker-compose.demo.yml --env-file $REPO/deploy/demo/.env.demo"

# --- 1. Hostname unique từ serial/MAC (tránh trùng khi nhân bản) ---
SER=$(dmidecode -s system-serial-number 2>/dev/null | tr -dc 'a-zA-Z0-9' | tail -c 7)
[ -z "$SER" ] && SER=$(cat /sys/class/net/*/address | head -1 | tr -d ':' | tail -c 7)
HOST="vanan-demo-${SER,,}"
hostnamectl set-hostname "$HOST"
echo "127.0.1.1 $HOST" >> /etc/hosts

# --- 2. Regen machine-id + ssh host keys (BẮT BUỘC khi clone image) ---
rm -f /etc/machine-id /var/lib/dbus/machine-id
systemd-machine-id-setup
rm -f /etc/ssh/ssh_host_*
dpkg-reconfigure openssh-server

# --- 3. .env.demo — secrets SINH MỚI mỗi máy, không lấy từ image ---
ENVF="$REPO/deploy/demo/.env.demo"
if [ ! -f "$ENVF" ] || grep -q '^POSTGRES_PASSWORD=$' "$ENVF"; then
  cp "$REPO/deploy/demo/env.demo.example" "$ENVF"
  P1=$(head -c12 /dev/urandom | od -An -tx1 | tr -d ' \n')
  P2=$(head -c16 /dev/urandom | od -An -tx1 | tr -d ' \n')
  G1=$(cat /proc/sys/kernel/random/uuid)
  G2=$(cat /proc/sys/kernel/random/uuid)
  sed -i "s/^POSTGRES_PASSWORD=.*/POSTGRES_PASSWORD=$P1/
          s/^JWT_SECRET_KEY=.*/JWT_SECRET_KEY=$P2/
          s/^SHOP_INSTANCE_ID=.*/SHOP_INSTANCE_ID=$G1/
          s/^SHOPERP_TENANT_ID=.*/SHOPERP_TENANT_ID=$G2/" "$ENVF"
  chmod 600 "$ENVF"
fi

# --- 4. GHCR login (PAT deploy gắn sẵn trong /etc/vanan/ghcr.token — chế độ 600) ---
if [ -f /etc/vanan/ghcr.token ]; then
  cat /etc/vanan/ghcr.token | docker login ghcr.io -u anlebao --password-stdin
fi

# --- 5. Stack up ---
$COMPOSE pull --quiet || true
$COMPOSE up -d

# --- 6. Self-register (best-effort, không fail boot) ---
IP=$(ip -4 -o addr show scope global | awk '{print $4}' | cut -d/ -f1 | head -1)
MAC=$(cat /sys/class/net/*/address | grep -v 00:00 | head -1)
curl -fsS -m 10 -X POST "https://api2-demo.timlathay.com/api/demo-hosts/register" \
  -H 'Content-Type: application/json' \
  -d "{\"hostname\":\"$HOST\",\"serial\":\"$SER\",\"ip\":\"$IP\",\"mac\":\"$MAC\",\"ts\":\"$(date -Is)\"}" \
  || echo "register skipped (endpoint chưa có — xem mass-provision.md §4)"

echo "firstboot done -> $HOST @ $IP"
