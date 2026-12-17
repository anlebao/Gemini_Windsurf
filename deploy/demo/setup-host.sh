#!/usr/bin/env bash
# deploy/demo/setup-host.sh — provision Debian 12 laptop (i3/4GB/HDD) → demo server.
# Chạy 1 lần trên Debian 12 minimal (netinst, không desktop):
#   sudo bash deploy/demo/setup-host.sh [LAN_CIDR]
# LAN_CIDR: dải mạng nhà cho phép SSH (mặc định 192.168.0.0/16 — siết lại nếu biết).
set -euo pipefail

LAN_CIDR="${1:-192.168.0.0/16}"

echo "== [1/8] apt packages =="
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq docker.io docker-compose-v2 sqlite3 ufw wireguard-tools \
  curl jq zram-tools unattended-upgrades ca-certificates

echo "== [2/8] docker =="
systemctl enable --now docker
# Deploy user (nếu chạy user thường, tự add vào docker group thủ công):
#   usermod -aG docker <user>

echo "== [3/8] zram swap (4GB RAM → +~2GB hiệu dụng) =="
if [ -f /etc/default/zramswap ]; then
  sed -i 's/^#\?PERCENT=.*/PERCENT=50/' /etc/default/zramswap
else
  echo 'PERCENT=50' > /etc/default/zramswap
fi
systemctl enable --now zramswap || true

echo "== [4/8] laptop = server: gập nắp không suspend, mask sleep targets =="
mkdir -p /etc/systemd/logind.conf.d
cat > /etc/systemd/logind.conf.d/demo-server.conf <<'EOF'
[Login]
HandleLidSwitch=ignore
HandleLidSwitchExternalPower=ignore
HandleLidSwitchDocked=ignore
IdleAction=ignore
EOF
systemctl mask sleep.target suspend.target hibernate.target hybrid-sleep.target
systemctl restart systemd-logind || true

echo "== [5/8] journald + sysctl (HDD + RAM nhỏ) =="
mkdir -p /etc/systemd/journald.conf.d
cat > /etc/systemd/journald.conf.d/demo.conf <<'EOF'
[Journal]
SystemMaxUse=200M
EOF
cat > /etc/sysctl.d/90-demo.conf <<'EOF'
vm.overcommit_memory=1
vm.swappiness=10
EOF
sysctl --system -q
systemctl restart systemd-journald || true

echo "== [6/8] WiFi powersave OFF (chống mất kết nối giữa demo) =="
mkdir -p /etc/NetworkManager/conf.d
cat > /etc/NetworkManager/conf.d/wifi-powersave.conf <<'EOF'
[connection]
wifi.powersave = 2
EOF
systemctl restart NetworkManager 2>/dev/null || true

echo "== [7/8] ufw — deny-all inbound, chỉ SSH từ LAN (public qua CF Tunnel outbound) =="
ufw --force reset
ufw default deny incoming
ufw default allow outgoing
ufw allow from "$LAN_CIDR" to any port 22 proto tcp comment 'SSH LAN only'
ufw --force enable
ufw status verbose

echo "== [8/8] unattended-upgrades + workspace =="
apt-get install -y -qq unattended-upgrades
mkdir -p /opt/vanan-demo
chmod 755 /opt/vanan-demo

cat <<DONE

=== DONE — next steps (manual) ===
1. GHCR login (PAT read:packages):   docker login ghcr.io -u <github-user>
2. Clone repo:                       git clone https://github.com/anlebao/Gemini_Windsurf /opt/vanan-demo/repo
3. Env:  cp /opt/vanan-demo/repo/deploy/demo/env.demo.example /opt/vanan-demo/repo/deploy/demo/.env.demo
         → điền CF_TUNNEL_TOKEN + sinh secrets (openssl rand -hex 24 / uuidgen)
4. Up:   cd /opt/vanan-demo/repo && docker compose -f deploy/demo/docker-compose.demo.yml \\
           --env-file deploy/demo/.env.demo up -d
5. Verify: xem deploy/demo/README.md §Verify
DONE
