#!/bin/bash
# S2-2 prereq: gateway VPS join WG mesh làm peer 10.99.0.2 — cần cho relay
# upstream tới cell (api-<code>.khachvip.online → http://10.99.0.10:5000).
# Idempotent. Keys gen on-VM, pubkey push về repo-runtime để add vào hub.
set -euo pipefail
GW="vanan-gateway"
ZONE="${GW_ZONE:-asia-southeast1-b}"
GW_WGIP="10.99.0.2"
HUB_WGIP="10.99.0.1"
SUBNET="10.99.0.0/24"

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3"; }

echo "== gateway-join-wg: $GW → $GW_WGIP/$SUBNET =="

# 1. WG tools + keypair trên gateway (idempotent)
gssh "$GW" "$ZONE" '
  command -v wg >/dev/null 2>&1 || sudo apt-get install -y wireguard-tools
  sudo mkdir -p /etc/wireguard
  [ -f /etc/wireguard/gw.key ] || (umask 077 && wg genkey | sudo tee /etc/wireguard/gw.key | wg pubkey | sudo tee /etc/wireguard/gw.pub)
  cat /etc/wireguard/gw.pub
'

# 2. wg0.conf trên gateway: peers = hub (+ cells được add qua hub-add-peer pattern)
HUB_PUB=$(gssh "vanan-wg-hub" "$ZONE" 'sudo cat /etc/wireguard/hub.pub' | tr -d '[:space:]')
HUB_EXT=$(gcloud compute instances describe vanan-wg-hub --zone="$ZONE" --format="get(networkInterfaces[0].accessConfigs[0].natIP)")

gssh "$GW" "$ZONE" "sudo bash -c 'cat > /etc/wireguard/wg0.conf <<EOF
[Interface]
Address = $GW_WGIP/24
PrivateKey = __GW_KEY__
ListenPort = 51820

[Peer]
# wg-hub
PublicKey = $HUB_PUB
Endpoint = $HUB_EXT:51820
AllowedIPs = $SUBNET
PersistentKeepalive = 25
EOF
sed -i \"s|__GW_KEY__|\$(cat /etc/wireguard/gw.key)|\" /etc/wireguard/wg0.conf
wg-quick up wg0 || wg syncconf wg0 <(wg-quick strip wg0)
systemctl enable wg-quick@wg0'"

# 3. Output gateway pubkey — phải add vào hub qua hub-add-peer.sh
GW_PUB=$(gssh "$GW" "$ZONE" 'sudo cat /etc/wireguard/gw.pub' | tr -d '[:space:]')
echo "GATEWAY_PUBKEY=$GW_PUB"
echo "NEXT: hub-add-peer.sh gateway $GW_PUB $GW_WGIP"
