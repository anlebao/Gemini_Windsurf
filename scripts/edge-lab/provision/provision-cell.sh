#!/bin/bash
# S2-3a provision: chạy TRÊN cell VM (Debian 12). Idempotent.
# Cài wireguard + docker, sinh keypair ON-BOX (private key không rời VM),
# cấu hình wg0 join hub, enable wg-quick.
# Được gọi bởi join-cell.sh qua gcloud scp+ssh — KHÔNG chạy tay trên dev box.
#
# Env bắt buộc (join-cell.sh truyền):
#   CELL_WG_IP    — WG IP của cell trong subnet lab, vd "10.99.0.10"
#   HUB_PUBKEY    — public key của hub wg0
#   HUB_ENDPOINT  — "34.101.99.143:51820" (ext-ip:port của hub)
#
# Output cuối: dòng "CELL-PUBKEY: <pubkey>" — orchestrator bắt để add peer vào hub.
set -euo pipefail

: "${CELL_WG_IP:?missing CELL_WG_IP}"
: "${HUB_PUBKEY:?missing HUB_PUBKEY}"
: "${HUB_ENDPOINT:?missing HUB_ENDPOINT}"

echo "== provision-cell: CELL_WG_IP=$CELL_WG_IP hub=$HUB_ENDPOINT =="

# 1. Packages (wireguard + docker + compose plugin)
if ! command -v wg >/dev/null 2>&1 || ! command -v docker >/dev/null 2>&1; then
  echo "[install] wireguard + docker.io + docker-compose-v2"
  sudo apt-get update -qq
  sudo apt-get install -y -qq wireguard docker.io docker-compose-v2 >/dev/null 2>&1 \
    || sudo apt-get install -y -qq wireguard docker.io docker-compose-plugin >/dev/null 2>&1 \
    || sudo apt-get install -y -qq wireguard docker.io >/dev/null
else
  echo "[skip] wireguard + docker already installed"
fi
sudo systemctl enable --now docker >/dev/null 2>&1 || true
# docker-compose-v2 plugin không có trong Debian 12 repos (docker.io 20.10 chỉ kèm
# 'docker compose' trống). Cài plugin binary từ upstream release (pinned).
if ! docker compose version >/dev/null 2>&1; then
  echo "[install] docker compose v2 plugin binary (v2.30.3)"
  ARCH=$(dpkg --print-architecture)   # amd64|arm64
  case "$ARCH" in
    amd64) ARCH="x86_64" ;;
    arm64) ARCH="aarch64" ;;
  esac
  sudo mkdir -p /usr/local/libexec/docker/cli-plugins
  sudo curl -fsSL "https://github.com/docker/compose/releases/download/v2.30.3/docker-compose-linux-${ARCH}" \
    -o /usr/local/libexec/docker/cli-plugins/docker-compose
  sudo chmod +x /usr/local/libexec/docker/cli-plugins/docker-compose
fi
if ! docker compose version >/dev/null 2>&1; then
  echo "ERROR: 'docker compose' (v2) not available after install"; exit 1
fi

# 2. Keypair on-box (never leaves the VM)
if [ ! -f /etc/wireguard/cell-private.key ]; then
  sudo mkdir -p /etc/wireguard && sudo chmod 700 /etc/wireguard
  umask 077
  wg genkey | sudo tee /etc/wireguard/cell-private.key | wg pubkey | sudo tee /etc/wireguard/cell-public.key >/dev/null
  sudo chmod 600 /etc/wireguard/cell-private.key
  echo "[create] cell keypair generated on-box"
else
  echo "[skip] cell keypair exists"
fi

# 3. wg0.conf — viết lại nếu khác (idempotent bằng cách so sánh)
PRIV=$(sudo cat /etc/wireguard/cell-private.key)
NEWCONF=$(cat <<WGC
[Interface]
Address = ${CELL_WG_IP}/24
PrivateKey = ${PRIV}

[Peer]
PublicKey = ${HUB_PUBKEY}
Endpoint = ${HUB_ENDPOINT}
AllowedIPs = 10.99.0.0/24
PersistentKeepalive = 25
WGC
)
OLDCONF=$(sudo cat /etc/wireguard/wg0.conf 2>/dev/null || true)
if [ "$NEWCONF" != "$OLDCONF" ]; then
  echo "$NEWCONF" | sudo tee /etc/wireguard/wg0.conf >/dev/null
  sudo chmod 600 /etc/wireguard/wg0.conf
  echo "[write] wg0.conf updated"
  sudo wg-quick down wg0 2>/dev/null || true
else
  echo "[skip] wg0.conf unchanged"
fi

# 4. Bring up
if ! sudo wg show wg0 >/dev/null 2>&1; then
  sudo wg-quick up wg0
  echo "[up] wg0 up"
else
  echo "[skip] wg0 already up"
fi
sudo systemctl enable wg-quick@wg0 >/dev/null 2>&1 || true

echo "== provision-cell: done =="
sudo wg show wg0 | head -3
echo "CELL-PUBKEY: $(sudo cat /etc/wireguard/cell-public.key)"
